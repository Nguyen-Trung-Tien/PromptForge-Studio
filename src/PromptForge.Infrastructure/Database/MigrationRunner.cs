using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Infrastructure.Storage;

namespace PromptForge.Infrastructure.Database;

public sealed record MigrationScript(string Version, string Name, string Sql, string Sha256);

public interface IMigrationSource
{
    IReadOnlyList<MigrationScript> LoadScripts();
}

public sealed class EmbeddedMigrationSource : IMigrationSource
{
    private static readonly Regex FilePattern = new(@"(?<version>\d{4})_(?<name>[a-z0-9_]+)\.sql$", RegexOptions.Compiled);

    public IReadOnlyList<MigrationScript> LoadScripts()
    {
        var assembly = typeof(EmbeddedMigrationSource).Assembly;
        var resourceNames = assembly.GetManifestResourceNames()
            .Where(n => n.Contains(".Database.Migrations.", StringComparison.Ordinal) &&
                        n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

        var scripts = new List<MigrationScript>(resourceNames.Count);
        foreach (var resourceName in resourceNames)
        {
            var match = FilePattern.Match(resourceName);
            if (!match.Success)
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing embedded migration resource: {resourceName}");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var rawSql = reader.ReadToEnd();
            var normalizedSql = rawSql.Replace("\r\n", "\n", StringComparison.Ordinal);
            var hash = ComputeSha256(normalizedSql);

            scripts.Add(new MigrationScript(
                match.Groups["version"].Value,
                $"{match.Groups["version"].Value}_{match.Groups["name"].Value}.sql",
                normalizedSql,
                hash));
        }

        return scripts.OrderBy(s => s.Version, StringComparer.Ordinal).ToList();
    }

    public static string ComputeSha256(string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content.Replace("\r\n", "\n", StringComparison.Ordinal));
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}

public sealed class DirectoryMigrationSource : IMigrationSource
{
    private static readonly Regex FilePattern = new(@"^(?<version>\d{4})_(?<name>[a-z0-9_]+)\.sql$", RegexOptions.Compiled);
    private readonly string _directoryPath;

    public DirectoryMigrationSource(string directoryPath)
    {
        _directoryPath = directoryPath;
    }

    public IReadOnlyList<MigrationScript> LoadScripts()
    {
        if (!Directory.Exists(_directoryPath))
        {
            return [];
        }

        var files = Directory.GetFiles(_directoryPath, "*.sql")
            .OrderBy(Path.GetFileName, StringComparer.Ordinal);

        var scripts = new List<MigrationScript>();
        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            var match = FilePattern.Match(fileName);
            if (!match.Success)
            {
                continue;
            }

            var rawSql = File.ReadAllText(file, Encoding.UTF8);
            var normalizedSql = rawSql.Replace("\r\n", "\n", StringComparison.Ordinal);
            var hash = EmbeddedMigrationSource.ComputeSha256(normalizedSql);

            scripts.Add(new MigrationScript(match.Groups["version"].Value, fileName, normalizedSql, hash));
        }

        return scripts.OrderBy(s => s.Version, StringComparer.Ordinal).ToList();
    }
}

public sealed class MigrationRunner : IMigrationRunner
{
    private readonly AppPaths _paths;
    private readonly ISqliteWriteQueue _writeQueue;
    private readonly IBackupRetentionManager _backupRetentionManager;
    private readonly IMigrationSource _migrationSource;
    private readonly ILogger<MigrationRunner> _logger;

    public MigrationRunner(
        AppPaths paths,
        ISqliteWriteQueue writeQueue,
        IBackupRetentionManager backupRetentionManager,
        IMigrationSource migrationSource,
        ILogger<MigrationRunner> logger)
    {
        _paths = paths;
        _writeQueue = writeQueue;
        _backupRetentionManager = backupRetentionManager;
        _migrationSource = migrationSource;
        _logger = logger;
    }

