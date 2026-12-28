using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;
using PromptForge.Domain.Entities;
using PromptForge.Infrastructure.Storage;

namespace PromptForge.Infrastructure.Database;

public sealed class BackupRetentionManager : IBackupRetentionManager
{
    public const int MaxRetainedBackups = 5;

    private readonly AppPaths _paths;
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ILogger<BackupRetentionManager> _logger;

    public BackupRetentionManager(
        AppPaths paths,
        ISqliteConnectionFactory connectionFactory,
        ILogger<BackupRetentionManager> logger)
    {
        _paths = paths;
        _connectionFactory = connectionFactory;
        _logger = logger;
    }

    public async Task<Result<BackupRecord, AppError>> CreateBackupAsync(string reason, CancellationToken ct = default)
    {
        try
        {
            _paths.EnsureDirectoriesExist();

            if (!File.Exists(_paths.DatabasePath))
            {
                return Result<BackupRecord, AppError>.Fail(
                    AppError.Create(ErrorCodes.IoPathDenied, technicalDetail: "Database file does not exist yet."));
            }

            var safeReason = SanitizeReason(reason);
            var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
            var fileName = $"promptforge_{timestamp}_v{safeReason}.db";
            var destinationPath = Path.Combine(_paths.BackupsDirectory, fileName);

            await using var sourceConn = await _connectionFactory.OpenConnectionAsync(readOnly: false, ct)
                .ConfigureAwait(false);

            var destBuilder = new SqliteConnectionStringBuilder
            {
                DataSource = destinationPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false
            };

            await using (var destConn = new SqliteConnection(destBuilder.ToString()))
            {
                await destConn.OpenAsync(ct).ConfigureAwait(false);
                sourceConn.BackupDatabase(destConn);
            }

            PruneOldBackups();

            var fileInfo = new FileInfo(destinationPath);
            var record = new BackupRecord(
                fileInfo.Name,
                fileInfo.FullName,
                fileInfo.Length,
                fileInfo.CreationTimeUtc);

            _logger.LogInformation("Created SQLite backup {BackupFile} ({SizeBytes} bytes).", record.FileName, record.SizeBytes);
            return Result<BackupRecord, AppError>.Ok(record);
        }
        catch (OperationCanceledException)
        {
            return Result<BackupRecord, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create SQLite backup.");
            return Result<BackupRecord, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
    }

    public Task<Result<IReadOnlyList<BackupRecord>, AppError>> ListBackupsAsync(CancellationToken ct = default)
    {
        _paths.EnsureDirectoriesExist();

        var records = new DirectoryInfo(_paths.BackupsDirectory)
            .GetFiles("promptforge_*.db")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .ThenByDescending(f => f.Name, StringComparer.Ordinal)
            .Select(f => new BackupRecord(f.Name, f.FullName, f.Length, f.LastWriteTimeUtc))
            .ToList();

        return Task.FromResult(Result<IReadOnlyList<BackupRecord>, AppError>.Ok(records));
    }

    private void PruneOldBackups()
    {
        var files = new DirectoryInfo(_paths.BackupsDirectory)
            .GetFiles("promptforge_*.db")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .ThenByDescending(f => f.Name, StringComparer.Ordinal)
            .ToList();

        if (files.Count <= MaxRetainedBackups)
        {
            return;
        }

        foreach (var oldFile in files.Skip(MaxRetainedBackups))
        {
            try
            {
                oldFile.Delete();
                _logger.LogInformation("Pruned old SQLite backup {BackupFile}.", oldFile.Name);
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Could not delete old backup file {BackupFile}.", oldFile.Name);
            }
        }
    }

    private static string SanitizeReason(string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return "manual";
        }

        var chars = reason
            .Trim()
            .ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '_')
            .ToArray();

        return new string(chars);
    }
}
