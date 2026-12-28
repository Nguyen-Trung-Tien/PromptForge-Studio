using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Models;
using PromptForge.Domain.Text;

namespace PromptForge.Infrastructure.Workspace;

public sealed class ExportBridgeService : IExportBridgeService
{
    private readonly IFileSystemGuard _guard;
    private readonly IKnowledgeRepository _repository;

    public ExportBridgeService(IFileSystemGuard guard, IKnowledgeRepository repository)
    {
        _guard = guard;
        _repository = repository;
    }

    public async Task<Result<ExportWriteSummary, AppError>> ExportZipAsync(
        CompiledPromptBundle bundle,
        string destinationZipPath,
        IReadOnlyList<ExportFileEntry>? additionalAgentFiles = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        if (string.IsNullOrWhiteSpace(destinationZipPath))
        {
            return Result<ExportWriteSummary, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationRequiredField, technicalDetail: "destinationZipPath is required."));
        }

        var entries = BuildExportEntries(bundle, additionalAgentFiles);
        var fullZipPath = Path.GetFullPath(destinationZipPath);
        var dir = Path.GetDirectoryName(fullZipPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmpPath = $"{fullZipPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
            {
                foreach (var entry in entries)
                {
                    ct.ThrowIfCancellationRequested();
                    var zipEntry = archive.CreateEntry(entry.RelativePath, CompressionLevel.Optimal);
                    await using var entryStream = zipEntry.Open();
                    var bytes = Encoding.UTF8.GetBytes(MarkdownNormalizer.NormalizeToLf(entry.Content));
                    await entryStream.WriteAsync(bytes, ct).ConfigureAwait(false);
                }
            }

            File.Move(tmpPath, fullZipPath, overwrite: true);

            return Result<ExportWriteSummary, AppError>.Ok(new ExportWriteSummary(
                fullZipPath,
                entries.Count,
                entries.Select(e => e.RelativePath).ToList()));
        }
        catch (OperationCanceledException)
        {
            TryDeleteQuietly(tmpPath);
            return Result<ExportWriteSummary, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (IOException ex)
        {
            TryDeleteQuietly(tmpPath);
            return Result<ExportWriteSummary, AppError>.Fail(
                AppError.Create(ErrorCodes.IoFileLocked, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<ExportDiffPreview, AppError>> PreviewLocalRepoExportAsync(
        CompiledPromptBundle bundle,
        string repoRootPath,
        IReadOnlyList<ExportFileEntry>? additionalAgentFiles = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        var rootCheck = _guard.ValidatePath(repoRootPath, repoRootPath);
        if (rootCheck.IsFailure)
        {
            return Result<ExportDiffPreview, AppError>.Fail(rootCheck.Error!);
        }

        var normalizedRoot = rootCheck.Value!;
        var entries = BuildExportEntries(bundle, additionalAgentFiles);
        var diffs = new List<ExportFileDiff>(entries.Count);

        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            var pathCheck = _guard.ValidatePath(normalizedRoot, entry.RelativePath);
            if (pathCheck.IsFailure)
            {
                return Result<ExportDiffPreview, AppError>.Fail(pathCheck.Error!);
            }

            var targetPath = pathCheck.Value!;
            var newHash = MarkdownNormalizer.ComputeSha256Lf(entry.Content);

            if (!File.Exists(targetPath))
            {
                diffs.Add(new ExportFileDiff(entry.RelativePath, ExportDiffKind.Add, null, newHash, entry.Content));
            }
            else
            {
                var existingText = await File.ReadAllTextAsync(targetPath, Encoding.UTF8, ct).ConfigureAwait(false);
                var existingHash = MarkdownNormalizer.ComputeSha256Lf(existingText);
                var kind = string.Equals(existingHash, newHash, StringComparison.OrdinalIgnoreCase)
                    ? ExportDiffKind.Unchanged
                    : ExportDiffKind.Modify;
                diffs.Add(new ExportFileDiff(entry.RelativePath, kind, existingHash, newHash, entry.Content));
            }
        }

        return Result<ExportDiffPreview, AppError>.Ok(new ExportDiffPreview(normalizedRoot, diffs));
    }

    public async Task<Result<ExportWriteSummary, AppError>> WriteToLocalRepoAsync(
        CompiledPromptBundle bundle,
        string repoRootPath,
        IReadOnlyList<ExportFileEntry>? additionalAgentFiles = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var correlationId = Guid.NewGuid().ToString("N");

        var rootCheck = _guard.ValidatePath(repoRootPath, repoRootPath);
        if (rootCheck.IsFailure)
        {
            return Result<ExportWriteSummary, AppError>.Fail(rootCheck.Error!);
        }

        var normalizedRoot = rootCheck.Value!;
        var entries = BuildExportEntries(bundle, additionalAgentFiles);
        var writtenRelPaths = new List<string>(entries.Count);
        var auditFiles = new List<object>(entries.Count);
        var priorBackups = new List<(string Path, byte[]? OriginalBytes)>(entries.Count);

        void RollbackBatch()
        {
            for (var i = priorBackups.Count - 1; i >= 0; i--)
            {
                var (path, origBytes) = priorBackups[i];
                try
                {
                    if (origBytes is null)
                    {
                        if (File.Exists(path)) File.Delete(path);
                    }
                    else
                    {
                        File.WriteAllBytes(path, origBytes);
                    }
                }
                catch
                {
                    // Best-effort rollback
                }
            }
        }

        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();

            var pathCheck = _guard.ValidatePath(normalizedRoot, entry.RelativePath);
            if (pathCheck.IsFailure)
            {
                RollbackBatch();
                return Result<ExportWriteSummary, AppError>.Fail(pathCheck.Error!);
            }

            var targetPath = pathCheck.Value!;
            var parentDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            var normalizedContent = MarkdownNormalizer.NormalizeToLf(entry.Content);
            var newHash = MarkdownNormalizer.ComputeSha256Lf(normalizedContent);
            string? oldHash = null;
            byte[]? originalBytes = null;
            var tmpPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";

            try
            {
                if (File.Exists(targetPath))
                {
                    originalBytes = await File.ReadAllBytesAsync(targetPath, ct).ConfigureAwait(false);
                    oldHash = MarkdownNormalizer.ComputeSha256Lf(Encoding.UTF8.GetString(originalBytes));
                }

                await File.WriteAllTextAsync(tmpPath, normalizedContent, new UTF8Encoding(false), ct).ConfigureAwait(false);
                File.Move(tmpPath, targetPath, overwrite: true);
                priorBackups.Add((targetPath, originalBytes));
            }
            catch (OperationCanceledException)
            {
                TryDeleteQuietly(tmpPath);
                RollbackBatch();
                return Result<ExportWriteSummary, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled, correlationId));
            }
            catch (IOException ex)
            {
                TryDeleteQuietly(tmpPath);
                RollbackBatch();
                return Result<ExportWriteSummary, AppError>.Fail(
                    AppError.Create(ErrorCodes.IoFileLocked, correlationId, technicalDetail: ex.Message));
            }

            writtenRelPaths.Add(entry.RelativePath);
            auditFiles.Add(new { path = entry.RelativePath, oldSha256 = oldHash, newSha256 = newHash });
        }

        var auditEntry = new AuditLogEntry(
            correlationId,
            "REPO_EXPORT_WRITTEN",
            "LOCAL_REPO",
            bundle.PackId,
            JsonSerializer.Serialize(new { filesCount = writtenRelPaths.Count, files = auditFiles }),
            DateTimeOffset.UtcNow.ToString("O"));

        var auditRes = await _repository.AppendAuditLogAsync(auditEntry, ct).ConfigureAwait(false);
        if (auditRes.IsFailure)
        {
            return Result<ExportWriteSummary, AppError>.Fail(auditRes.Error!);
        }

        return Result<ExportWriteSummary, AppError>.Ok(new ExportWriteSummary(
            normalizedRoot,
            writtenRelPaths.Count,
            writtenRelPaths));
    }

    private static List<ExportFileEntry> BuildExportEntries(
        CompiledPromptBundle bundle,
        IReadOnlyList<ExportFileEntry>? additionalAgentFiles)
    {
        var entries = new List<ExportFileEntry>();

        for (var i = 0; i < bundle.Phases.Count; i++)
        {
            var phase = bundle.Phases[i];
            var fileName = $"prompts/{phase.PhaseKey.ToUpperInvariant()}.md";
            entries.Add(new ExportFileEntry(fileName, phase.MarkdownContent));
        }

        if (additionalAgentFiles is not null && additionalAgentFiles.Count > 0)
        {
            foreach (var extra in additionalAgentFiles)
            {
                entries.Add(new ExportFileEntry(extra.RelativePath.Replace('\\', '/'), extra.Content));
            }
        }
        else
        {
            entries.Add(new ExportFileEntry(
                ".agents/README.md",
                $"# Agent Governance ({bundle.Config.ProjectName})\nGenerated by PromptForge Studio (Pack {bundle.PackVersion}).\n"));
        }

        return entries;
    }

    private static void TryDeleteQuietly(string path)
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
