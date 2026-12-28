using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;

namespace PromptForge.Infrastructure.Sync;

public sealed class TechRadarService : ITechRadarService
{
    public const string HttpClientName = "PromptForge.TechRadar";
    public static readonly TimeSpan DefaultCacheTtl = TimeSpan.FromHours(24);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IKnowledgeRepository _repository;
    private readonly ILogger<TechRadarService> _logger;
    private readonly ConcurrentDictionary<string, string> _etags = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan _cacheTtl;
    private readonly Func<DateTimeOffset> _utcNow;

    public TechRadarService(
        IHttpClientFactory httpClientFactory,
        IKnowledgeRepository repository,
        ILogger<TechRadarService> logger,
        TimeSpan? cacheTtl = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        _httpClientFactory = httpClientFactory;
        _repository = repository;
        _logger = logger;
        _cacheTtl = cacheTtl ?? DefaultCacheTtl;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public Task<Result<IReadOnlyList<TechRadarItem>, AppError>> GetCachedItemsAsync(CancellationToken ct = default) =>
        _repository.GetTechRadarItemsAsync(ct);

    public async Task<Result<IReadOnlyList<TechRadarItem>, AppError>> RefreshRadarAsync(
        bool forceRefresh = false,
        IProgress<RadarScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        var cachedRes = await _repository.GetTechRadarItemsAsync(ct).ConfigureAwait(false);
        if (cachedRes.IsFailure)
        {
            return cachedRes;
        }

        var cachedItems = cachedRes.Value!;
        if (cachedItems.Count == 0)
        {
            return Result<IReadOnlyList<TechRadarItem>, AppError>.Ok(cachedItems);
        }

        var now = _utcNow();
        if (!forceRefresh && AreAllFresh(cachedItems, now))
        {
            return Result<IReadOnlyList<TechRadarItem>, AppError>.Ok(cachedItems);
        }

        var client = _httpClientFactory.CreateClient(HttpClientName);
        client.Timeout = TimeSpan.FromSeconds(15);

        var updatedItems = new List<TechRadarItem>();
        var anyFailure = false;
        var completed = 0;

        foreach (var existing in cachedItems)
        {
            ct.ThrowIfCancellationRequested();

            if (!forceRefresh && IsFresh(existing, now))
            {
                completed++;
                progress?.Report(new RadarScanProgress(existing.StackKey, completed, cachedItems.Count));
                continue;
            }

            var endpoint = $"https://endoflife.date/api/{Uri.EscapeDataString(existing.StackKey)}.json";
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                if (_etags.TryGetValue(existing.StackKey, out var etag) && !string.IsNullOrWhiteSpace(etag))
                {
                    request.Headers.TryAddWithoutValidation("If-None-Match", etag);
                }

                using var response = await client.SendAsync(request, ct).ConfigureAwait(false);

                if (response.StatusCode == HttpStatusCode.NotModified)
                {
                    updatedItems.Add(existing with { CheckedAt = now.ToString("O") });
                }
                else if (response.IsSuccessStatusCode)
                {
                    if (response.Headers.ETag is not null)
                    {
                        _etags[existing.StackKey] = response.Headers.ETag.ToString();
                    }

                    var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var parsed = ParseEndOfLifeResponse(existing, body, now);
                    updatedItems.Add(parsed);
                }
                else
                {
                    anyFailure = true;
                    _logger.LogWarning("TechRadar HTTP {StatusCode} for stack {StackKey}.", (int)response.StatusCode, existing.StackKey);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return Result<IReadOnlyList<TechRadarItem>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
            }
            catch (Exception ex)
            {
                anyFailure = true;
                _logger.LogWarning(ex, "TechRadar network error for stack {StackKey}.", existing.StackKey);
            }

            completed++;
            progress?.Report(new RadarScanProgress(existing.StackKey, completed, cachedItems.Count));
        }

        if (updatedItems.Count > 0)
        {
            var saveRes = await _repository.UpsertTechRadarItemsAsync(updatedItems, ct).ConfigureAwait(false);
            if (saveRes.IsFailure)
            {
                return Result<IReadOnlyList<TechRadarItem>, AppError>.Fail(saveRes.Error!);
            }
        }

        if (anyFailure)
        {
            return Result<IReadOnlyList<TechRadarItem>, AppError>.Fail(
                AppError.Create(ErrorCodes.RadarFetchFailed, technicalDetail: "One or more Tech Radar endpoints failed; cached data preserved."));
        }

        return await _repository.GetTechRadarItemsAsync(ct).ConfigureAwait(false);
    }

    private bool AreAllFresh(IReadOnlyList<TechRadarItem> items, DateTimeOffset now) =>
        items.All(i => IsFresh(i, now));

    private bool IsFresh(TechRadarItem item, DateTimeOffset now)
    {
        if (!DateTimeOffset.TryParse(item.CheckedAt, out var checkedAt))
        {
            return false;
        }

        return now - checkedAt < _cacheTtl;
    }

    private static TechRadarItem ParseEndOfLifeResponse(TechRadarItem existing, string json, DateTimeOffset now)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            {
                return existing with { CheckedAt = now.ToString("O") };
            }

            JsonElement chosen = doc.RootElement[0];
            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                if (elem.TryGetProperty("lts", out var ltsProp) &&
                    (ltsProp.ValueKind == JsonValueKind.True || ltsProp.ValueKind == JsonValueKind.String))
                {
                    chosen = elem;
                    break;
                }
            }

            var cycle = chosen.TryGetProperty("cycle", out var c) ? c.ToString() : existing.CurrentLts;
            var latest = chosen.TryGetProperty("latest", out var l) ? l.ToString() : existing.RecommendedVersion;
            string? eolDate = existing.EolDate;
            if (chosen.TryGetProperty("eol", out var eol))
            {
                eolDate = eol.ValueKind == JsonValueKind.String ? eol.GetString() : eolDate;
            }

            var isEol = false;
            if (DateTimeOffset.TryParse(eolDate, out var parsedEol) && parsedEol < now)
            {
                isEol = true;
            }

            return new TechRadarItem(
                existing.StackKey,
                cycle,
                eolDate,
                isEol ? "HIGH" : existing.CveSeverity,
                latest,
                $"https://endoflife.date/{existing.StackKey}",
                now.ToString("O"));
        }
        catch (JsonException)
        {
            return existing with { CheckedAt = now.ToString("O") };
        }
    }
}