    public async Task<Result<MigrationResult, AppError>> RunMigrationsAsync(CancellationToken ct = default)
    {
        var scripts = _migrationSource.LoadScripts();
        if (scripts.Count == 0)
        {
            return Result<MigrationResult, AppError>.Fail(
                AppError.Create(ErrorCodes.DbMigrationFailed, technicalDetail: "No migration scripts found."));
        }

        // Step 1: Ensure __schema_migrations table exists & read applied versions
        var appliedResult = await _writeQueue.EnqueueAsync(
            async (conn, token) =>
            {
                await using (var createCmd = conn.CreateCommand())
                {
                    createCmd.CommandText = """
                        CREATE TABLE IF NOT EXISTS __schema_migrations (
                            version    TEXT PRIMARY KEY,
                            sha256     TEXT NOT NULL,
                            applied_at TEXT NOT NULL
                        );
                        """;
                    await createCmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }

                var applied = new Dictionary<string, string>(StringComparer.Ordinal);
                await using (var selectCmd = conn.CreateCommand())
                {
                    selectCmd.CommandText = "SELECT version, sha256 FROM __schema_migrations ORDER BY version ASC;";
                    await using var reader = await selectCmd.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        applied[reader.GetString(0)] = reader.GetString(1);
                    }
                }

                return applied;
            },
            ct).ConfigureAwait(false);

        if (appliedResult.IsFailure)
        {
            return Result<MigrationResult, AppError>.Fail(
                AppError.Create(ErrorCodes.DbMigrationFailed, technicalDetail: appliedResult.Error?.TechnicalDetail));
        }

        var appliedMap = appliedResult.Value!;

        // Step 2: Verify SHA-256 of ALL already-applied migrations (Fail-fast on tamper!)
        var pending = new List<MigrationScript>();
        foreach (var script in scripts)
        {
            if (appliedMap.TryGetValue(script.Version, out var recordedSha256))
            {
                if (!string.Equals(recordedSha256, script.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogCritical(
                        "Migration checksum mismatch for version {Version} ({FileName}). Expected {Expected}, actual {Actual}.",
                        script.Version,
                        script.Name,
                        recordedSha256,
                        script.Sha256);

                    return Result<MigrationResult, AppError>.Fail(
                        AppError.Create(
                            ErrorCodes.DbMigrationFailed,
                            @params: new Dictionary<string, string> { ["version"] = script.Version },
                            technicalDetail: $"Migration {script.Name} SHA-256 mismatch. Recorded={recordedSha256}, Current={script.Sha256}"));
                }
            }
            else
            {
                pending.Add(script);
            }
        }

        if (pending.Count == 0)
        {
            var latest = scripts[^1].Version;
            _logger.LogInformation("Database schema is up-to-date at version {Version}.", latest);
            return Result<MigrationResult, AppError>.Ok(new MigrationResult(0, scripts.Count, latest));
        }

        // Step 3: Auto-backup before applying new migrations if database already exists with previous migrations
        if (File.Exists(_paths.DatabasePath) && appliedMap.Count > 0)
        {
            var targetVer = pending[^1].Version;
            var backupResult = await _backupRetentionManager.CreateBackupAsync(targetVer, ct).ConfigureAwait(false);
            if (backupResult.IsFailure)
            {
                _logger.LogWarning("Pre-migration backup warning: {Detail}", backupResult.Error?.TechnicalDetail);
            }
        }

        // Step 4: Apply each pending migration atomically through the single-writer queue
        var appliedNow = 0;
        foreach (var script in pending)
        {
            var execResult = await _writeQueue.EnqueueAsync(
                async (conn, token) =>
                {
                    await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
                    try
                    {
                        await using (var cmd = conn.CreateCommand())
                        {
                            cmd.Transaction = tx;
                            cmd.CommandText = script.Sql;
                            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        await using (var recordCmd = conn.CreateCommand())
                        {
                            recordCmd.Transaction = tx;
                            recordCmd.CommandText = """
                                INSERT INTO __schema_migrations (version, sha256, applied_at)
                                VALUES (@version, @sha256, @applied_at);
                                """;
                            recordCmd.Parameters.AddWithValue("@version", script.Version);
                            recordCmd.Parameters.AddWithValue("@sha256", script.Sha256);
                            recordCmd.Parameters.AddWithValue("@applied_at", DateTimeOffset.UtcNow.ToString("O"));
                            await recordCmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }

                        await tx.CommitAsync(token).ConfigureAwait(false);
                    }
                    catch
                    {
                        await tx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                        throw;
                    }
                },
                ct).ConfigureAwait(false);

            if (execResult.IsFailure)
            {
                return Result<MigrationResult, AppError>.Fail(
                    AppError.Create(
                        ErrorCodes.DbMigrationFailed,
                        @params: new Dictionary<string, string> { ["version"] = script.Version },
                        technicalDetail: execResult.Error?.TechnicalDetail));
            }

            appliedNow++;
            _logger.LogInformation("Applied migration {Version} ({FileName}).", script.Version, script.Name);
        }

        return Result<MigrationResult, AppError>.Ok(
            new MigrationResult(appliedNow, scripts.Count, scripts[^1].Version));
    }
}
