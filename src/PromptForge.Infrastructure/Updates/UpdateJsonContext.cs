using System.Text.Json.Serialization;
using PromptForge.Domain.Models;

namespace PromptForge.Infrastructure.Updates;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    WriteIndented = true)]
[JsonSerializable(typeof(UpdateManifest))]
[JsonSerializable(typeof(UpdateChangelog))]
[JsonSerializable(typeof(PendingUpdateCleanup))]
public sealed partial class UpdateJsonContext : JsonSerializerContext
{
}
