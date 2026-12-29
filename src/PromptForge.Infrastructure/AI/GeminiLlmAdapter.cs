using System.Net;
using System.Text;
using System.Text.Json;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Models;

namespace PromptForge.Infrastructure.AI;

public sealed class GeminiLlmAdapter : ILlmProviderPort
{
    public const string DefaultGeminiBaseUrl = "https://generativelanguage.googleapis.com/v1beta";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISecretStorePort _secretStore;

    public string ProviderKey => "gemini";

    public GeminiLlmAdapter(IHttpClientFactory httpClientFactory, ISecretStorePort secretStore)
    {
        _httpClientFactory = httpClientFactory;
        _secretStore = secretStore;
    }

    public async Task<Result<StagingProposalDto, AppError>> ExtractKnowledgeAsync(
        SanitizedDocument document,
        LlmRequestOptions options,
        CancellationToken ct = default)
    {
        var secretKeyName = string.IsNullOrWhiteSpace(options.SecretKeyName) ? "gemini_api_key" : options.SecretKeyName;
        var keyRes = await _secretStore.GetSecretAsync(secretKeyName, ct).ConfigureAwait(false);
        if (keyRes.IsFailure)
        {
            return Result<StagingProposalDto, AppError>.Fail(keyRes.Error!);
        }

        var apiKey = keyRes.Value;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return Result<StagingProposalDto, AppError>.Fail(
                AppError.Create(ErrorCodes.AiKeyMissing, technicalDetail: $"Missing Gemini API key '{secretKeyName}'."));
        }

        var baseUrl = (string.IsNullOrWhiteSpace(options.BaseUrl) ? DefaultGeminiBaseUrl : options.BaseUrl).TrimEnd('/');
        var model = string.IsNullOrWhiteSpace(options.Model) ? "gemini-2.5-flash" : options.Model;
        var endpoint = $"{baseUrl}/models/{Uri.EscapeDataString(model)}:generateContent";

        var payload = new
        {
            systemInstruction = new
            {
                parts = new[] { new { text = document.SystemInstruction } }
            },
            contents = new[]
            {
                new
                {
                    role = "user",
                    parts = new[] { new { text = document.FramedPrompt } }
                }
            },
            generationConfig = new
            {
                temperature = options.Temperature,
                maxOutputTokens = options.MaxTokens,
                responseMimeType = "application/json"
            }
        };

        try
        {
            var client = _httpClientFactory.CreateClient(OpenAiCompatibleLlmAdapter.HttpClientName);
            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);

            using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.AiQuotaExceeded, technicalDetail: "Gemini returned HTTP 429."));
            }

            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.AiKeyMissing, technicalDetail: $"Gemini rejected API key (HTTP {(int)resp.StatusCode})."));
            }

            if (!resp.IsSuccessStatusCode)
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.SyncNetworkError, technicalDetail: $"Gemini HTTP {(int)resp.StatusCode}."));
            }

            var rawBody = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(rawBody);
            string? text = null;
            if (doc.RootElement.TryGetProperty("candidates", out var candidates) &&
                candidates.ValueKind == JsonValueKind.Array &&
                candidates.GetArrayLength() > 0 &&
                candidates[0].TryGetProperty("content", out var contentEl) &&
                contentEl.TryGetProperty("parts", out var parts) &&
                parts.ValueKind == JsonValueKind.Array &&
                parts.GetArrayLength() > 0 &&
                parts[0].TryGetProperty("text", out var textEl))
            {
                text = textEl.GetString();
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "Empty Gemini response."));
            }

            var proposal = JsonSerializer.Deserialize<StagingProposalDto>(text, JsonOptions);
            if (proposal is null)
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "Failed to parse Gemini StagingProposalDto."));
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
        var secretKeyName = string.IsNullOrWhiteSpace(options?.SecretKeyName) ? "gemini_api_key" : options!.SecretKeyName;
        var keyRes = await _secretStore.GetSecretAsync(secretKeyName, ct).ConfigureAwait(false);
        if (keyRes.IsFailure)
        {
            return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(keyRes.Error!);
        }

        var apiKey = keyRes.Value;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(
                AppError.Create(ErrorCodes.AiKeyMissing, technicalDetail: $"Missing Gemini API key '{secretKeyName}'."));
        }

        var baseUrl = (string.IsNullOrWhiteSpace(options?.BaseUrl) ? DefaultGeminiBaseUrl : options!.BaseUrl).TrimEnd('/');
        var endpoint = $"{baseUrl}/models";

        try
        {
            var client = _httpClientFactory.CreateClient(OpenAiCompatibleLlmAdapter.HttpClientName);
            using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
            req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);

            using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(
                    AppError.Create(ErrorCodes.AiKeyMissing, technicalDetail: $"Gemini rejected API key (HTTP {(int)resp.StatusCode})."));
            }

            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(
                    AppError.Create(ErrorCodes.AiQuotaExceeded, technicalDetail: "Gemini returned HTTP 429."));
            }

            if (!resp.IsSuccessStatusCode)
            {
                return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(
                    AppError.Create(ErrorCodes.SyncNetworkError, technicalDetail: $"Gemini models HTTP {(int)resp.StatusCode}."));
            }

            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var models = new List<LlmModelInfo>();
            if (doc.RootElement.TryGetProperty("models", out var modelsArr) && modelsArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in modelsArr.EnumerateArray())
                {
                    if (!m.TryGetProperty("name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    var rawName = nameEl.GetString() ?? string.Empty;
                    var modelId = rawName.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                        ? rawName["models/".Length..]
                        : rawName;
                    if (string.IsNullOrWhiteSpace(modelId))
                    {
                        continue;
                    }

                    var maxTokens = m.TryGetProperty("inputTokenLimit", out var tokEl) && tokEl.TryGetInt32(out var tokVal)
                        ? tokVal
                        : 1_000_000;
                    models.Add(new LlmModelInfo(modelId, ProviderKey, maxTokens));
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
}
