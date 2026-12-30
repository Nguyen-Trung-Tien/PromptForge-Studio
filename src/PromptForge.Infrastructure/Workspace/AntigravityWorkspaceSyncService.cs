using System.Text;
using System.Text.Json;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Models;
using PromptForge.Domain.Text;

namespace PromptForge.Infrastructure.Workspace;

public sealed class AntigravityWorkspaceSyncService : IAntigravityWorkspaceSyncService
{
    private const long MaxTextFileBytes = 1024 * 1024; // 1 MB per text file

    private static readonly HashSet<string> AllowedTextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".md", ".txt", ".json", ".yaml", ".yml", ".toml", ".xml", ".csv",
        ".ps1", ".sh", ".bat", ".cmd", ".py", ".js", ".ts", ".cs", ".sql",
        ".html", ".css", ".editorconfig", ".gitignore", ".mdc"
    };

    private readonly ILibraryRepository _library;
    private readonly IKnowledgeRepository _auditRepo;
    private readonly IFileSystemGuard _guard;

    public AntigravityWorkspaceSyncService(
        ILibraryRepository library,
        IKnowledgeRepository auditRepo,
        IFileSystemGuard guard)
    {
        _library = library;
        _auditRepo = auditRepo;
        _guard = guard;
    }

    public string GetDefaultGlobalAgentsRoot() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".agents");

    public async Task<Result<WorkspaceScanResult, AppError>> ScanWorkspaceAsync(
        string rootPath,
        bool isGlobal,
        CancellationToken ct = default)
    {
        var rootCheck = _guard.ValidatePath(rootPath, rootPath);
        if (rootCheck.IsFailure)
        {
            return Result<WorkspaceScanResult, AppError>.Fail(rootCheck.Error!);
        }

        var normalizedRoot = rootCheck.Value!;
        if (!Directory.Exists(normalizedRoot))
        {
            return Result<WorkspaceScanResult, AppError>.Ok(new WorkspaceScanResult(
                normalizedRoot,
                isGlobal,
                Array.Empty<ScannedRuleFile>(),
                Array.Empty<ScannedSkillPackage>()));
        }

        var rules = new List<ScannedRuleFile>();
        var skills = new List<ScannedSkillPackage>();

        try
        {
            // 1. Scan root AGENTS.md
            var agentsMdCheck = _guard.ValidatePath(normalizedRoot, "AGENTS.md");
            if (agentsMdCheck.IsSuccess && File.Exists(agentsMdCheck.Value!))
            {
                var text = await ReadTextIfValidAsync(agentsMdCheck.Value!, ct).ConfigureAwait(false);
                if (text is not null)
                {
                    rules.Add(new ScannedRuleFile(
                        Slug: "agents-md",
                        FileName: "AGENTS.md",
                        Title: ExtractMarkdownHeading(text) ?? "AGENTS.md",
                        RuleKind: AgentRuleKinds.AgentsMd,
                        ContentMd: MarkdownNormalizer.NormalizeToLf(text)));
                }
            }

            // 2. Scan rules directory (.agents/rules or rules for Global)
            var rulesRelDir = isGlobal ? "rules" : ".agents/rules";
            var rulesDirCheck = _guard.ValidatePath(normalizedRoot, rulesRelDir);
            if (rulesDirCheck.IsSuccess && Directory.Exists(rulesDirCheck.Value!))
            {
                foreach (var filePath in Directory.EnumerateFiles(rulesDirCheck.Value!, "*.md", SearchOption.TopDirectoryOnly)
                             .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                {
                    ct.ThrowIfCancellationRequested();
                    var fileCheck = _guard.ValidatePath(normalizedRoot, filePath);
                    if (fileCheck.IsFailure)
                    {
                        continue;
                    }

                    var text = await ReadTextIfValidAsync(fileCheck.Value!, ct).ConfigureAwait(false);
                    if (text is null)
                    {
                        continue;
                    }

                    var fileName = Path.GetFileName(fileCheck.Value!);
                    var slug = PromptVariableParser.Slugify(Path.GetFileNameWithoutExtension(fileName), "rule");
                    var title = ExtractMarkdownHeading(text) ?? Path.GetFileNameWithoutExtension(fileName);
                    rules.Add(new ScannedRuleFile(
                        slug,
                        fileName,
                        title,
                        AgentRuleKinds.RuleFile,
                        MarkdownNormalizer.NormalizeToLf(text)));
                }
            }

            // 3. Scan skills directory (.agents/skills or skills for Global)
            var skillsRelDir = isGlobal ? "skills" : ".agents/skills";
            var skillsDirCheck = _guard.ValidatePath(normalizedRoot, skillsRelDir);
            if (skillsDirCheck.IsSuccess && Directory.Exists(skillsDirCheck.Value!))
            {
                foreach (var skillDir in Directory.EnumerateDirectories(skillsDirCheck.Value!)
                             .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                {
                    ct.ThrowIfCancellationRequested();
                    var dirCheck = _guard.ValidatePath(normalizedRoot, skillDir);
                    if (dirCheck.IsFailure)
                    {
                        continue;
                    }

                    var pkg = await ScanSingleSkillDirectoryAsync(dirCheck.Value!, ct).ConfigureAwait(false);
                    if (pkg is not null)
                    {
                        skills.Add(pkg);
                    }
                }
            }

            return Result<WorkspaceScanResult, AppError>.Ok(new WorkspaceScanResult(
                normalizedRoot,
                isGlobal,
                rules,
                skills));
        }
        catch (OperationCanceledException)
        {
            return Result<WorkspaceScanResult, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (IOException ex)
        {
            return Result<WorkspaceScanResult, AppError>.Fail(
                AppError.Create(ErrorCodes.IoFileLocked, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<WorkspaceImportSummary, AppError>> ImportScannedWorkspaceAsync(
        string workspaceId,
        WorkspaceScanResult scanResult,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scanResult);

        var scope = scanResult.IsGlobal ? AssetScopes.Global : AssetScopes.Project;
        var now = DateTimeOffset.UtcNow.ToString("O");
        int rulesImported = 0;
        int skillsImported = 0;
        int skillFilesImported = 0;

        for (var i = 0; i < scanResult.Rules.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var r = scanResult.Rules[i];
            var existingRes = await _library.GetRuleBySlugAsync(r.Slug, ct).ConfigureAwait(false);
            var existing = existingRes.IsSuccess ? existingRes.Value : null;

            var ruleToSave = new AgentRuleItem(
                Id: existing?.Id ?? $"rul_{Guid.NewGuid():N}",
                Slug: r.Slug,
                FileName: r.FileName,
                Title: r.Title,
                Description: existing?.Description ?? string.Empty,
                RuleKind: r.RuleKind,
                Scope: existing?.Scope ?? scope,
                Priority: existing?.Priority ?? (i + 1) * 10,
                ContentMd: r.ContentMd,
                ContentHash: MarkdownNormalizer.ComputeSha256Lf(r.ContentMd),
                Version: existing?.Version ?? 1,
                CreatedAt: existing?.CreatedAt ?? now,
                UpdatedAt: now);

            var saveRes = await _library.UpsertRuleAsync(ruleToSave, ct).ConfigureAwait(false);
            if (saveRes.IsFailure || saveRes.Value is null)
            {
                return Result<WorkspaceImportSummary, AppError>.Fail(saveRes.Error!);
            }

            await _library.SetWorkspaceRuleEnabledAsync(workspaceId, saveRes.Value.Id, true, ct).ConfigureAwait(false);
            rulesImported++;
        }

        foreach (var s in scanResult.Skills)
        {
            ct.ThrowIfCancellationRequested();
            var existingRes = await _library.GetSkillBySlugAsync(s.Slug, ct).ConfigureAwait(false);
            var existing = existingRes.IsSuccess ? existingRes.Value : null;

            var skillToSave = new SkillItem(
                Id: existing?.Id ?? $"skl_{Guid.NewGuid():N}",
                Slug: s.Slug,
                Name: s.Name,
                Description: s.Description,
                Scope: existing?.Scope ?? scope,
                Tags: existing?.Tags ?? Array.Empty<string>(),
                Version: existing?.Version ?? 1,
                CreatedAt: existing?.CreatedAt ?? now,
                UpdatedAt: now);

            var saveSkillRes = await _library.UpsertSkillAsync(skillToSave, ct).ConfigureAwait(false);
            if (saveSkillRes.IsFailure || saveSkillRes.Value is null)
            {
                return Result<WorkspaceImportSummary, AppError>.Fail(saveSkillRes.Error!);
            }

            foreach (var (relPath, content) in s.Files)
            {
                var fileItem = new SkillFileItem(
                    Id: string.Empty,
                    SkillId: saveSkillRes.Value.Id,
                    RelativePath: relPath,
                    ContentText: content,
                    ContentHash: MarkdownNormalizer.ComputeSha256Lf(content),
                    UpdatedAt: now);
                var fRes = await _library.UpsertSkillFileAsync(fileItem, ct).ConfigureAwait(false);
                if (fRes.IsFailure)
                {
                    return Result<WorkspaceImportSummary, AppError>.Fail(fRes.Error!);
                }

                skillFilesImported++;
            }

            await _library.SetWorkspaceSkillEnabledAsync(workspaceId, saveSkillRes.Value.Id, true, ct).ConfigureAwait(false);
            skillsImported++;
        }

        return Result<WorkspaceImportSummary, AppError>.Ok(new WorkspaceImportSummary(
            rulesImported,
            skillsImported,
            skillFilesImported));
    }

    public async Task<Result<WorkspaceSyncDiffPreview, AppError>> PreviewSyncAsync(
        string workspaceId,
        CancellationToken ct = default)
    {
        var wsRes = await _library.GetWorkspaceByIdAsync(workspaceId, ct).ConfigureAwait(false);
        if (wsRes.IsFailure || wsRes.Value is null)
        {
            return Result<WorkspaceSyncDiffPreview, AppError>.Fail(
                wsRes.Error ?? AppError.Create(ErrorCodes.ValidationRequiredField, technicalDetail: "Workspace not found."));
        }

        var ws = wsRes.Value;
        var rootCheck = _guard.ValidatePath(ws.RootPath, ws.RootPath);
        if (rootCheck.IsFailure)
        {
            return Result<WorkspaceSyncDiffPreview, AppError>.Fail(rootCheck.Error!);
        }

        var normalizedRoot = rootCheck.Value!;
        var allRulesRes = await _library.SearchRulesAsync(ct: ct).ConfigureAwait(false);
        var allSkillsRes = await _library.SearchSkillsAsync(ct: ct).ConfigureAwait(false);
        var ruleAssignRes = await _library.GetWorkspaceRuleAssignmentsAsync(ws.Id, ct).ConfigureAwait(false);
        var skillAssignRes = await _library.GetWorkspaceSkillAssignmentsAsync(ws.Id, ct).ConfigureAwait(false);

        if (allRulesRes.IsFailure || allSkillsRes.IsFailure || ruleAssignRes.IsFailure || skillAssignRes.IsFailure)
        {
            return Result<WorkspaceSyncDiffPreview, AppError>.Fail(
                allRulesRes.Error ?? allSkillsRes.Error ?? ruleAssignRes.Error ?? skillAssignRes.Error!);
        }

        var ruleMap = allRulesRes.Value!.ToDictionary(r => r.Id, StringComparer.Ordinal);
        var skillMap = allSkillsRes.Value!.ToDictionary(s => s.Id, StringComparer.Ordinal);

        var diffs = new List<WorkspaceSyncFileDiff>();
        var seenRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Rules
        foreach (var assign in ruleAssignRes.Value!)
        {
            ct.ThrowIfCancellationRequested();
            if (!ruleMap.TryGetValue(assign.RuleId, out var rule))
            {
                continue;
            }

            var relPath = GetRuleRelativePath(rule, ws.IsGlobal);
            if (!seenRelPaths.Add(relPath))
            {
                continue;
            }

            var pathCheck = _guard.ValidatePath(normalizedRoot, relPath);
            if (pathCheck.IsFailure)
            {
                return Result<WorkspaceSyncDiffPreview, AppError>.Fail(pathCheck.Error!);
            }

            var fullPath = pathCheck.Value!;
            var exists = File.Exists(fullPath);
            var existingContent = exists ? MarkdownNormalizer.NormalizeToLf(await File.ReadAllTextAsync(fullPath, Encoding.UTF8, ct).ConfigureAwait(false)) : null;
            var existingHash = existingContent is not null ? MarkdownNormalizer.ComputeSha256Lf(existingContent) : null;

            if (assign.IsEnabled)
            {
                var proposed = MarkdownNormalizer.NormalizeToLf(rule.ContentMd);
                var proposedHash = MarkdownNormalizer.ComputeSha256Lf(proposed);
                var action = !exists
                    ? SyncFileAction.Add
                    : string.Equals(existingHash, proposedHash, StringComparison.OrdinalIgnoreCase)
                        ? SyncFileAction.Unchanged
                        : SyncFileAction.Modify;

                diffs.Add(new WorkspaceSyncFileDiff(relPath, action, existingContent, proposed, existingHash, proposedHash, "RULE"));
            }
            else if (exists)
            {
                diffs.Add(new WorkspaceSyncFileDiff(relPath, SyncFileAction.Delete, existingContent, null, existingHash, null, "RULE"));
            }
        }

        // 2. Skills (full package folders)
        foreach (var assign in skillAssignRes.Value!)
        {
            ct.ThrowIfCancellationRequested();
            if (!skillMap.TryGetValue(assign.SkillId, out var skill))
            {
                continue;
            }

            var filesRes = await _library.GetSkillFilesAsync(skill.Id, ct).ConfigureAwait(false);
            if (filesRes.IsFailure)
            {
                return Result<WorkspaceSyncDiffPreview, AppError>.Fail(filesRes.Error!);
            }

            var skillPrefix = ws.IsGlobal ? $"skills/{skill.Slug}" : $".agents/skills/{skill.Slug}";

            if (assign.IsEnabled)
            {
                foreach (var file in filesRes.Value!)
                {
                    var relPath = $"{skillPrefix}/{file.RelativePath.Replace('\\', '/').TrimStart('/')}";
                    if (!seenRelPaths.Add(relPath))
                    {
                        continue;
                    }

                    var pathCheck = _guard.ValidatePath(normalizedRoot, relPath);
                    if (pathCheck.IsFailure)
                    {
                        return Result<WorkspaceSyncDiffPreview, AppError>.Fail(pathCheck.Error!);
                    }

                    var fullPath = pathCheck.Value!;
                    var exists = File.Exists(fullPath);
                    var existingContent = exists ? MarkdownNormalizer.NormalizeToLf(await File.ReadAllTextAsync(fullPath, Encoding.UTF8, ct).ConfigureAwait(false)) : null;
                    var existingHash = existingContent is not null ? MarkdownNormalizer.ComputeSha256Lf(existingContent) : null;
                    var proposed = MarkdownNormalizer.NormalizeToLf(file.ContentText);
                    var proposedHash = MarkdownNormalizer.ComputeSha256Lf(proposed);

                    var action = !exists
                        ? SyncFileAction.Add
                        : string.Equals(existingHash, proposedHash, StringComparison.OrdinalIgnoreCase)
                            ? SyncFileAction.Unchanged
                            : SyncFileAction.Modify;

                    diffs.Add(new WorkspaceSyncFileDiff(relPath, action, existingContent, proposed, existingHash, proposedHash, "SKILL"));
                }
            }
            else
            {
                var skillDirCheck = _guard.ValidatePath(normalizedRoot, skillPrefix);
                if (skillDirCheck.IsSuccess && Directory.Exists(skillDirCheck.Value!))
                {
                    foreach (var existingFile in Directory.EnumerateFiles(skillDirCheck.Value!, "*", SearchOption.AllDirectories))
                    {
                        var relPath = Path.GetRelativePath(normalizedRoot, existingFile).Replace('\\', '/');
                        if (!seenRelPaths.Add(relPath))
                        {
                            continue;
                        }

                        var existingContent = await ReadTextIfValidAsync(existingFile, ct).ConfigureAwait(false);
                        var existingHash = existingContent is not null ? MarkdownNormalizer.ComputeSha256Lf(existingContent) : null;
                        diffs.Add(new WorkspaceSyncFileDiff(relPath, SyncFileAction.Delete, existingContent, null, existingHash, null, "SKILL"));
                    }
                }
            }
        }

        var ordered = diffs
            .OrderBy(d => d.Action == SyncFileAction.Unchanged ? 1 : 0)
            .ThenBy(d => d.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Result<WorkspaceSyncDiffPreview, AppError>.Ok(new WorkspaceSyncDiffPreview(
            ws.Id,
            ws.Name,
            normalizedRoot,
            ws.IsGlobal,
            ordered));
    }

    public async Task<Result<WorkspaceSyncSummary, AppError>> ApplySyncAsync(
        string workspaceId,
        bool removeDisabledManagedFiles = true,
        CancellationToken ct = default)
    {
        var previewRes = await PreviewSyncAsync(workspaceId, ct).ConfigureAwait(false);
        if (previewRes.IsFailure || previewRes.Value is null)
        {
            return Result<WorkspaceSyncSummary, AppError>.Fail(previewRes.Error!);
        }

        var preview = previewRes.Value;
        var correlationId = Guid.NewGuid().ToString("N");
        var priorBackups = new List<(string Path, byte[]? OriginalBytes)>();
        var changedPaths = new List<string>();
        int writtenCount = 0;
        int deletedCount = 0;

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
                        var parent = Path.GetDirectoryName(path);
                        if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
                        File.WriteAllBytes(path, origBytes);
                    }
                }
                catch
                {
                    // Best-effort rollback
                }
            }
        }

        try
        {
            Directory.CreateDirectory(preview.TargetRootPath);

            foreach (var diff in preview.Files)
            {
                ct.ThrowIfCancellationRequested();
                if (diff.Action == SyncFileAction.Unchanged)
                {
                    continue;
                }

                var pathCheck = _guard.ValidatePath(preview.TargetRootPath, diff.RelativePath);
                if (pathCheck.IsFailure)
                {
                    RollbackBatch();
                    return Result<WorkspaceSyncSummary, AppError>.Fail(pathCheck.Error!);
                }

                var targetPath = pathCheck.Value!;

                if (diff.Action == SyncFileAction.Delete)
                {
                    if (!removeDisabledManagedFiles || !File.Exists(targetPath))
                    {
                        continue;
                    }

                    var originalBytes = await File.ReadAllBytesAsync(targetPath, ct).ConfigureAwait(false);
                    File.Delete(targetPath);
                    priorBackups.Add((targetPath, originalBytes));
                    changedPaths.Add(diff.RelativePath);
                    deletedCount++;
                    TryCleanEmptyParentDir(Path.GetDirectoryName(targetPath), preview.TargetRootPath);
                    continue;
                }

                var parentDir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrWhiteSpace(parentDir))
                {
                    Directory.CreateDirectory(parentDir);
                }

                byte[]? prevBytes = File.Exists(targetPath)
                    ? await File.ReadAllBytesAsync(targetPath, ct).ConfigureAwait(false)
                    : null;

                var tmpPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
                try
                {
                    await File.WriteAllTextAsync(
                        tmpPath,
                        MarkdownNormalizer.NormalizeToLf(diff.ProposedContent ?? string.Empty),
                        new UTF8Encoding(false),
                        ct).ConfigureAwait(false);
                    File.Move(tmpPath, targetPath, overwrite: true);
                    priorBackups.Add((targetPath, prevBytes));
                    changedPaths.Add(diff.RelativePath);
                    writtenCount++;
                }
                catch
                {
                    TryDeleteQuietly(tmpPath);
                    throw;
                }
            }

            var now = DateTimeOffset.UtcNow.ToString("O");
            await _library.MarkWorkspaceSyncedAsync(workspaceId, now, ct).ConfigureAwait(false);

            var auditEntry = new AuditLogEntry(
                correlationId,
                "WORKSPACE_SYNC_APPLIED",
                "WORKSPACE",
                workspaceId,
                JsonSerializer.Serialize(new { root = preview.TargetRootPath, writtenCount, deletedCount, files = changedPaths }),
                now);
            await _auditRepo.AppendAuditLogAsync(auditEntry, ct).ConfigureAwait(false);

            return Result<WorkspaceSyncSummary, AppError>.Ok(new WorkspaceSyncSummary(
                workspaceId,
                preview.TargetRootPath,
                writtenCount,
                deletedCount,
                changedPaths));
        }
        catch (OperationCanceledException)
        {
            RollbackBatch();
            return Result<WorkspaceSyncSummary, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled, correlationId));
        }
        catch (IOException ex)
        {
            RollbackBatch();
            return Result<WorkspaceSyncSummary, AppError>.Fail(
                AppError.Create(ErrorCodes.IoFileLocked, correlationId, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<SkillItem, AppError>> ImportSkillFolderAsync(
        string folderPath,
        string scope,
        CancellationToken ct = default)
    {
        var dirCheck = _guard.ValidatePath(folderPath, folderPath);
        if (dirCheck.IsFailure)
        {
            return Result<SkillItem, AppError>.Fail(dirCheck.Error!);
        }

        if (!Directory.Exists(dirCheck.Value!))
        {
            return Result<SkillItem, AppError>.Fail(
                AppError.Create(ErrorCodes.IoPathDenied, technicalDetail: "Skill directory does not exist."));
        }

        var pkg = await ScanSingleSkillDirectoryAsync(dirCheck.Value!, ct).ConfigureAwait(false);
        if (pkg is null)
        {
            return Result<SkillItem, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationRequiredField, technicalDetail: "Selected folder does not contain a SKILL.md file."));
        }

        var now = DateTimeOffset.UtcNow.ToString("O");
        var existingRes = await _library.GetSkillBySlugAsync(pkg.Slug, ct).ConfigureAwait(false);
        var existing = existingRes.IsSuccess ? existingRes.Value : null;

        var skill = new SkillItem(
            Id: existing?.Id ?? $"skl_{Guid.NewGuid():N}",
            Slug: pkg.Slug,
            Name: pkg.Name,
            Description: pkg.Description,
            Scope: scope,
            Tags: existing?.Tags ?? Array.Empty<string>(),
            Version: existing?.Version ?? 1,
            CreatedAt: existing?.CreatedAt ?? now,
            UpdatedAt: now);

        var saveRes = await _library.UpsertSkillAsync(skill, ct).ConfigureAwait(false);
        if (saveRes.IsFailure || saveRes.Value is null)
        {
            return Result<SkillItem, AppError>.Fail(saveRes.Error!);
        }

        foreach (var (relPath, content) in pkg.Files)
        {
            var fRes = await _library.UpsertSkillFileAsync(
                new SkillFileItem(string.Empty, saveRes.Value.Id, relPath, content, MarkdownNormalizer.ComputeSha256Lf(content), now),
                ct).ConfigureAwait(false);
            if (fRes.IsFailure)
            {
                return Result<SkillItem, AppError>.Fail(fRes.Error!);
            }
        }

        return Result<SkillItem, AppError>.Ok(saveRes.Value);
    }

    public async Task<Result<int, AppError>> ExportSkillFolderAsync(
        string skillId,
        string destinationParentFolder,
        CancellationToken ct = default)
    {
        var skillRes = await _library.GetSkillByIdAsync(skillId, ct).ConfigureAwait(false);
        if (skillRes.IsFailure || skillRes.Value is null)
        {
            return Result<int, AppError>.Fail(skillRes.Error ?? AppError.Create(ErrorCodes.ValidationFailed));
        }

        var filesRes = await _library.GetSkillFilesAsync(skillId, ct).ConfigureAwait(false);
        if (filesRes.IsFailure || filesRes.Value is null)
        {
            return Result<int, AppError>.Fail(filesRes.Error!);
        }

        var rootCheck = _guard.ValidatePath(destinationParentFolder, destinationParentFolder);
        if (rootCheck.IsFailure)
        {
            return Result<int, AppError>.Fail(rootCheck.Error!);
        }

        var skillRootCheck = _guard.ValidatePath(rootCheck.Value!, skillRes.Value.Slug);
        if (skillRootCheck.IsFailure)
        {
            return Result<int, AppError>.Fail(skillRootCheck.Error!);
        }

        var count = 0;
        foreach (var file in filesRes.Value)
        {
            ct.ThrowIfCancellationRequested();
            var targetCheck = _guard.ValidatePath(skillRootCheck.Value!, file.RelativePath);
            if (targetCheck.IsFailure)
            {
                return Result<int, AppError>.Fail(targetCheck.Error!);
            }

            var parent = Path.GetDirectoryName(targetCheck.Value!);
            if (!string.IsNullOrWhiteSpace(parent))
            {
                Directory.CreateDirectory(parent);
            }

            await File.WriteAllTextAsync(
                targetCheck.Value!,
                MarkdownNormalizer.NormalizeToLf(file.ContentText),
                new UTF8Encoding(false),
                ct).ConfigureAwait(false);
            count++;
        }

        return Result<int, AppError>.Ok(count);
    }

    private async Task<ScannedSkillPackage?> ScanSingleSkillDirectoryAsync(string skillDir, CancellationToken ct)
    {
        var skillMdPath = Path.Combine(skillDir, "SKILL.md");
        if (!File.Exists(skillMdPath))
        {
            return null;
        }

        var skillMdText = await ReadTextIfValidAsync(skillMdPath, ct).ConfigureAwait(false);
        if (skillMdText is null)
        {
            return null;
        }

        var fm = SkillFrontmatterParser.Parse(skillMdText);
        var folderSlug = PromptVariableParser.Slugify(Path.GetFileName(skillDir), "skill");
        var name = !string.IsNullOrWhiteSpace(fm.Name) ? fm.Name! : folderSlug;
        var description = fm.Description ?? string.Empty;

        var files = new List<(string RelativePath, string ContentText)>();
        foreach (var filePath in Directory.EnumerateFiles(skillDir, "*", SearchOption.AllDirectories)
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var check = _guard.ValidatePath(skillDir, filePath);
            if (check.IsFailure)
            {
                continue;
            }

            var ext = Path.GetExtension(filePath);
            var fileName = Path.GetFileName(filePath);
            if (!AllowedTextExtensions.Contains(ext) && !fileName.Equals("SKILL.md", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var content = await ReadTextIfValidAsync(check.Value!, ct).ConfigureAwait(false);
            if (content is null)
            {
                continue;
            }

            var rel = Path.GetRelativePath(skillDir, check.Value!).Replace('\\', '/');
            files.Add((rel, MarkdownNormalizer.NormalizeToLf(content)));
        }

        return new ScannedSkillPackage(folderSlug, name, description, files);
    }

    private static string GetRuleRelativePath(AgentRuleItem rule, bool isGlobal)
    {
        if (rule.RuleKind.Equals(AgentRuleKinds.AgentsMd, StringComparison.OrdinalIgnoreCase))
        {
            return "AGENTS.md";
        }

        var fileName = Path.GetFileName(rule.FileName);
        return isGlobal ? $"rules/{fileName}" : $".agents/rules/{fileName}";
    }

    private static async Task<string?> ReadTextIfValidAsync(string fullPath, CancellationToken ct)
    {
        var info = new FileInfo(fullPath);
        if (!info.Exists || info.Length > MaxTextFileBytes)
        {
            return null;
        }

        return await File.ReadAllTextAsync(fullPath, Encoding.UTF8, ct).ConfigureAwait(false);
    }

    private static string? ExtractMarkdownHeading(string markdown)
    {
        foreach (var rawLine in MarkdownNormalizer.NormalizeToLf(markdown).Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                return line[2..].Trim();
            }
        }

        return null;
    }

    private static void TryCleanEmptyParentDir(string? dirPath, string stopRoot)
    {
        try
        {
            var fullStop = Path.GetFullPath(stopRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var current = dirPath;
            while (!string.IsNullOrWhiteSpace(current))
            {
                var fullCurrent = Path.GetFullPath(current).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (fullCurrent.Equals(fullStop, StringComparison.OrdinalIgnoreCase) ||
                    !fullCurrent.StartsWith(fullStop, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                if (Directory.Exists(fullCurrent) && !Directory.EnumerateFileSystemEntries(fullCurrent).Any())
                {
                    Directory.Delete(fullCurrent);
                    current = Path.GetDirectoryName(fullCurrent);
                }
                else
                {
                    break;
                }
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    private static void TryDeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Ignore
        }
    }
}
