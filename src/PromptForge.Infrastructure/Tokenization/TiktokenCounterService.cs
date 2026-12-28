using System.Diagnostics;
using Microsoft.ML.Tokenizers;
using PromptForge.Application.Ports;
using PromptForge.Domain.Models;

namespace PromptForge.Infrastructure.Tokenization;

public sealed class TiktokenCounterService : ITokenCounterService
{
    private static readonly Lazy<TiktokenTokenizer> O200kTokenizer = new(
        () => TiktokenTokenizer.CreateForEncoding("o200k_base"),
        LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly Lazy<TiktokenTokenizer> Cl100kTokenizer = new(
        () => TiktokenTokenizer.CreateForEncoding("cl100k_base"),
        LazyThreadSafetyMode.ExecutionAndPublication);

    public TokenCountResult CountTokens(string text, TokenizerEncoding encoding = TokenizerEncoding.O200kBase)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new TokenCountResult(0, encoding, 0);
        }

        var sw = Stopwatch.StartNew();
        var tokenizer = encoding switch
        {
            TokenizerEncoding.Cl100kBase => Cl100kTokenizer.Value,
            _ => O200kTokenizer.Value
        };

        var count = tokenizer.CountTokens(text);
        sw.Stop();
        return new TokenCountResult(count, encoding, sw.Elapsed.TotalMilliseconds);
    }
}
