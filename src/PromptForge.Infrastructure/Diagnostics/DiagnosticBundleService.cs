using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Models;
using PromptForge.Infrastructure.Logging;
using PromptForge.Infrastructure.Storage;

namespace PromptForge.Infrastructure.Diagnostics;

public sealed partial class DiagnosticBundleService : IDiagnosticBundleService
{
    public const int MaxLogFiles = 5;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    [GeneratedRegex(@"(?i)([A-Za-z]:\\Users\\)([^\\/:*?""<>|\r\n]+)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex WindowsUserPathRegex();

    [GeneratedRegex(@"(?i)(/Users/|/home/)([^/\s""']+)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex UnixUserPathRegex();

    [GeneratedRegex(@"\bgithub_pat_[A-Za-z0-9_]{8,}\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex GitHubPatRegex();

    private readonly AppPaths _paths;
    private readonly IKnowledgeRepository _repository;

    public DiagnosticBundleService(AppPaths paths, IKnowledgeRepository repository)
    {
        _paths = paths;
        _repository = repository;
    }

    public async Task<Result<string, AppError>> ExportBundleAsync(
        string destinationDirectoryOrZipPath,
        string appVersion,
        int dpiScalePercent = 100,
        CancellationToken ct = default)
    {
        var correlationId = Guid.NewGuid().ToString("N");

        if (string.IsNullOrWhiteSpace(destinationDirectoryOrZipPath))
        {
            return Result<string, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationRequiredField, correlationId, technicalDetail: "Destination path is required."));
        }

        var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd_HHmmss");
        var zipPath = destinationDirectoryOrZipPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFullPath(destinationDirectoryOrZipPath)
            : Path.Combine(Path.GetFullPath(destinationDirectoryOrZipPath), $"PromptForge_Diagnostics_{timestamp}.zip");

        var parentDir = Path.GetDirectoryName(zipPath);
        if (!string.IsNullOrWhiteSpace(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        var packVersion = "unknown";
        var packRes = await _repository.GetActivePackAsync(ct).ConfigureAwait(false);
        if (packRes.IsSuccess && packRes.Value is not null)
        {
            packVersion = packRes.Value.PackVersion;
        }

        var dbSize = File.Exists(_paths.DatabasePath) ? new FileInfo(_paths.DatabasePath).Length : 0L;
        var sysInfo = new DiagnosticSystemInfo(
            Environment.OSVersion.VersionString,
            appVersion,
            packVersion,
            dpiScalePercent,
            dbSize,
            DateTimeOffset.UtcNow);

        var tmpPath = $"{zipPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
            {
                // 1. system-info.json
                var infoEntry = archive.CreateEntry("system-info.json", CompressionLevel.Optimal);
                await using (var infoStream = infoEntry.Open())
                {
                    var infoJson = ScrubDiagnosticsText(JsonSerializer.Serialize(sysInfo, JsonOptions));
                    await infoStream.WriteAsync(Encoding.UTF8.GetBytes(infoJson), ct).ConfigureAwait(false);
                }

                // 2. Up to 5 most recent Serilog log files (scrubbed)
                if (Directory.Exists(_paths.LogsDirectory))
                {
                    var logFiles = new DirectoryInfo(_paths.LogsDirectory)
                        .GetFiles("*.log")
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .Take(MaxLogFiles)
                        .ToList();

                    foreach (var logFile in logFiles)
                    {
                        ct.ThrowIfCancellationRequested();
                        string rawLog;
                        await using (var logStream = new FileStream(logFile.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (var reader = new StreamReader(logStream, Encoding.UTF8))
                        {
                            rawLog = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
                        }

                        var scrubbed = ScrubDiagnosticsText(rawLog);
                        var entry = archive.CreateEntry($"logs/{logFile.Name}", CompressionLevel.Optimal);
                        await using var entryStream = entry.Open();
                        await entryStream.WriteAsync(Encoding.UTF8.GetBytes(scrubbed), ct).ConfigureAwait(false);
                    }
                }
            }

            File.Move(tmpPath, zipPath, overwrite: true);

            await _repository.AppendAuditLogAsync(new AuditLogEntry(
                correlationId,
                "DIAGNOSTIC_BUNDLE_EXPORTED",
                "DIAGNOSTICS",
                Path.GetFileName(zipPath),
                JsonSerializer.Serialize(new { fileName = Path.GetFileName(zipPath), appVersion }),
                DateTimeOffset.UtcNow.ToString("O")), ct).ConfigureAwait(false);

            return Result<string, AppError>.Ok(zipPath);
        }
        catch (OperationCanceledException)
        {
            TryDelete(tmpPath);
            return Result<string, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled, correlationId));
        }
        catch (IOException ex)
        {
            TryDelete(tmpPath);
            return Result<string, AppError>.Fail(
                AppError.Create(ErrorCodes.IoFileLocked, correlationId, technicalDetail: ex.Message));
        }
    }

    public static string ScrubDiagnosticsText(string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return input;
        }

        var result = SecretScrubbingEnricher.ScrubText(input);
        result = GitHubPatRegex().Replace(result, SecretScrubbingEnricher.RedactedValue);
        result = WindowsUserPathRegex().Replace(result, "$1<REDACTED>");
        result = UnixUserPathRegex().Replace(result, "$1<REDACTED>");

        var currentUser = Environment.UserName;
        if (!string.IsNullOrWhiteSpace(currentUser) && currentUser.Length >= 3)
        {
            result = result.Replace(currentUser, "<REDACTED>", StringComparison.OrdinalIgnoreCase);
        }

        return result;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }
}
