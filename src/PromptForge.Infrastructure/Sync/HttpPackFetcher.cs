using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Models;
using PromptForge.Domain.Text;

namespace PromptForge.Infrastructure.Sync;

public sealed class HttpPackFetcher : IPackFetcherPort
{
    public const string HttpClientName = "PromptForge.PackSync";
    public const long MaxUncompressedZipBytes = 50L * 1024 * 1024; // 50MB Zip Bomb cap

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IFileSystemGuard _fileSystemGuard;
    private readonly ISecretStorePort? _secretStore;

    public HttpPackFetcher(
        IHttpClientFactory httpClientFactory,
        IFileSystemGuard fileSystemGuard,
        ISecretStorePort? secretStore = null)
    {
        _httpClientFactory = httpClientFactory;
        _fileSystemGuard = fileSystemGuard;
        _secretStore = secretStore;
    }

    public async Task<Result<KnowledgePackPayload, AppError>> FetchPackAsync(
        string sourceUriOrZipPath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sourceUriOrZipPath))
        {
            return Result<KnowledgePackPayload, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationRequiredField, technicalDetail: "Pack source URI or path is required."));
        }

        if (Uri.TryCreate(sourceUriOrZipPath, UriKind.Absolute, out var uri) &&
            (uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
             uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
        {
            if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return Result<KnowledgePackPayload, AppError>.Fail(
                    AppError.Create(ErrorCodes.SyncNetworkError, technicalDetail: "Only HTTPS pack sync URLs are permitted."));
            }

            return await FetchFromHttpsAsync(uri, ct).ConfigureAwait(false);
        }

        return await FetchFromLocalZipAsync(sourceUriOrZipPath, ct).ConfigureAwait(false);
    }

    private async Task<Result<KnowledgePackPayload, AppError>> FetchFromHttpsAsync(Uri uri, CancellationToken ct)
    {
        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            client.Timeout = TimeSpan.FromSeconds(15);

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            if (_secretStore is not null && IsGitHubHost(uri.Host))
            {
                var tokRes = await _secretStore.GetSecretAsync("github_token", ct).ConfigureAwait(false);
                if (tokRes.IsSuccess && !string.IsNullOrWhiteSpace(tokRes.Value))
                {
                    request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {tokRes.Value}");
                }
            }

            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Result<KnowledgePackPayload, AppError>.Fail(
                    AppError.Create(
                        ErrorCodes.SyncNetworkError,
                        technicalDetail: $"HTTP {(int)response.StatusCode} downloading pack from {uri.Host}."));
            }

            var contentType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (uri.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                contentType.Contains("zip", StringComparison.OrdinalIgnoreCase))
            {
                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                return await ReadZipStreamAsync(stream, uri.ToString(), ct).ConfigureAwait(false);
            }

            var jsonText = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseBundleJson(jsonText, uri.ToString());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Result<KnowledgePackPayload, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return Result<KnowledgePackPayload, AppError>.Fail(
                AppError.Create(ErrorCodes.SyncNetworkError, technicalDetail: ex.Message));
        }
    }

    private static bool IsGitHubHost(string host) =>
        host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase);

    private async Task<Result<KnowledgePackPayload, AppError>> FetchFromLocalZipAsync(string zipPath, CancellationToken ct)
    {
        if (!File.Exists(zipPath))
        {
            return Result<KnowledgePackPayload, AppError>.Fail(
                AppError.Create(ErrorCodes.IoPathDenied, technicalDetail: $"Local pack archive not found: {zipPath}"));
        }

        try
        {
            await using var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return await ReadZipStreamAsync(fs, zipPath, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Result<KnowledgePackPayload, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<KnowledgePackPayload, AppError>.Fail(
                AppError.Create(ErrorCodes.SyncNetworkError, technicalDetail: ex.Message));
        }
    }

    private async Task<Result<KnowledgePackPayload, AppError>> ReadZipStreamAsync(
        Stream zipStream,
        string sourceLabel,
        CancellationToken ct)
    {
        var virtualRoot = Path.Combine(Path.GetTempPath(), "promptforge_zip_guard");
        long totalUncompressed = 0;

        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        string? manifestJson = null;
        string? blocksJson = null;
        string? rulesJson = null;

        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();

            // Zip Slip protection through FileSystemGuard
            var guardCheck = _fileSystemGuard.ValidatePath(virtualRoot, entry.FullName);
            if (guardCheck.IsFailure)
            {
                return Result<KnowledgePackPayload, AppError>.Fail(guardCheck.Error!);
            }

            totalUncompressed += entry.Length;
            if (totalUncompressed > MaxUncompressedZipBytes)
            {
                return Result<KnowledgePackPayload, AppError>.Fail(
                    AppError.Create(ErrorCodes.IoPathDenied, technicalDetail: "Pack archive exceeds 50MB uncompressed safety limit."));
            }

            var normalizedEntry = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (normalizedEntry.Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                manifestJson = await ReadEntryTextAsync(entry, ct).ConfigureAwait(false);
            }
            else if (normalizedEntry.Equals("blocks/index.json", StringComparison.OrdinalIgnoreCase))
            {
                blocksJson = await ReadEntryTextAsync(entry, ct).ConfigureAwait(false);
            }
            else if (normalizedEntry.Equals("rules/index.json", StringComparison.OrdinalIgnoreCase))
            {
                rulesJson = await ReadEntryTextAsync(entry, ct).ConfigureAwait(false);
            }
        }

        if (string.IsNullOrWhiteSpace(manifestJson))
        {
            return Result<KnowledgePackPayload, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "Pack archive is missing manifest.json."));
        }

        try
        {
            var manifest = KnowledgePackManifest.Parse(manifestJson);
            var blocks = string.IsNullOrWhiteSpace(blocksJson)
                ? []
                : JsonSerializer.Deserialize<List<PackBlockPayload>>(blocksJson, JsonOptions) ?? [];
            var rules = string.IsNullOrWhiteSpace(rulesJson)
                ? []
                : JsonSerializer.Deserialize<List<PackRulePayload>>(rulesJson, JsonOptions) ?? [];

            var canonicalBundle = $"{MarkdownNormalizer.NormalizeToLf(blocksJson ?? "[]")}\n{MarkdownNormalizer.NormalizeToLf(rulesJson ?? "[]")}";
            return Result<KnowledgePackPayload, AppError>.Ok(new KnowledgePackPayload(
                manifest,
                manifestJson,
                sourceLabel,
                canonicalBundle,
                blocks,
                rules));
        }
        catch (JsonException ex)
        {
            return Result<KnowledgePackPayload, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: ex.Message));
        }
    }

    private static Result<KnowledgePackPayload, AppError> ParseBundleJson(string jsonText, string sourceLabel)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            var root = doc.RootElement;
            var manifestJson = root.TryGetProperty("manifest", out var mElem)
                ? mElem.GetRawText()
                : jsonText;
            var manifest = KnowledgePackManifest.Parse(manifestJson);

            var blocksJson = root.TryGetProperty("blocks", out var bElem) ? bElem.GetRawText() : "[]";
            var rulesJson = root.TryGetProperty("rules", out var rElem) ? rElem.GetRawText() : "[]";

            var blocks = JsonSerializer.Deserialize<List<PackBlockPayload>>(blocksJson, JsonOptions) ?? [];
            var rules = JsonSerializer.Deserialize<List<PackRulePayload>>(rulesJson, JsonOptions) ?? [];

            var canonicalBundle = $"{MarkdownNormalizer.NormalizeToLf(blocksJson)}\n{MarkdownNormalizer.NormalizeToLf(rulesJson)}";
            return Result<KnowledgePackPayload, AppError>.Ok(new KnowledgePackPayload(
                manifest,
                manifestJson,
                sourceLabel,
                canonicalBundle,
                blocks,
                rules));
        }
        catch (JsonException ex)
        {
            return Result<KnowledgePackPayload, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: ex.Message));
        }
    }

    private static async Task<string> ReadEntryTextAsync(ZipArchiveEntry entry, CancellationToken ct)
    {
        await using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
    }
}
