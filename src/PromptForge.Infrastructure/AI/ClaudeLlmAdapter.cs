using System.Net;
using System.Text;
using System.Text.Json;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Models;

namespace PromptForge.Infrastructure.AI;

public sealed class ClaudeLlmAdapter : ILlmProviderPort
{
    public const string DefaultClaudeBaseUrl = "https://api.anthropic.com/v1";
    public const string AnthropicVersion = "2023-06-01";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISecretStorePort _secretStore;

    public string ProviderKey => "claude";

    public ClaudeLlmAdapter(IHttpClientFactory httpClientFactory, ISecretStorePort secretStore)
    {
        _httpClientFactory = httpClientFactory;
        _secretStore = secretStore;
    }

    public async Task<Result<StagingProposalDto, AppError>> ExtractKnowledgeAsync(
        SanitizedDocument document,
        LlmRequestOptions options,
        CancellationToken ct = default)
    {
        var secretKeyName = string.IsNullOrWhiteSpace(options.SecretKeyName) ? "claude_api_key" : options.SecretKeyName;
        var keyRes = await _secretStore.GetSecretAsync(secretKeyName, ct).ConfigureAwait(false);
        if (keyRes.IsFailure)
        {
            return Result<StagingProposalDto, AppError>.Fail(keyRes.Error!);
        }

        var apiKey = keyRes.Value;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return Result<StagingProposalDto, AppError>.Fail(
                AppError.Create(ErrorCodes.AiKeyMissing, technicalDetail: $"Missing Claude API key '{secretKeyName}'."));
        }

        var baseUrl = (string.IsNullOrWhiteSpace(options.BaseUrl) ? DefaultClaudeBaseUrl : options.BaseUrl).TrimEnd('/');
        var model = string.IsNullOrWhiteSpace(options.Model) ? "claude-3-5-sonnet-latest" : options.Model;
        var endpoint = $"{baseUrl}/messages";

        var payload = new
        {
            model,
            max_tokens = Math.Max(512, options.MaxTokens),
            temperature = options.Temperature,
            system = $"{document.SystemInstruction}\nReturn ONLY valid JSON matching {{ \"blocks\": [...], \"rules\": [...] }} with no markdown fences.",
            messages = new[]
            {
                new { role = "user", content = document.FramedPrompt }
            }
        };

        try
        {
            var client = _httpClientFactory.CreateClient(OpenAiCompatibleLlmAdapter.HttpClientName);
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            req.Headers.TryAddWithoutValidation("x-api-key", apiKey);
            req.Headers.TryAddWithoutValidation("anthropic-version", AnthropicVersion);

            using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.AiQuotaExceeded, technicalDetail: "Claude returned HTTP 429."));
            }

            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.AiKeyMissing, technicalDetail: $"Claude rejected API key (HTTP {(int)resp.StatusCode})."));
            }

            if (!resp.IsSuccessStatusCode)
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.SyncNetworkError, technicalDetail: $"Claude HTTP {(int)resp.StatusCode}."));
            }

            var rawBody = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(rawBody);
            string? text = null;
            if (doc.RootElement.TryGetProperty("content", out var contentArr) &&
                contentArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var block in contentArr.EnumerateArray())
                {
                    if (block.TryGetProperty("text", out var textEl) && textEl.ValueKind == JsonValueKind.String)
                    {
                        text = textEl.GetString();
                        if (!string.IsNullOrWhiteSpace(text)) break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "Empty Claude response."));
            }

            var cleaned = StripJsonFences(text);
            var proposal = JsonSerializer.Deserialize<StagingProposalDto>(cleaned, JsonOptions);
            if (proposal is null)
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "Failed to parse Claude StagingProposalDto."));
            }

            return Result<StagingProposalDto, AppError>.Ok(new StagingProposalDto(
                proposal.Blocks ?? [],
                proposal.Rules ?? []));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Result<StagingProposalDto, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (JsonException ex)
        {
            return Result<StagingProposalDto, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: ex.Message));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return Result<StagingProposalDto, AppError>.Fail(
                AppError.Create(ErrorCodes.SyncNetworkError, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<IReadOnlyList<LlmModelInfo>, AppError>> ListAvailableModelsAsync(
        LlmRequestOptions? options = null,
        CancellationToken ct = default)
    {
        var secretKeyName = string.IsNullOrWhiteSpace(options?.SecretKeyName) ? "claude_api_key" : options!.SecretKeyName;
        var keyRes = await _secretStore.GetSecretAsync(secretKeyName, ct).ConfigureAwait(false);
        if (keyRes.IsFailure)
        {
            return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(keyRes.Error!);
        }

        var apiKey = keyRes.Value;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(
                AppError.Create(ErrorCodes.AiKeyMissing, technicalDetail: $"Missing Claude API key '{secretKeyName}'."));
        }

        var baseUrl = (string.IsNullOrWhiteSpace(options?.BaseUrl) ? DefaultClaudeBaseUrl : options!.BaseUrl).TrimEnd('/');
        var endpoint = $"{baseUrl}/models";

        try
        {
            var client = _httpClientFactory.CreateClient(OpenAiCompatibleLlmAdapter.HttpClientName);
            using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
            req.Headers.TryAddWithoutValidation("x-api-key", apiKey);
            req.Headers.TryAddWithoutValidation("anthropic-version", AnthropicVersion);

            using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(
                    AppError.Create(ErrorCodes.AiKeyMissing, technicalDetail: $"Claude rejected API key (HTTP {(int)resp.StatusCode})."));
            }

            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(
                    AppError.Create(ErrorCodes.AiQuotaExceeded, technicalDetail: "Claude returned HTTP 429."));
            }

            if (!resp.IsSuccessStatusCode)
            {
                return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(
                    AppError.Create(ErrorCodes.SyncNetworkError, technicalDetail: $"Claude models HTTP {(int)resp.StatusCode}."));
            }

            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var models = new List<LlmModelInfo>();
            if (doc.RootElement.TryGetProperty("data", out var dataArr) && dataArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in dataArr.EnumerateArray())
                {
                    if (m.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                    {
                        var id = idEl.GetString();
                        if (!string.IsNullOrWhiteSpace(id))
                        {
                            models.Add(new LlmModelInfo(id, ProviderKey, 200_000));
                        }
                    }
                }
            }

            return Result<IReadOnlyList<LlmModelInfo>, AppError>.Ok(models);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(
                AppError.Create(ErrorCodes.SyncNetworkError, technicalDetail: ex.Message));
        }
    }

    private static string StripJsonFences(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0)
            {
                trimmed = trimmed[(firstNewline + 1)..];
            }

            if (trimmed.EndsWith("```", StringComparison.Ordinal))
            {
                trimmed = trimmed[..^3];
            }
        }

        return trimmed.Trim();
    }
}
