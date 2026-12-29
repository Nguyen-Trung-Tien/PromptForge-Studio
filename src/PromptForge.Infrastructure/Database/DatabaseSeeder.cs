using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;

namespace PromptForge.Infrastructure.Database;

public sealed class DatabaseSeeder : IDatabaseSeeder
{
    public const string CorePackId = "pack_core_v1";
    private const string SeedTimestamp = "2026-12-28T00:00:00.0000000Z";

    private readonly ISqliteWriteQueue _writeQueue;
    private readonly ILogger<DatabaseSeeder> _logger;

    public DatabaseSeeder(ISqliteWriteQueue writeQueue, ILogger<DatabaseSeeder> logger)
    {
        _writeQueue = writeQueue;
        _logger = logger;
    }

    public async Task<Result<SeedSummary, AppError>> SeedAsync(CancellationToken ct = default)
    {
        var result = await _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
                try
                {
                    await SeedKnowledgePackAsync(conn, tx, token).ConfigureAwait(false);
                    await SeedPromptBlocksAsync(conn, tx, token).ConfigureAwait(false);
                    await SeedLogicRulesAsync(conn, tx, token).ConfigureAwait(false);
                    await SeedTechRadarItemsAsync(conn, tx, token).ConfigureAwait(false);
                    await SeedSampleProjectAsync(conn, tx, token).ConfigureAwait(false);

                    await tx.CommitAsync(token).ConfigureAwait(false);
                }
                catch
                {
                    await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    throw;
                }

                var blocksCount = await CountAsync(conn, "SELECT COUNT(*) FROM prompt_blocks WHERE pack_id = @p;", CorePackId, token).ConfigureAwait(false);
                var rulesCount = await CountAsync(conn, "SELECT COUNT(*) FROM logic_rules WHERE pack_id = @p;", CorePackId, token).ConfigureAwait(false);
                var radarCount = await CountAsync(conn, "SELECT COUNT(*) FROM tech_radar_items;", null, token).ConfigureAwait(false);
                var projectsCount = await CountAsync(conn, "SELECT COUNT(*) FROM projects;", null, token).ConfigureAwait(false);

                return new SeedSummary(CorePackId, blocksCount, rulesCount, radarCount, projectsCount);
            },
            ct).ConfigureAwait(false);

        if (result.IsSuccess && result.Value is not null)
        {
            var s = result.Value;
            _logger.LogInformation(
                "Idempotent seed verified for {PackId}: {Blocks} blocks, {Rules} rules, {Radar} tech radar items, {Projects} projects.",
                s.PackId,
                s.PromptBlocksCount,
                s.LogicRulesCount,
                s.TechRadarItemsCount,
                s.ProjectsCount);
        }

        return result;
    }

    private static async Task SeedKnowledgePackAsync(SqliteConnection conn, SqliteTransaction tx, CancellationToken ct)
    {
        const string manifestJson = """
            {
              "manifestVersion": "1.0",
              "packId": "pack_core_v1",
              "packVersion": "1.0.0",
              "minAppVersion": "1.0.0",
              "platforms": ["WEB_FULLSTACK", "DESKTOP_NATIVE"],
              "phases": ["phase_0", "phase_1", "phase_2", "phase_3", "phase_4"],
              "wizardSteps": [
                {
                  "id": "core_identity",
                  "labelKey": "Wizard_Step_Identity",
                  "fields": [
                    { "key": "projectName", "labelKey": "Wizard_Field_ProjectName", "fieldType": "text", "defaultValue": "PromptForge App" },
                    {
                      "key": "platform",
                      "labelKey": "Wizard_Field_Platform",
                      "fieldType": "select",
                      "defaultValue": "DESKTOP_NATIVE",
                      "options": [
                        { "value": "DESKTOP_NATIVE", "labelKey": "Option_Platform_Desktop", "techRadarStackKey": "dotnet" },
                        { "value": "WEB_FULLSTACK", "labelKey": "Option_Platform_Web", "techRadarStackKey": "nextjs" }
                      ]
                    },
                    {
                      "key": "repoMode",
                      "labelKey": "Wizard_Field_RepoMode",
                      "fieldType": "select",
                      "defaultValue": "GREENFIELD",
                      "options": [
                        { "value": "GREENFIELD", "labelKey": "Option_RepoMode_Greenfield" },
                        { "value": "BROWNFIELD_UPGRADE", "labelKey": "Option_RepoMode_Brownfield" }
                      ]
                    }
                  ]
                },
                {
                  "id": "topology_stack",
                  "labelKey": "Wizard_Step_Stack",
                  "fields": [
                    {
                      "key": "infraMode",
                      "labelKey": "Wizard_Field_InfraMode",
                      "fieldType": "select",
                      "defaultValue": "LOCAL_EMBEDDED",
                      "options": [
                        { "value": "LOCAL_EMBEDDED", "labelKey": "Option_Infra_LocalEmbedded" },
                        { "value": "DOCKER_COMPOSE", "labelKey": "Option_Infra_DockerCompose", "techRadarStackKey": "postgresql" }
                      ]
                    },
                    {
                      "key": "stack",
                      "labelKey": "Wizard_Field_Stack",
                      "fieldType": "select",
                      "defaultValue": "DOTNET_10_WINUI3",
                      "options": [
                        { "value": "DOTNET_10_WINUI3", "labelKey": "Option_Stack_DotNetWinUI3", "techRadarStackKey": "dotnet", "platformScope": "DESKTOP_NATIVE" },
                        { "value": "TAURI_RUST_REACT", "labelKey": "Option_Stack_Tauri", "platformScope": "DESKTOP_NATIVE" },
                        { "value": "NEXTJS_NESTJS_DRIZZLE", "labelKey": "Option_Stack_NextNestDrizzle", "techRadarStackKey": "nextjs", "platformScope": "WEB_FULLSTACK" }
                      ]
                    },
                    { "key": "database_port", "labelKey": "Wizard_Field_DatabasePort", "fieldType": "text", "defaultValue": "5433", "platformScope": "WEB_FULLSTACK" },
                    { "key": "storage_engine", "labelKey": "Wizard_Field_StorageEngine", "fieldType": "text", "defaultValue": "SQLite WAL + FTS5", "platformScope": "DESKTOP_NATIVE" }
                  ]
                },
                {
                  "id": "roles_i18n_ui",
                  "labelKey": "Wizard_Step_RolesUi",
                  "fields": [
                    { "key": "roles", "labelKey": "Wizard_Field_Roles", "fieldType": "text", "defaultValue": "Admin, Member" },
                    {
                      "key": "i18n_locale",
                      "labelKey": "Wizard_Field_I18n",
                      "fieldType": "select",
                      "defaultValue": "vi-VN",
                      "options": [
                        { "value": "vi-VN", "labelKey": "Option_Lang_Vi" },
                        { "value": "en-US", "labelKey": "Option_Lang_En" },
                        { "value": "bilingual", "labelKey": "Option_Lang_Bilingual" }
                      ]
                    },
                    {
                      "key": "ui_style",
                      "labelKey": "Wizard_Field_UiStyle",
                      "fieldType": "select",
                      "defaultValue": "FLUENT_MICA_ALT",
                      "options": [
                        { "value": "FLUENT_MICA_ALT", "labelKey": "Option_UiStyle_FluentMica" },
                        { "value": "LINEAR_SOLID", "labelKey": "Option_UiStyle_LinearSolid" }
                      ]
                    }
                  ]
                }
              ]
            }
            """;

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR IGNORE INTO knowledge_packs (
                id, name, source_url, pack_version, manifest_version, min_app_version,
                manifest_hash, manifest_json, is_active, synced_at
            )
            VALUES (
                @id, @name, @source_url, @pack_version, @manifest_version, @min_app_version,
                @manifest_hash, @manifest_json, 1, @synced_at
            );
            """;
        cmd.Parameters.AddWithValue("@id", CorePackId);
        cmd.Parameters.AddWithValue("@name", "PromptForge Core Knowledge Pack v1.0.0");
        cmd.Parameters.AddWithValue("@source_url", "builtin://pack_core_v1");
        cmd.Parameters.AddWithValue("@pack_version", "1.0.0");
        cmd.Parameters.AddWithValue("@manifest_version", "1.0");
        cmd.Parameters.AddWithValue("@min_app_version", "1.0.0");
        cmd.Parameters.AddWithValue("@manifest_hash", ComputeSha256(manifestJson));
        cmd.Parameters.AddWithValue("@manifest_json", manifestJson);
        cmd.Parameters.AddWithValue("@synced_at", SeedTimestamp);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task SeedPromptBlocksAsync(SqliteConnection conn, SqliteTransaction tx, CancellationToken ct)
    {
        var blocks = new (string Id, string Slug, string Phase, string Platform, string Category, string Title, string ContentMd)[]
        {
            // WEB_FULLSTACK (Next.js + NestJS + Drizzle + PostgreSQL 5433) — Phase 0 -> Phase 4
            (
                "blk_web_p0_arch",
                "web-phase0-architecture-spec",
                "phase_0",
                "WEB_FULLSTACK",
                "architecture",
                "Web Fullstack — Đặc tả Kiến trúc & ADR",
                """
                # Phase 0 — Kiến trúc {{project_name}} (Web Fullstack)
                Thiết lập tài liệu kiến trúc ({{repo_mode}}) cho {{project_name}} sử dụng {{frontend_stack}} và {{backend_stack}}.
                - Database: {{database_engine}} trên cổng {{database_port}}.
                - ORM: {{orm_framework}} với migration chuẩn hóa.
                - Xác thực & phân quyền: {{auth_strategy}} (Vai trò: {{roles}}).
                - Giao diện & Ngôn ngữ: Phong cách `{{ui_style}}`, Theme `{{theme_name}}` (Backbone `{{theme_backbone}}`, Accent `{{theme_accent}}`), i18n `{{i18n_locale}}`.
                """
            ),
            (
                "blk_web_p1_postgres_docker",
                "web-phase1-postgres-docker",
                "phase_1",
                "WEB_FULLSTACK",
                "infrastructure",
                "Web Fullstack — Docker Compose & PostgreSQL 5433",
                """
                # Phase 1 — Hạ tầng PostgreSQL & Docker cho {{project_name}}
                Khởi tạo `docker-compose.yml` với PostgreSQL {{postgres_version}} ánh xạ cổng {{database_port}}:5432.
                Cấu hình Drizzle ORM và healthcheck tự động trước khi khởi chạy NestJS API.
                """
            ),
            (
                "blk_web_p2_api_contract",
                "web-phase2-nestjs-api",
                "phase_2",
                "WEB_FULLSTACK",
                "backend",
                "Web Fullstack — NestJS API & Drizzle Schema",
                """
                # Phase 2 — Backend API cho {{project_name}}
                Xây dựng các module NestJS chuẩn REST/OpenAPI cho thực thể {{core_entities}}.
                Áp dụng DTO validation, mã lỗi chuẩn hóa {{error_prefix}} và tích hợp Drizzle ORM.
                """
            ),
            (
                "blk_web_p3_nextjs_ui",
                "web-phase3-nextjs-frontend",
                "phase_3",
                "WEB_FULLSTACK",
                "frontend",
                "Web Fullstack — Next.js App Router & Design Tokens",
                """
                # Phase 3 — Giao diện Next.js cho {{project_name}}
                Triển khai Next.js App Router kết nối {{api_base_url}}, phong cách `{{ui_style}}` với Theme `{{theme_name}}` (`{{theme_backbone}}` / `{{theme_accent}}`), ngôn ngữ `{{i18n_locale}}` và hỗ trợ đủ 5 trạng thái UI.
                """
            ),
            (
                "blk_web_p4_qa_deploy",
                "web-phase4-qa-release",
                "phase_4",
                "WEB_FULLSTACK",
                "qa",
                "Web Fullstack — Kiểm thử E2E & CI/CD Release",
                """
                # Phase 4 — Kiểm thử & Phát hành {{project_name}}
                Chạy Playwright E2E, kiểm tra bảo mật phụ thuộc và đóng gói Docker image production cho {{deploy_target}}.
                """
            ),

            // DESKTOP_NATIVE (.NET 10 LTS + WinUI 3 + SQLite WAL) — Phase 0 -> Phase 4
            (
                "blk_desk_p0_arch",
                "desktop-phase0-architecture-spec",
                "phase_0",
                "DESKTOP_NATIVE",
                "architecture",
                "Desktop Native — Kiến trúc Clean/Hexagonal & ADR",
                """
                # Phase 0 — Kiến trúc {{project_name}} (Desktop Native)
                Chốt kiến trúc Clean/Hexagonal 4 tầng ({{repo_mode}}) trên {{dotnet_version}} kết hợp {{ui_framework}} và {{storage_engine}}.
                - Dữ liệu cục bộ lưu tại {{local_data_root}} dưới quyền người dùng chuẩn (Vai trò: {{roles}}).
                - Giao diện & Ngôn ngữ: Phong cách `{{ui_style}}`, Theme `{{theme_name}}` (Backbone `{{theme_backbone}}`, Accent `{{theme_accent}}`), i18n `{{i18n_locale}}`.
                """
            ),
            (
                "blk_desk_p1_nuget_supply_chain",
                "desktop-phase1-nuget-audit-cpm",
                "phase_1",
                "DESKTOP_NATIVE",
                "security",
                "Desktop Native — NuGetAudit & Directory.Packages.props",
                """
                # Phase 1 — Khóa Chuỗi cung ứng .NET 10 LTS cho {{project_name}}
                Thiết lập `Directory.Build.props` bật cứng `Nullable=enable`, `TreatWarningsAsErrors=true`, `NuGetAuditMode=all`, `NuGetAuditLevel=moderate`.
                Quản lý phiên bản tập trung qua `Directory.Packages.props` và chạy quét lỗ hổng trong cổng `verify`.
                """
            ),
            (
                "blk_desk_p1_sqlite_wal",
                "desktop-phase1-sqlite-wal-fts5",
                "phase_1",
                "DESKTOP_NATIVE",
                "storage",
                "Desktop Native — SQLite WAL, FTS5 & Single-Writer Queue",
                """
                # Phase 1 — Lưu trữ SQLite WAL & FTS5 cho {{project_name}}
                Cấu hình `PRAGMA journal_mode=WAL`, `PRAGMA foreign_keys=ON`, `PRAGMA busy_timeout=5000`.
                Tuần tự hóa toàn bộ lệnh ghi qua `SqliteWriteQueue` dùng `Channel<T>` và duy trì tối đa {{backup_retention_count}} bản sao lưu.
                """
            ),
            (
                "blk_desk_p2_core_engine",
                "desktop-phase2-core-engine",
                "phase_2",
                "DESKTOP_NATIVE",
                "core",
                "Desktop Native — Core Services & Result<T, AppError>",
                """
                # Phase 2 — Lõi xử lý tất định cho {{project_name}}
                Triển khai các dịch vụ cốt lõi trả `Result<T, AppError>` theo từ điển mã lỗi {{error_dictionary_name}}.
                Bảo đảm 100% bất đồng bộ kèm `CancellationToken` và `ConfigureAwait(false)`.
                """
            ),
            (
                "blk_desk_p3_integration",
                "desktop-phase3-ports-adapters",
                "phase_3",
                "DESKTOP_NATIVE",
                "integration",
                "Desktop Native — Hexagonal Ports & Secret Vault",
                """
                # Phase 3 — Tích hợp Hexagonal & Windows DPAPI Vault cho {{project_name}}
                Cô lập mọi tích hợp ngoài sau Hexagonal Ports; lưu khóa bí mật trong Windows DPAPI Vault và kiểm soát đường dẫn qua `FileSystemGuard`.
                """
            ),
            (
                "blk_desk_p4_winui_qa",
                "desktop-phase4-winui3-qa",
                "phase_4",
                "DESKTOP_NATIVE",
                "ui",
                "Desktop Native — WinUI 3 Semantic Tokens, Multi-DPI & Release",
                """
                # Phase 4 — Giao diện WinUI 3 & Kiểm định {{project_name}}
                Áp dụng `SemanticTokens.xaml` theo phong cách `{{ui_style}}`, Theme `{{theme_name}}` (`{{theme_backbone}}` / `{{theme_accent}}`), i18n `{{i18n_locale}}`, 0 Emoji, Multi-DPI 100%-200% và đóng gói Unpackaged Self-Contained bằng {{packaging_tool}}.
                """
            )
        };

        foreach (var b in blocks)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR IGNORE INTO prompt_blocks (
                    id, pack_id, slug, phase_key, platform_key, category, title,
                    content_md, content_hash, version, is_active, updated_at
                )
                VALUES (
                    @id, @pack_id, @slug, @phase_key, @platform_key, @category, @title,
                    @content_md, @content_hash, 1, 1, @updated_at
                );
                """;
            cmd.Parameters.AddWithValue("@id", b.Id);
            cmd.Parameters.AddWithValue("@pack_id", CorePackId);
            cmd.Parameters.AddWithValue("@slug", b.Slug);
            cmd.Parameters.AddWithValue("@phase_key", b.Phase);
            cmd.Parameters.AddWithValue("@platform_key", b.Platform);
            cmd.Parameters.AddWithValue("@category", b.Category);
            cmd.Parameters.AddWithValue("@title", b.Title);
            cmd.Parameters.AddWithValue("@content_md", b.ContentMd);
            cmd.Parameters.AddWithValue("@content_hash", ComputeSha256(b.ContentMd));
            cmd.Parameters.AddWithValue("@updated_at", SeedTimestamp);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            // Idempotently upgrade legacy v1 seeded UI/Phase-0 blocks that did not reference {{ui_style}}
            if (b.ContentMd.Contains("{{ui_style}}", StringComparison.Ordinal))
            {
                await using var upCmd = conn.CreateCommand();
                upCmd.Transaction = tx;
                upCmd.CommandText = """
                    UPDATE prompt_blocks
                    SET content_md = @content_md, content_hash = @content_hash
                    WHERE id = @id AND pack_id = @pack_id AND version = 1 AND content_md NOT LIKE '%{{ui_style}}%';
                    """;
                upCmd.Parameters.AddWithValue("@id", b.Id);
                upCmd.Parameters.AddWithValue("@pack_id", CorePackId);
                upCmd.Parameters.AddWithValue("@content_md", b.ContentMd);
                upCmd.Parameters.AddWithValue("@content_hash", ComputeSha256(b.ContentMd));
                await upCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task SeedLogicRulesAsync(SqliteConnection conn, SqliteTransaction tx, CancellationToken ct)
    {
        var rules = new (string Id, int Priority, string IfExprJson, string ActionType, string TargetBlockId, string? DependsOnBlockId, string? ErrorCode)[]
        {
            (
                "rule_local_embedded_exclude_postgres",
                200,
                """{"op":"eq","field":"infraMode","value":"LOCAL_EMBEDDED"}""",
                "EXCLUDE",
                "blk_web_p1_postgres_docker",
                null,
                null
            ),
            (
                "rule_dotnet10_winui3_require_nuget_audit",
                200,
                """{"op":"eq","field":"stack","value":"DOTNET_10_WINUI3"}""",
                "REQUIRE",
                "blk_desk_p1_nuget_supply_chain",
                "blk_desk_p0_arch",
                null
            ),
            (
                "rule_dotnet10_winui3_require_sqlite_wal",
                190,
                """{"op":"all","conditions":[{"op":"eq","field":"stack","value":"DOTNET_10_WINUI3"},{"op":"eq","field":"infraMode","value":"LOCAL_EMBEDDED"}]}""",
                "REQUIRE",
                "blk_desk_p1_sqlite_wal",
                "blk_desk_p1_nuget_supply_chain",
                null
            ),
            (
                "rule_web_fullstack_require_postgres_docker",
                180,
                """{"op":"all","conditions":[{"op":"eq","field":"platform","value":"WEB_FULLSTACK"},{"op":"neq","field":"infraMode","value":"LOCAL_EMBEDDED"}]}""",
                "REQUIRE",
                "blk_web_p1_postgres_docker",
                "blk_web_p0_arch",
                null
            )
        };

        foreach (var r in rules)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR IGNORE INTO logic_rules (
                    id, pack_id, priority, if_expr_json, action_type,
                    target_block_id, depends_on_block_id, error_code, is_active
                )
                VALUES (
                    @id, @pack_id, @priority, @if_expr_json, @action_type,
                    @target_block_id, @depends_on_block_id, @error_code, 1
                );
                """;
            cmd.Parameters.AddWithValue("@id", r.Id);
            cmd.Parameters.AddWithValue("@pack_id", CorePackId);
            cmd.Parameters.AddWithValue("@priority", r.Priority);
            cmd.Parameters.AddWithValue("@if_expr_json", r.IfExprJson);
            cmd.Parameters.AddWithValue("@action_type", r.ActionType);
            cmd.Parameters.AddWithValue("@target_block_id", r.TargetBlockId);
            cmd.Parameters.AddWithValue("@depends_on_block_id", (object?)r.DependsOnBlockId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@error_code", (object?)r.ErrorCode ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task SeedTechRadarItemsAsync(SqliteConnection conn, SqliteTransaction tx, CancellationToken ct)
    {
        var items = new (string StackKey, string CurrentLts, string EolDate, string CveSeverity, string RecommendedVersion, string SourceUrl)[]
        {
            ("dotnet", "10.0 LTS", "2028-11-14", "NONE", "10.0.16", "https://endoflife.date/dotnet"),
            ("nextjs", "15.x LTS", "2027-10-31", "NONE", "15.5.0", "https://endoflife.date/nextjs"),
            ("postgresql", "17.x LTS", "2029-11-08", "NONE", "17.4", "https://endoflife.date/postgresql")
        };

        foreach (var item in items)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR IGNORE INTO tech_radar_items (
                    stack_key, current_lts, eol_date, cve_severity,
                    recommended_version, source_url, checked_at
                )
                VALUES (
                    @stack_key, @current_lts, @eol_date, @cve_severity,
                    @recommended_version, @source_url, @checked_at
                );
                """;
            cmd.Parameters.AddWithValue("@stack_key", item.StackKey);
            cmd.Parameters.AddWithValue("@current_lts", item.CurrentLts);
            cmd.Parameters.AddWithValue("@eol_date", item.EolDate);
            cmd.Parameters.AddWithValue("@cve_severity", item.CveSeverity);
            cmd.Parameters.AddWithValue("@recommended_version", item.RecommendedVersion);
            cmd.Parameters.AddWithValue("@source_url", item.SourceUrl);
            cmd.Parameters.AddWithValue("@checked_at", SeedTimestamp);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task SeedSampleProjectAsync(SqliteConnection conn, SqliteTransaction tx, CancellationToken ct)
    {
        const string sampleConfigJson = """
            {
              "schemaVersion": 1,
              "projectName": "PromptForge Sample Desktop App",
              "platform": "DESKTOP_NATIVE",
              "stack": "DOTNET_10_WINUI3",
              "infraMode": "LOCAL_EMBEDDED",
              "storage_engine": "SQLite WAL + FTS5"
            }
            """;

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT OR IGNORE INTO projects (
                id, name, local_repo_path, config_schema_version,
                config_json, version, created_at, updated_at
            )
            VALUES (
                @id, @name, NULL, 1,
                @config_json, 1, @created_at, @updated_at
            );
            """;
        cmd.Parameters.AddWithValue("@id", "proj_sample_desktop_v1");
        cmd.Parameters.AddWithValue("@name", "PromptForge Sample Desktop App");
        cmd.Parameters.AddWithValue("@config_json", sampleConfigJson);
        cmd.Parameters.AddWithValue("@created_at", SeedTimestamp);
        cmd.Parameters.AddWithValue("@updated_at", SeedTimestamp);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<int> CountAsync(
        SqliteConnection conn,
        string sql,
        string? paramValue,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        if (paramValue is not null)
        {
            cmd.Parameters.AddWithValue("@p", paramValue);
        }

        var result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(result);
    }

    private static string ComputeSha256(string input)
    {
        var bytes = Encoding.UTF8.GetBytes(input.Replace("\r\n", "\n", StringComparison.Ordinal));
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}
