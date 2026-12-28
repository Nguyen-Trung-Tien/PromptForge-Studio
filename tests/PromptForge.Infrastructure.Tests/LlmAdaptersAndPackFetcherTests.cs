using System.IO.Compression;
using System.Net;
using System.Text;
using FluentAssertions;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Infrastructure.AI;
using PromptForge.Infrastructure.Security;
using PromptForge.Infrastructure.Sync;
using Xunit;

namespace PromptForge.Infrastructure.Tests;

public sealed class LlmAdaptersAndPackFetcherTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class InMemorySecretStore(Dictionary<string, string>? initial = null) : ISecretStorePort
    {
        private readonly Dictionary<string, string> _secrets = initial ?? new(StringComparer.OrdinalIgnoreCase);

        public Task<Result<Unit, AppError>> SetSecretAsync(string keyName, string plaintextValue, CancellationToken ct = default)
        {
            _secrets[keyName] = plaintextValue;
            return Task.FromResult(Result<Unit, AppError>.Ok(Unit.Value));
        }

        public Task<Result<string?, AppError>> GetSecretAsync(string keyName, CancellationToken ct = default) =>
            Task.FromResult(Result<string?, AppError>.Ok(_secrets.TryGetValue(keyName, out var v) ? v : null));

        public Task<Result<Unit, AppError>> DeleteSecretAsync(string keyName, CancellationToken ct = default)
        {
            _secrets.Remove(keyName);
            return Task.FromResult(Result<Unit, AppError>.Ok(Unit.Value));
        }

        public Task<Result<bool, AppError>> HasSecretAsync(string keyName, CancellationToken ct = default) =>
            Task.FromResult(Result<bool, AppError>.Ok(_secrets.ContainsKey(keyName)));
    }

    private static SanitizedDocument MakeDoc() =>
        new("doc.md", "content", "abc123", "system", "<untrusted_document nonce=\"abc123\">content</untrusted_document>");

    [Fact]
    public async Task OpenAiCompatibleAdapter_ShouldHandleMissingKey_Quota429_AndLocalOllamaWithoutKey()
    {
        var okJson = """{"choices":[{"message":{"content":"{\"blocks\":[{\"slug\":\"b1\",\"phaseKey\":\"phase_1\",\"platformKey\":\"DESKTOP_NATIVE\",\"category\":\"core\",\"title\":\"T\",\"contentMd\":\"Hello\"}],\"rules\":[]}"}}]}""";

        // 1. Missing API key on OpenAI Cloud -> AI_KEY_MISSING
        var emptyStore = new InMemorySecretStore();
        var cloudAdapter = new OpenAiCompatibleLlmAdapter(
            new StubFactory(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))),
            emptyStore,
            providerKey: "openai",
            defaultBaseUrl: OpenAiCompatibleLlmAdapter.DefaultOpenAiBaseUrl,
            requireApiKey: true);

        var missingKeyRes = await cloudAdapter.ExtractKnowledgeAsync(MakeDoc(), new LlmRequestOptions("gpt-4o-mini"));
        missingKeyRes.IsFailure.Should().BeTrue();
        missingKeyRes.Error!.Code.Should().Be(ErrorCodes.AiKeyMissing);

        // 2. HTTP 429 -> AI_QUOTA_EXCEEDED
        var populatedStore = new InMemorySecretStore(new Dictionary<string, string> { ["openai_api_key"] = "sk-test-12345678" });
        var quotaAdapter = new OpenAiCompatibleLlmAdapter(
            new StubFactory(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests))),
            populatedStore,
            providerKey: "openai",
            defaultBaseUrl: OpenAiCompatibleLlmAdapter.DefaultOpenAiBaseUrl,
            requireApiKey: true);

        var quotaRes = await quotaAdapter.ExtractKnowledgeAsync(MakeDoc(), new LlmRequestOptions("gpt-4o-mini"));
        quotaRes.IsFailure.Should().BeTrue();
        quotaRes.Error!.Code.Should().Be(ErrorCodes.AiQuotaExceeded);

        // 3. Local Ollama without API key -> succeeds and parses Structured JSON
        var ollamaAdapter = new OpenAiCompatibleLlmAdapter(
            new StubFactory(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(okJson, Encoding.UTF8, "application/json")
            })),
            emptyStore,
            providerKey: "ollama-compatible",
            defaultBaseUrl: "http://localhost:11434/v1",
            requireApiKey: false);

        var ollamaRes = await ollamaAdapter.ExtractKnowledgeAsync(MakeDoc(), new LlmRequestOptions("qwen2.5-coder:7b"));
        ollamaRes.IsSuccess.Should().BeTrue();
        ollamaRes.Value!.Blocks.Should().ContainSingle(b => b.Slug == "b1");
    }

    [Fact]
    public async Task GeminiAdapter_ShouldHandleMissingKey_Quota429_AndStructuredJsonSuccess()
    {
        var emptyStore = new InMemorySecretStore();
        var missingAdapter = new GeminiLlmAdapter(
            new StubFactory(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))),
            emptyStore);

        var missingRes = await missingAdapter.ExtractKnowledgeAsync(MakeDoc(), new LlmRequestOptions("gemini-2.5-flash"));
        missingRes.IsFailure.Should().BeTrue();
        missingRes.Error!.Code.Should().Be(ErrorCodes.AiKeyMissing);

        var store = new InMemorySecretStore(new Dictionary<string, string> { ["gemini_api_key"] = "AIzaSyTest12345678901234567890" });
        var quotaAdapter = new GeminiLlmAdapter(
            new StubFactory(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests))),
            store);
        var quotaRes = await quotaAdapter.ExtractKnowledgeAsync(MakeDoc(), new LlmRequestOptions("gemini-2.5-flash"));
        quotaRes.IsFailure.Should().BeTrue();
        quotaRes.Error!.Code.Should().Be(ErrorCodes.AiQuotaExceeded);

        var geminiJson = """{"candidates":[{"content":{"parts":[{"text":"{\"blocks\":[{\"slug\":\"gem-1\",\"phaseKey\":\"phase_2\",\"platformKey\":\"DESKTOP_NATIVE\",\"category\":\"ai\",\"title\":\"Gem\",\"contentMd\":\"Body\"}],\"rules\":[]}"}]}}]}""";
        string? capturedHeader = null;
        var okAdapter = new GeminiLlmAdapter(
            new StubFactory(new StubHandler(req =>
            {
                capturedHeader = req.Headers.TryGetValues("x-goog-api-key", out var vals) ? vals.FirstOrDefault() : null;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(geminiJson, Encoding.UTF8, "application/json")
                };
            })),
            store);

        var okRes = await okAdapter.ExtractKnowledgeAsync(MakeDoc(), new LlmRequestOptions("gemini-2.5-flash"));
        okRes.IsSuccess.Should().BeTrue();
        okRes.Value!.Blocks.Should().ContainSingle(b => b.Slug == "gem-1");
        capturedHeader.Should().Be("AIzaSyTest12345678901234567890");
    }

    [Fact]
    public async Task HttpPackFetcher_ShouldRejectNonHttpsUrl_AndBlockZipSlipArchive()
    {
        using var temp = new TempAppPaths();
        var fetcher = new HttpPackFetcher(
            new StubFactory(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))),
            new FileSystemGuard());

        // Non-HTTPS URL blocked
        var httpRes = await fetcher.FetchPackAsync("http://insecure.example.test/pack.zip");
        httpRes.IsFailure.Should().BeTrue();
        httpRes.Error!.Code.Should().Be(ErrorCodes.SyncNetworkError);

        // Zip Slip archive blocked
        var evilZipPath = Path.Combine(temp.Paths.BaseDirectory, "evil-slip.zip");
        using (var fs = new FileStream(evilZipPath, FileMode.Create, FileAccess.Write))
        using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("../../escape.txt");
            await using var sw = new StreamWriter(entry.Open());
            await sw.WriteAsync("malicious");
        }

        var zipSlipRes = await fetcher.FetchPackAsync(evilZipPath);
        zipSlipRes.IsFailure.Should().BeTrue();
        zipSlipRes.Error!.Code.Should().Be(ErrorCodes.IoPathDenied);
    }
}
