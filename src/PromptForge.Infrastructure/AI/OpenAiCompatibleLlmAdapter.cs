using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Models;

namespace PromptForge.Infrastructure.AI;

public sealed class OpenAiCompatibleLlmAdapter : ILlmProviderPort
{
    public const string HttpClientName = "PromptForge.Llm";
    public const string DefaultOpenAiBaseUrl = "https://api.openai.com/v1";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISecretStorePort _secretStore;
    private readonly string _defaultBaseUrl;
    private readonly bool _requireApiKey;

    public string ProviderKey { get; }

    public OpenAiCompatibleLlmAdapter(
        IHttpClientFactory httpClientFactory,
        ISecretStorePort secretStore,
        string providerKey = "openai",
        string defaultBaseUrl = DefaultOpenAiBaseUrl,
        bool requireApiKey = true)
    {
        _httpClientFactory = httpClientFactory;
        _secretStore = secretStore;
        ProviderKey = providerKey;
        _defaultBaseUrl = defaultBaseUrl.TrimEnd('/');
        _requireApiKey = requireApiKey;
    }

    public async Task<Result<StagingProposalDto, AppError>> ExtractKnowledgeAsync(
        SanitizedDocument document,
        LlmRequestOptions options,
        CancellationToken ct = default)
    {
        var baseUrl = (string.IsNullOrWhiteSpace(options.BaseUrl) ? _defaultBaseUrl : options.BaseUrl).TrimEnd('/');
        var secretKeyName = string.IsNullOrWhiteSpace(options.SecretKeyName) ? $"{ProviderKey}_api_key" : options.SecretKeyName;

        string? apiKey = null;
        var keyRes = await _secretStore.GetSecretAsync(secretKeyName, ct).ConfigureAwait(false);
        if (keyRes.IsFailure)
        {
            return Result<StagingProposalDto, AppError>.Fail(keyRes.Error!);
        }

        apiKey = keyRes.Value;
        if (_requireApiKey && string.IsNullOrWhiteSpace(apiKey) && !IsLocalhost(baseUrl))
        {
            return Result<StagingProposalDto, AppError>.Fail(
                AppError.Create(ErrorCodes.AiKeyMissing, technicalDetail: $"Missing API key '{secretKeyName}' for provider '{ProviderKey}'."));
        }

        var requestPayload = new
        {
            model = options.Model,
            temperature = options.Temperature,
            max_tokens = options.MaxTokens,
            response_format = new { type = "json_object" },
            messages = new object[]
            {
                new { role = "system", content = document.SystemInstruction },
                new { role = "user", content = document.FramedPrompt }
            }
        };

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions")
            {
                Content = new StringContent(JsonSerializer.Serialize(requestPayload), Encoding.UTF8, "application/json")
            };

            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            }

            using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.AiQuotaExceeded, technicalDetail: "Provider returned HTTP 429."));
            }

            if (resp.StatusCode == HttpStatusCode.Unauthorized)
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.AiKeyMissing, technicalDetail: "Provider rejected API key (HTTP 401)."));
            }

            if (!resp.IsSuccessStatusCode)
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.SyncNetworkError, technicalDetail: $"LLM HTTP {(int)resp.StatusCode}."));
            }

            var rawBody = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(rawBody);
            string? content = null;
            if (doc.RootElement.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0 &&
                choices[0].TryGetProperty("message", out var messageEl) &&
                messageEl.TryGetProperty("content", out var contentEl))
            {
                content = contentEl.GetString();
            }

            if (string.IsNullOrWhiteSpace(content))
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "Empty LLM response content."));
            }

            var proposal = JsonSerializer.Deserialize<StagingProposalDto>(content, JsonOptions);
            if (proposal is null)
            {
                return Result<StagingProposalDto, AppError>.Fail(
                    AppError.Create(ErrorCodes.ValidationSchemaFailed, technicalDetail: "Could not deserialize StagingProposalDto."));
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
        var baseUrl = (string.IsNullOrWhiteSpace(options?.BaseUrl) ? _defaultBaseUrl : options!.BaseUrl!).TrimEnd('/');
        var secretKeyName = string.IsNullOrWhiteSpace(options?.SecretKeyName) ? $"{ProviderKey}_api_key" : options!.SecretKeyName!;

        var keyRes = await _secretStore.GetSecretAsync(secretKeyName, ct).ConfigureAwait(false);
        var apiKey = keyRes.IsSuccess ? keyRes.Value : null;

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/models");
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            }

            using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(
                    AppError.Create(ErrorCodes.SyncNetworkError, technicalDetail: $"Model list HTTP {(int)resp.StatusCode}."));
            }

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var models = new List<LlmModelInfo>();
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in data.EnumerateArray())
                {
                    if (item.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
                    {
                        models.Add(new LlmModelInfo(idProp.GetString()!, ProviderKey, 128_000));
                    }
                }
            }

            return Result<IReadOnlyList<LlmModelInfo>, AppError>.Ok(models);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            return Result<IReadOnlyList<LlmModelInfo>, AppError>.Fail(
                AppError.Create(ErrorCodes.SyncNetworkError, technicalDetail: ex.Message));
        }
    }

    private static bool IsLocalhost(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsLoopback;
}
