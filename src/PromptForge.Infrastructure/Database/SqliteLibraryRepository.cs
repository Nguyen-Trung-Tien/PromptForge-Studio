using System.Text.Json;
using Microsoft.Data.Sqlite;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Domain.Text;

namespace PromptForge.Infrastructure.Database;

public sealed class SqliteLibraryRepository : ILibraryRepository
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ISqliteWriteQueue _writeQueue;

    public SqliteLibraryRepository(
        ISqliteConnectionFactory connectionFactory,
        ISqliteWriteQueue writeQueue)
    {
        _connectionFactory = connectionFactory;
        _writeQueue = writeQueue;
    }

    // -------------------------------------------------------------------------
    // Prompts
    // -------------------------------------------------------------------------

    public async Task<Result<IReadOnlyList<PromptItem>, AppError>> SearchPromptsAsync(
        string? query = null,
        string? category = null,
        bool favoritesOnly = false,
        string? projectType = null,
        bool sharedOnly = false,
        CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();

            var ftsQuery = FtsQuerySanitizer.Sanitize(query);
            var hasFts = !string.IsNullOrWhiteSpace(ftsQuery);

            var where = new List<string>();
            if (hasFts)
            {
                where.Add("prompts_fts MATCH @fts");
                cmd.Parameters.AddWithValue("@fts", ftsQuery!);
            }

            if (!string.IsNullOrWhiteSpace(category) && !category.Equals("ALL", StringComparison.OrdinalIgnoreCase))
            {
                where.Add("p.category = @cat");
                cmd.Parameters.AddWithValue("@cat", category.Trim());
            }

            if (favoritesOnly)
            {
                where.Add("p.is_favorite = 1");
            }

            if (!string.IsNullOrWhiteSpace(projectType) && !projectType.Equals("ALL", StringComparison.OrdinalIgnoreCase))
            {
                where.Add("p.project_type = @ptype");
                cmd.Parameters.AddWithValue("@ptype", PromptProjectTypes.Normalize(projectType));
            }

            if (sharedOnly)
            {
                where.Add("p.is_shared = 1");
            }

            var join = hasFts ? "INNER JOIN prompts_fts ON prompts_fts.prompt_id = p.id" : string.Empty;
            var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : string.Empty;
            var orderSql = hasFts ? "ORDER BY bm25(prompts_fts), p.updated_at DESC" : "ORDER BY p.is_favorite DESC, p.updated_at DESC";

            cmd.CommandText = $"""
                SELECT p.id, p.slug, p.title, p.category, p.tags_json, p.description,
                       p.content_md, p.is_favorite, p.version, p.created_at, p.updated_at,
                       p.project_type, p.is_shared
                FROM prompts p
                {join}
                {whereSql}
                {orderSql};
                """;

            var list = new List<PromptItem>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(ReadPrompt(reader));
            }

            return Result<IReadOnlyList<PromptItem>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<PromptItem>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<PromptItem>, AppError>.Fail(
                AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<PromptItem?, AppError>> GetPromptByIdAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, slug, title, category, tags_json, description,
                       content_md, is_favorite, version, created_at, updated_at,
                       project_type, is_shared
                FROM prompts WHERE id = @id LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("@id", id);

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return Result<PromptItem?, AppError>.Ok(null);
            }

            return Result<PromptItem?, AppError>.Ok(ReadPrompt(reader));
        }
        catch (OperationCanceledException)
        {
            return Result<PromptItem?, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<PromptItem?, AppError>.Fail(
                AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public Task<Result<PromptItem, AppError>> UpsertPromptAsync(
        PromptItem prompt,
        string? changeNote = null,
        CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                var now = DateTimeOffset.UtcNow.ToString("O");
                var normalizedContent = MarkdownNormalizer.NormalizeToLf(prompt.ContentMd);
                var tagsJson = JsonSerializer.Serialize(prompt.Tags ?? Array.Empty<string>());

                await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
                try
                {
                    int nextVersion = 1;
                    string createdAt = string.IsNullOrWhiteSpace(prompt.CreatedAt) ? now : prompt.CreatedAt;

                    await using (var checkCmd = conn.CreateCommand())
                    {
                        checkCmd.Transaction = tx;
                        checkCmd.CommandText = "SELECT version, created_at FROM prompts WHERE id = @id LIMIT 1;";
                        checkCmd.Parameters.AddWithValue("@id", prompt.Id);
                        await using var r = await checkCmd.ExecuteReaderAsync(token).ConfigureAwait(false);
                        if (await r.ReadAsync(token).ConfigureAwait(false))
                        {
                            nextVersion = r.GetInt32(0) + 1;
                            createdAt = r.GetString(1);
                        }
                    }

                    var slug = string.IsNullOrWhiteSpace(prompt.Slug)
                        ? PromptVariableParser.Slugify(prompt.Title, "prompt")
                        : prompt.Slug.Trim();

                    // Ensure slug uniqueness when another prompt uses the same slug
                    slug = await EnsureUniqueSlugAsync(conn, tx, "prompts", slug, prompt.Id, token).ConfigureAwait(false);

                    var projectType = PromptProjectTypes.Normalize(prompt.ProjectType);

                    await using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = """
                            INSERT INTO prompts (
                                id, slug, title, category, tags_json, description,
                                content_md, is_favorite, version, created_at, updated_at,
                                project_type, is_shared
                            )
                            VALUES (
                                @id, @slug, @title, @category, @tags_json, @description,
                                @content_md, @is_favorite, @version, @created_at, @updated_at,
                                @project_type, @is_shared
                            )
                            ON CONFLICT(id) DO UPDATE SET
                                slug = excluded.slug,
                                title = excluded.title,
                                category = excluded.category,
                                tags_json = excluded.tags_json,
                                description = excluded.description,
                                content_md = excluded.content_md,
                                is_favorite = excluded.is_favorite,
                                version = excluded.version,
                                updated_at = excluded.updated_at,
                                project_type = excluded.project_type,
                                is_shared = excluded.is_shared;
                            """;
                        cmd.Parameters.AddWithValue("@id", prompt.Id);
                        cmd.Parameters.AddWithValue("@slug", slug);
                        cmd.Parameters.AddWithValue("@title", prompt.Title.Trim());
                        cmd.Parameters.AddWithValue("@category", string.IsNullOrWhiteSpace(prompt.Category) ? "General" : prompt.Category.Trim());
                        cmd.Parameters.AddWithValue("@tags_json", tagsJson);
                        cmd.Parameters.AddWithValue("@description", prompt.Description ?? string.Empty);
                        cmd.Parameters.AddWithValue("@content_md", normalizedContent);
                        cmd.Parameters.AddWithValue("@is_favorite", prompt.IsFavorite ? 1 : 0);
                        cmd.Parameters.AddWithValue("@version", nextVersion);
                        cmd.Parameters.AddWithValue("@created_at", createdAt);
                        cmd.Parameters.AddWithValue("@updated_at", now);
                        cmd.Parameters.AddWithValue("@project_type", projectType);
                        cmd.Parameters.AddWithValue("@is_shared", prompt.IsShared ? 1 : 0);
                        await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }

                    // Record version snapshot
                    await using (var verCmd = conn.CreateCommand())
                    {
                        verCmd.Transaction = tx;
                        verCmd.CommandText = """
                            INSERT INTO prompt_versions (id, prompt_id, version, title, content_md, change_note, created_at)
                            VALUES (@id, @prompt_id, @version, @title, @content_md, @change_note, @created_at);
                            """;
                        verCmd.Parameters.AddWithValue("@id", $"pver_{Guid.NewGuid():N}");
                        verCmd.Parameters.AddWithValue("@prompt_id", prompt.Id);
                        verCmd.Parameters.AddWithValue("@version", nextVersion);
                        verCmd.Parameters.AddWithValue("@title", prompt.Title.Trim());
                        verCmd.Parameters.AddWithValue("@content_md", normalizedContent);
                        verCmd.Parameters.AddWithValue("@change_note", (object?)changeNote ?? DBNull.Value);
                        verCmd.Parameters.AddWithValue("@created_at", now);
                        await verCmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }

                    await tx.CommitAsync(token).ConfigureAwait(false);

                    return prompt with
                    {
                        Slug = slug,
                        Title = prompt.Title.Trim(),
                        Category = string.IsNullOrWhiteSpace(prompt.Category) ? "General" : prompt.Category.Trim(),
                        ContentMd = normalizedContent,
                        Version = nextVersion,
                        CreatedAt = createdAt,
                        UpdatedAt = now,
                        ProjectType = projectType
                    };
                }
                catch
                {
                    await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    throw;
                }
            },
            ct);
    }

    public Task<Result<bool, AppError>> DeletePromptAsync(string id, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM prompts WHERE id = @id;";
                cmd.Parameters.AddWithValue("@id", id);
                var rows = await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return rows > 0;
            },
            ct);
    }

    public async Task<Result<IReadOnlyList<PromptVersionRecord>, AppError>> GetPromptVersionsAsync(
        string promptId,
        CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, prompt_id, version, title, content_md, change_note, created_at
                FROM prompt_versions
                WHERE prompt_id = @pid
                ORDER BY version DESC;
                """;
            cmd.Parameters.AddWithValue("@pid", promptId);

            var list = new List<PromptVersionRecord>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new PromptVersionRecord(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetInt32(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5),
                    reader.GetString(6)));
            }

            return Result<IReadOnlyList<PromptVersionRecord>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<PromptVersionRecord>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<PromptVersionRecord>, AppError>.Fail(
                AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<PromptItem, AppError>> RestorePromptVersionAsync(
        string promptId,
        string versionId,
        CancellationToken ct = default)
    {
        var promptRes = await GetPromptByIdAsync(promptId, ct).ConfigureAwait(false);
        if (promptRes.IsFailure || promptRes.Value is null)
        {
            return Result<PromptItem, AppError>.Fail(promptRes.Error ?? AppError.Create(ErrorCodes.ValidationFailed));
        }

        var versionsRes = await GetPromptVersionsAsync(promptId, ct).ConfigureAwait(false);
        if (versionsRes.IsFailure || versionsRes.Value is null)
        {
            return Result<PromptItem, AppError>.Fail(versionsRes.Error ?? AppError.Create(ErrorCodes.ValidationFailed));
        }

        var target = versionsRes.Value.FirstOrDefault(v => v.Id == versionId);
        if (target is null)
        {
            return Result<PromptItem, AppError>.Fail(AppError.Create(ErrorCodes.ValidationFailed, technicalDetail: "Version not found."));
        }

        var restored = promptRes.Value with
        {
            Title = target.Title,
            ContentMd = target.ContentMd
        };

        return await UpsertPromptAsync(restored, $"Restored from v{target.Version}", ct).ConfigureAwait(false);
    }

    // -------------------------------------------------------------------------
    // Skills & Skill Files
    // -------------------------------------------------------------------------

    public async Task<Result<IReadOnlyList<SkillItem>, AppError>> SearchSkillsAsync(
        string? query = null,
        string? scope = null,
        CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();

            var ftsQuery = FtsQuerySanitizer.Sanitize(query);
            var hasFts = !string.IsNullOrWhiteSpace(ftsQuery);
            var where = new List<string>();

            if (hasFts)
            {
                where.Add("skills_fts MATCH @fts");
                cmd.Parameters.AddWithValue("@fts", ftsQuery!);
            }

            if (!string.IsNullOrWhiteSpace(scope) && !scope.Equals("ALL", StringComparison.OrdinalIgnoreCase))
            {
                where.Add("s.scope = @scope");
                cmd.Parameters.AddWithValue("@scope", scope.Trim().ToUpperInvariant());
            }

            var join = hasFts ? "INNER JOIN skills_fts ON skills_fts.skill_id = s.id" : string.Empty;
            var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : string.Empty;
            var orderSql = hasFts ? "ORDER BY bm25(skills_fts), s.updated_at DESC" : "ORDER BY s.name ASC";

            cmd.CommandText = $"""
                SELECT s.id, s.slug, s.name, s.description, s.scope, s.tags_json, s.version, s.created_at, s.updated_at
                FROM skills s
                {join}
                {whereSql}
                {orderSql};
                """;

            var list = new List<SkillItem>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(ReadSkill(reader));
            }

            return Result<IReadOnlyList<SkillItem>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<SkillItem>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<SkillItem>, AppError>.Fail(
                AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<SkillItem?, AppError>> GetSkillByIdAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, slug, name, description, scope, tags_json, version, created_at, updated_at
                FROM skills WHERE id = @id LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("@id", id);

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            return Result<SkillItem?, AppError>.Ok(await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadSkill(reader) : null);
        }
        catch (OperationCanceledException)
        {
            return Result<SkillItem?, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<SkillItem?, AppError>.Fail(AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<SkillItem?, AppError>> GetSkillBySlugAsync(string slug, CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, slug, name, description, scope, tags_json, version, created_at, updated_at
                FROM skills WHERE slug = @slug LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("@slug", slug.Trim());

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            return Result<SkillItem?, AppError>.Ok(await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadSkill(reader) : null);
        }
        catch (OperationCanceledException)
        {
            return Result<SkillItem?, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<SkillItem?, AppError>.Fail(AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public Task<Result<SkillItem, AppError>> UpsertSkillAsync(SkillItem skill, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                var now = DateTimeOffset.UtcNow.ToString("O");
                var tagsJson = JsonSerializer.Serialize(skill.Tags ?? Array.Empty<string>());
                var scope = skill.Scope.Equals(AssetScopes.Global, StringComparison.OrdinalIgnoreCase)
                    ? AssetScopes.Global
                    : AssetScopes.Project;

                await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
                try
                {
                    int nextVersion = 1;
                    string createdAt = string.IsNullOrWhiteSpace(skill.CreatedAt) ? now : skill.CreatedAt;

                    await using (var checkCmd = conn.CreateCommand())
                    {
                        checkCmd.Transaction = tx;
                        checkCmd.CommandText = "SELECT version, created_at FROM skills WHERE id = @id LIMIT 1;";
                        checkCmd.Parameters.AddWithValue("@id", skill.Id);
                        await using var r = await checkCmd.ExecuteReaderAsync(token).ConfigureAwait(false);
                        if (await r.ReadAsync(token).ConfigureAwait(false))
                        {
                            nextVersion = r.GetInt32(0) + 1;
                            createdAt = r.GetString(1);
                        }
                    }

                    var slug = string.IsNullOrWhiteSpace(skill.Slug)
                        ? PromptVariableParser.Slugify(skill.Name, "skill")
                        : PromptVariableParser.Slugify(skill.Slug, "skill");
                    slug = await EnsureUniqueSlugAsync(conn, tx, "skills", slug, skill.Id, token).ConfigureAwait(false);

                    await using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = """
                            INSERT INTO skills (id, slug, name, description, scope, tags_json, version, created_at, updated_at)
                            VALUES (@id, @slug, @name, @description, @scope, @tags_json, @version, @created_at, @updated_at)
                            ON CONFLICT(id) DO UPDATE SET
                                slug = excluded.slug,
                                name = excluded.name,
                                description = excluded.description,
                                scope = excluded.scope,
                                tags_json = excluded.tags_json,
                                version = excluded.version,
                                updated_at = excluded.updated_at;
                            """;
                        cmd.Parameters.AddWithValue("@id", skill.Id);
                        cmd.Parameters.AddWithValue("@slug", slug);
                        cmd.Parameters.AddWithValue("@name", skill.Name.Trim());
                        cmd.Parameters.AddWithValue("@description", skill.Description ?? string.Empty);
                        cmd.Parameters.AddWithValue("@scope", scope);
                        cmd.Parameters.AddWithValue("@tags_json", tagsJson);
                        cmd.Parameters.AddWithValue("@version", nextVersion);
                        cmd.Parameters.AddWithValue("@created_at", createdAt);
                        cmd.Parameters.AddWithValue("@updated_at", now);
                        await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }

                    await tx.CommitAsync(token).ConfigureAwait(false);

                    return skill with
                    {
                        Slug = slug,
                        Name = skill.Name.Trim(),
                        Scope = scope,
                        Version = nextVersion,
                        CreatedAt = createdAt,
                        UpdatedAt = now
                    };
                }
                catch
                {
                    await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    throw;
                }
            },
            ct);
    }

    public Task<Result<bool, AppError>> DeleteSkillAsync(string id, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM skills WHERE id = @id;";
                cmd.Parameters.AddWithValue("@id", id);
                return await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false) > 0;
            },
            ct);
    }

    public async Task<Result<IReadOnlyList<SkillFileItem>, AppError>> GetSkillFilesAsync(
        string skillId,
        CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, skill_id, relative_path, content_text, content_hash, updated_at
                FROM skill_files
                WHERE skill_id = @sid
                ORDER BY CASE WHEN UPPER(relative_path) = 'SKILL.MD' THEN 0 ELSE 1 END, relative_path ASC;
                """;
            cmd.Parameters.AddWithValue("@sid", skillId);

            var list = new List<SkillFileItem>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new SkillFileItem(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5)));
            }

            return Result<IReadOnlyList<SkillFileItem>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<SkillFileItem>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<SkillFileItem>, AppError>.Fail(AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public Task<Result<SkillFileItem, AppError>> UpsertSkillFileAsync(SkillFileItem file, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                var now = DateTimeOffset.UtcNow.ToString("O");
                var relPath = NormalizeRelativePath(file.RelativePath);
                var normalizedText = MarkdownNormalizer.NormalizeToLf(file.ContentText);
                var hash = MarkdownNormalizer.ComputeSha256Lf(normalizedText);

                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO skill_files (id, skill_id, relative_path, content_text, content_hash, updated_at)
                    VALUES (@id, @skill_id, @relative_path, @content_text, @content_hash, @updated_at)
                    ON CONFLICT(skill_id, relative_path) DO UPDATE SET
                        content_text = excluded.content_text,
                        content_hash = excluded.content_hash,
                        updated_at = excluded.updated_at;
                    """;
                cmd.Parameters.AddWithValue("@id", string.IsNullOrWhiteSpace(file.Id) ? $"skf_{Guid.NewGuid():N}" : file.Id);
                cmd.Parameters.AddWithValue("@skill_id", file.SkillId);
                cmd.Parameters.AddWithValue("@relative_path", relPath);
                cmd.Parameters.AddWithValue("@content_text", normalizedText);
                cmd.Parameters.AddWithValue("@content_hash", hash);
                cmd.Parameters.AddWithValue("@updated_at", now);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);

                return file with
                {
                    RelativePath = relPath,
                    ContentText = normalizedText,
                    ContentHash = hash,
                    UpdatedAt = now
                };
            },
            ct);
    }

    public Task<Result<bool, AppError>> DeleteSkillFileAsync(
        string skillId,
        string relativePath,
        CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                var relPath = NormalizeRelativePath(relativePath);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM skill_files WHERE skill_id = @sid AND relative_path = @path;";
                cmd.Parameters.AddWithValue("@sid", skillId);
                cmd.Parameters.AddWithValue("@path", relPath);
                return await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false) > 0;
            },
            ct);
    }

    // -------------------------------------------------------------------------
    // Agent Rules
    // -------------------------------------------------------------------------

    public async Task<Result<IReadOnlyList<AgentRuleItem>, AppError>> SearchRulesAsync(
        string? query = null,
        string? ruleKind = null,
        string? scope = null,
        CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();

            var ftsQuery = FtsQuerySanitizer.Sanitize(query);
            var hasFts = !string.IsNullOrWhiteSpace(ftsQuery);
            var where = new List<string>();

            if (hasFts)
            {
                where.Add("agent_rules_fts MATCH @fts");
                cmd.Parameters.AddWithValue("@fts", ftsQuery!);
            }

            if (!string.IsNullOrWhiteSpace(ruleKind) && !ruleKind.Equals("ALL", StringComparison.OrdinalIgnoreCase))
            {
                where.Add("r.rule_kind = @kind");
                cmd.Parameters.AddWithValue("@kind", ruleKind.Trim().ToUpperInvariant());
            }

            if (!string.IsNullOrWhiteSpace(scope) && !scope.Equals("ALL", StringComparison.OrdinalIgnoreCase))
            {
                where.Add("r.scope = @scope");
                cmd.Parameters.AddWithValue("@scope", scope.Trim().ToUpperInvariant());
            }

            var join = hasFts ? "INNER JOIN agent_rules_fts ON agent_rules_fts.rule_id = r.id" : string.Empty;
            var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : string.Empty;
            var orderSql = hasFts ? "ORDER BY bm25(agent_rules_fts), r.priority ASC" : "ORDER BY r.priority ASC, r.file_name ASC";

            cmd.CommandText = $"""
                SELECT r.id, r.slug, r.file_name, r.title, r.description, r.rule_kind,
                       r.scope, r.priority, r.content_md, r.content_hash, r.version, r.created_at, r.updated_at
                FROM agent_rules r
                {join}
                {whereSql}
                {orderSql};
                """;

            var list = new List<AgentRuleItem>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(ReadRule(reader));
            }

            return Result<IReadOnlyList<AgentRuleItem>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<AgentRuleItem>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<AgentRuleItem>, AppError>.Fail(AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<AgentRuleItem?, AppError>> GetRuleByIdAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, slug, file_name, title, description, rule_kind,
                       scope, priority, content_md, content_hash, version, created_at, updated_at
                FROM agent_rules WHERE id = @id LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("@id", id);

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            return Result<AgentRuleItem?, AppError>.Ok(await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadRule(reader) : null);
        }
        catch (OperationCanceledException)
        {
            return Result<AgentRuleItem?, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<AgentRuleItem?, AppError>.Fail(AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<AgentRuleItem?, AppError>> GetRuleBySlugAsync(string slug, CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, slug, file_name, title, description, rule_kind,
                       scope, priority, content_md, content_hash, version, created_at, updated_at
                FROM agent_rules WHERE slug = @slug LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("@slug", slug.Trim());

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            return Result<AgentRuleItem?, AppError>.Ok(await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadRule(reader) : null);
        }
        catch (OperationCanceledException)
        {
            return Result<AgentRuleItem?, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<AgentRuleItem?, AppError>.Fail(AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public Task<Result<AgentRuleItem, AppError>> UpsertRuleAsync(AgentRuleItem rule, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                var now = DateTimeOffset.UtcNow.ToString("O");
                var normalizedContent = MarkdownNormalizer.NormalizeToLf(rule.ContentMd);
                var hash = MarkdownNormalizer.ComputeSha256Lf(normalizedContent);
                var kind = rule.RuleKind.Equals(AgentRuleKinds.AgentsMd, StringComparison.OrdinalIgnoreCase)
                    ? AgentRuleKinds.AgentsMd
                    : AgentRuleKinds.RuleFile;
                var scope = rule.Scope.Equals(AssetScopes.Global, StringComparison.OrdinalIgnoreCase)
                    ? AssetScopes.Global
                    : AssetScopes.Project;

                var fileName = kind == AgentRuleKinds.AgentsMd
                    ? "AGENTS.md"
                    : SanitizeRuleFileName(rule.FileName, rule.Title);

                await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
                try
                {
                    int nextVersion = 1;
                    string createdAt = string.IsNullOrWhiteSpace(rule.CreatedAt) ? now : rule.CreatedAt;

                    await using (var checkCmd = conn.CreateCommand())
                    {
                        checkCmd.Transaction = tx;
                        checkCmd.CommandText = "SELECT version, created_at FROM agent_rules WHERE id = @id LIMIT 1;";
                        checkCmd.Parameters.AddWithValue("@id", rule.Id);
                        await using var r = await checkCmd.ExecuteReaderAsync(token).ConfigureAwait(false);
                        if (await r.ReadAsync(token).ConfigureAwait(false))
                        {
                            nextVersion = r.GetInt32(0) + 1;
                            createdAt = r.GetString(1);
                        }
                    }

                    var slug = string.IsNullOrWhiteSpace(rule.Slug)
                        ? PromptVariableParser.Slugify(Path.GetFileNameWithoutExtension(fileName), "rule")
                        : PromptVariableParser.Slugify(rule.Slug, "rule");
                    slug = await EnsureUniqueSlugAsync(conn, tx, "agent_rules", slug, rule.Id, token).ConfigureAwait(false);

                    await using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = """
                            INSERT INTO agent_rules (
                                id, slug, file_name, title, description, rule_kind,
                                scope, priority, content_md, content_hash, version, created_at, updated_at
                            )
                            VALUES (
                                @id, @slug, @file_name, @title, @description, @rule_kind,
                                @scope, @priority, @content_md, @content_hash, @version, @created_at, @updated_at
                            )
                            ON CONFLICT(id) DO UPDATE SET
                                slug = excluded.slug,
                                file_name = excluded.file_name,
                                title = excluded.title,
                                description = excluded.description,
                                rule_kind = excluded.rule_kind,
                                scope = excluded.scope,
                                priority = excluded.priority,
                                content_md = excluded.content_md,
                                content_hash = excluded.content_hash,
                                version = excluded.version,
                                updated_at = excluded.updated_at;
                            """;
                        cmd.Parameters.AddWithValue("@id", rule.Id);
                        cmd.Parameters.AddWithValue("@slug", slug);
                        cmd.Parameters.AddWithValue("@file_name", fileName);
                        cmd.Parameters.AddWithValue("@title", rule.Title.Trim());
                        cmd.Parameters.AddWithValue("@description", rule.Description ?? string.Empty);
                        cmd.Parameters.AddWithValue("@rule_kind", kind);
                        cmd.Parameters.AddWithValue("@scope", scope);
                        cmd.Parameters.AddWithValue("@priority", rule.Priority);
                        cmd.Parameters.AddWithValue("@content_md", normalizedContent);
                        cmd.Parameters.AddWithValue("@content_hash", hash);
                        cmd.Parameters.AddWithValue("@version", nextVersion);
                        cmd.Parameters.AddWithValue("@created_at", createdAt);
                        cmd.Parameters.AddWithValue("@updated_at", now);
                        await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }

                    await tx.CommitAsync(token).ConfigureAwait(false);

                    return rule with
                    {
                        Slug = slug,
                        FileName = fileName,
                        Title = rule.Title.Trim(),
                        RuleKind = kind,
                        Scope = scope,
                        ContentMd = normalizedContent,
                        ContentHash = hash,
                        Version = nextVersion,
                        CreatedAt = createdAt,
                        UpdatedAt = now
                    };
                }
                catch
                {
                    await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    throw;
                }
            },
            ct);
    }

    public Task<Result<bool, AppError>> DeleteRuleAsync(string id, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM agent_rules WHERE id = @id;";
                cmd.Parameters.AddWithValue("@id", id);
                return await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false) > 0;
            },
            ct);
    }

    // -------------------------------------------------------------------------
    // Workspaces & Assignments
    // -------------------------------------------------------------------------

    public async Task<Result<IReadOnlyList<WorkspaceItem>, AppError>> GetWorkspacesAsync(CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, name, root_path, is_global, last_synced_at, created_at, updated_at
                FROM workspaces
                ORDER BY is_global DESC, name ASC;
                """;

            var list = new List<WorkspaceItem>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(ReadWorkspace(reader));
            }

            return Result<IReadOnlyList<WorkspaceItem>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<WorkspaceItem>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<WorkspaceItem>, AppError>.Fail(AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<WorkspaceItem?, AppError>> GetWorkspaceByIdAsync(string id, CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, name, root_path, is_global, last_synced_at, created_at, updated_at
                FROM workspaces WHERE id = @id LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("@id", id);

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            return Result<WorkspaceItem?, AppError>.Ok(await reader.ReadAsync(ct).ConfigureAwait(false) ? ReadWorkspace(reader) : null);
        }
        catch (OperationCanceledException)
        {
            return Result<WorkspaceItem?, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<WorkspaceItem?, AppError>.Fail(AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public Task<Result<WorkspaceItem, AppError>> UpsertWorkspaceAsync(WorkspaceItem workspace, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                var now = DateTimeOffset.UtcNow.ToString("O");
                var createdAt = string.IsNullOrWhiteSpace(workspace.CreatedAt) ? now : workspace.CreatedAt;

                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO workspaces (id, name, root_path, is_global, last_synced_at, created_at, updated_at)
                    VALUES (@id, @name, @root_path, @is_global, @last_synced_at, @created_at, @updated_at)
                    ON CONFLICT(id) DO UPDATE SET
                        name = excluded.name,
                        root_path = excluded.root_path,
                        is_global = excluded.is_global,
                        last_synced_at = COALESCE(excluded.last_synced_at, workspaces.last_synced_at),
                        updated_at = excluded.updated_at;
                    """;
                cmd.Parameters.AddWithValue("@id", workspace.Id);
                cmd.Parameters.AddWithValue("@name", workspace.Name.Trim());
                cmd.Parameters.AddWithValue("@root_path", workspace.RootPath.Trim());
                cmd.Parameters.AddWithValue("@is_global", workspace.IsGlobal ? 1 : 0);
                cmd.Parameters.AddWithValue("@last_synced_at", (object?)workspace.LastSyncedAt ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@created_at", createdAt);
                cmd.Parameters.AddWithValue("@updated_at", now);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);

                return workspace with
                {
                    Name = workspace.Name.Trim(),
                    RootPath = workspace.RootPath.Trim(),
                    CreatedAt = createdAt,
                    UpdatedAt = now
                };
            },
            ct);
    }

    public Task<Result<bool, AppError>> DeleteWorkspaceAsync(string id, CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM workspaces WHERE id = @id AND is_global = 0;";
                cmd.Parameters.AddWithValue("@id", id);
                return await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false) > 0;
            },
            ct);
    }

    public async Task<Result<IReadOnlyList<WorkspaceRuleAssignment>, AppError>> GetWorkspaceRuleAssignmentsAsync(
        string workspaceId,
        CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT workspace_id, rule_id, is_enabled, updated_at
                FROM workspace_rule_assignments
                WHERE workspace_id = @wid;
                """;
            cmd.Parameters.AddWithValue("@wid", workspaceId);

            var list = new List<WorkspaceRuleAssignment>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new WorkspaceRuleAssignment(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetInt32(2) != 0,
                    reader.GetString(3)));
            }

            return Result<IReadOnlyList<WorkspaceRuleAssignment>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<WorkspaceRuleAssignment>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<WorkspaceRuleAssignment>, AppError>.Fail(AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public async Task<Result<IReadOnlyList<WorkspaceSkillAssignment>, AppError>> GetWorkspaceSkillAssignmentsAsync(
        string workspaceId,
        CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _connectionFactory.OpenConnectionAsync(readOnly: true, ct: ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT workspace_id, skill_id, is_enabled, updated_at
                FROM workspace_skill_assignments
                WHERE workspace_id = @wid;
                """;
            cmd.Parameters.AddWithValue("@wid", workspaceId);

            var list = new List<WorkspaceSkillAssignment>();
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                list.Add(new WorkspaceSkillAssignment(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetInt32(2) != 0,
                    reader.GetString(3)));
            }

            return Result<IReadOnlyList<WorkspaceSkillAssignment>, AppError>.Ok(list);
        }
        catch (OperationCanceledException)
        {
            return Result<IReadOnlyList<WorkspaceSkillAssignment>, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<WorkspaceSkillAssignment>, AppError>.Fail(AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message));
        }
    }

    public Task<Result<bool, AppError>> SetWorkspaceRuleEnabledAsync(
        string workspaceId,
        string ruleId,
        bool isEnabled,
        CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                var now = DateTimeOffset.UtcNow.ToString("O");
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO workspace_rule_assignments (workspace_id, rule_id, is_enabled, updated_at)
                    VALUES (@wid, @rid, @enabled, @now)
                    ON CONFLICT(workspace_id, rule_id) DO UPDATE SET
                        is_enabled = excluded.is_enabled,
                        updated_at = excluded.updated_at;
                    """;
                cmd.Parameters.AddWithValue("@wid", workspaceId);
                cmd.Parameters.AddWithValue("@rid", ruleId);
                cmd.Parameters.AddWithValue("@enabled", isEnabled ? 1 : 0);
                cmd.Parameters.AddWithValue("@now", now);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return true;
            },
            ct);
    }

    public Task<Result<bool, AppError>> SetWorkspaceSkillEnabledAsync(
        string workspaceId,
        string skillId,
        bool isEnabled,
        CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                var now = DateTimeOffset.UtcNow.ToString("O");
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO workspace_skill_assignments (workspace_id, skill_id, is_enabled, updated_at)
                    VALUES (@wid, @sid, @enabled, @now)
                    ON CONFLICT(workspace_id, skill_id) DO UPDATE SET
                        is_enabled = excluded.is_enabled,
                        updated_at = excluded.updated_at;
                    """;
                cmd.Parameters.AddWithValue("@wid", workspaceId);
                cmd.Parameters.AddWithValue("@sid", skillId);
                cmd.Parameters.AddWithValue("@enabled", isEnabled ? 1 : 0);
                cmd.Parameters.AddWithValue("@now", now);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                return true;
            },
            ct);
    }

    public Task<Result<bool, AppError>> MarkWorkspaceSyncedAsync(
        string workspaceId,
        string syncedAtIso,
        CancellationToken ct = default)
    {
        return _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    UPDATE workspaces
                    SET last_synced_at = @ts, updated_at = @ts
                    WHERE id = @wid;
                    """;
                cmd.Parameters.AddWithValue("@wid", workspaceId);
                cmd.Parameters.AddWithValue("@ts", syncedAtIso);
                return await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false) > 0;
            },
            ct);
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static PromptItem ReadPrompt(SqliteDataReader r) =>
        new(
            r.GetString(0),
            r.GetString(1),
            r.GetString(2),
            r.GetString(3),
            ParseStringList(r.GetString(4)),
            r.GetString(5),
            r.GetString(6),
            r.GetInt32(7) != 0,
            r.GetInt32(8),
            r.GetString(9),
            r.GetString(10),
            r.GetString(11),
            r.GetInt32(12) != 0);

    private static SkillItem ReadSkill(SqliteDataReader r) =>
        new(
            r.GetString(0),
            r.GetString(1),
            r.GetString(2),
            r.GetString(3),
            r.GetString(4),
            ParseStringList(r.GetString(5)),
            r.GetInt32(6),
            r.GetString(7),
            r.GetString(8));

    private static AgentRuleItem ReadRule(SqliteDataReader r) =>
        new(
            r.GetString(0),
            r.GetString(1),
            r.GetString(2),
            r.GetString(3),
            r.GetString(4),
            r.GetString(5),
            r.GetString(6),
            r.GetInt32(7),
            r.GetString(8),
            r.GetString(9),
            r.GetInt32(10),
            r.GetString(11),
            r.GetString(12));

    private static WorkspaceItem ReadWorkspace(SqliteDataReader r) =>
        new(
            r.GetString(0),
            r.GetString(1),
            r.GetString(2),
            r.GetInt32(3) != 0,
            r.IsDBNull(4) ? null : r.GetString(4),
            r.GetString(5),
            r.GetString(6));

    private static IReadOnlyList<string> ParseStringList(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<string>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static string NormalizeRelativePath(string relativePath)
    {
        return (relativePath ?? string.Empty).Replace('\\', '/').Trim().TrimStart('/');
    }

    private static string SanitizeRuleFileName(string? fileName, string title)
    {
        var candidate = string.IsNullOrWhiteSpace(fileName)
            ? PromptVariableParser.Slugify(title, "rule") + ".md"
            : Path.GetFileName(fileName.Trim());
        if (!candidate.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            candidate += ".md";
        }

        return candidate;
    }

    private static async Task<string> EnsureUniqueSlugAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string tableName,
        string baseSlug,
        string currentId,
        CancellationToken ct)
    {
        // Table name is strictly whitelisted internal constant
        var candidate = baseSlug;
        for (var suffix = 2; suffix < 1000; suffix++)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"SELECT id FROM {tableName} WHERE slug = @slug LIMIT 1;";
            cmd.Parameters.AddWithValue("@slug", candidate);
            var existingId = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
            if (existingId is null || string.Equals(existingId, currentId, StringComparison.Ordinal))
            {
                return candidate;
            }

            candidate = $"{baseSlug}-{suffix}";
        }

        return $"{baseSlug}-{Guid.NewGuid().ToString("N")[..6]}";
    }
}
