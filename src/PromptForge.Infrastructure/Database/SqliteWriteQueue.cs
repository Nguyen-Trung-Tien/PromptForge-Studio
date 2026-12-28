using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using PromptForge.Domain.Common;

namespace PromptForge.Infrastructure.Database;

public interface ISqliteWriteQueue : IAsyncDisposable
{
    Task<Result<T, AppError>> EnqueueAsync<T>(
        Func<SqliteConnection, CancellationToken, Task<T>> operation,
        CancellationToken ct = default);

    Task<Result<Unit, AppError>> EnqueueAsync(
        Func<SqliteConnection, CancellationToken, Task> operation,
        CancellationToken ct = default);

    Task DrainAndCheckpointAsync(CancellationToken ct = default);
}

public sealed class SqliteWriteQueue : ISqliteWriteQueue
{
    private readonly ISqliteConnectionFactory _connectionFactory;
    private readonly ILogger<SqliteWriteQueue> _logger;
    private readonly Channel<Func<SqliteConnection, Task>> _channel;
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly Task _consumerTask;
    private int _disposed;

    public SqliteWriteQueue(
        ISqliteConnectionFactory connectionFactory,
        ILogger<SqliteWriteQueue> logger)
    {
        _connectionFactory = connectionFactory;
        _logger = logger;
        _channel = Channel.CreateUnbounded<Func<SqliteConnection, Task>>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });
        _consumerTask = Task.Run(RunWriterLoopAsync);
    }

    public async Task<Result<T, AppError>> EnqueueAsync<T>(
        Func<SqliteConnection, CancellationToken, Task<T>> operation,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (Volatile.Read(ref _disposed) == 1)
        {
            return Result<T, AppError>.Fail(
                AppError.Create(ErrorCodes.DbBusyTimeout, technicalDetail: "SQLite write queue is disposed."));
        }

        if (ct.IsCancellationRequested)
        {
            return Result<T, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }

        var tcs = new TaskCompletionSource<Result<T, AppError>>(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task WorkItem(SqliteConnection conn)
        {
            if (ct.IsCancellationRequested)
            {
                tcs.TrySetResult(Result<T, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled)));
                return;
            }

            try
            {
                var value = await operation(conn, ct).ConfigureAwait(false);
                tcs.TrySetResult(Result<T, AppError>.Ok(value));
            }
            catch (OperationCanceledException)
            {
                tcs.TrySetResult(Result<T, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled)));
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6) // SQLITE_BUSY / SQLITE_LOCKED
            {
                _logger.LogError(ex, "SQLite busy/locked error during serialized write.");
                tcs.TrySetResult(Result<T, AppError>.Fail(
                    AppError.Create(ErrorCodes.DbBusyTimeout, technicalDetail: ex.Message)));
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19) // SQLITE_CONSTRAINT
            {
                _logger.LogWarning(ex, "SQLite constraint violation during write.");
                tcs.TrySetResult(Result<T, AppError>.Fail(
                    AppError.Create(ErrorCodes.DbIntegrityError, technicalDetail: ex.Message)));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during SQLite write operation.");
                tcs.TrySetResult(Result<T, AppError>.Fail(
                    AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message)));
            }
        }

        if (!_channel.Writer.TryWrite(WorkItem))
        {
            return Result<T, AppError>.Fail(
                AppError.Create(ErrorCodes.DbBusyTimeout, technicalDetail: "SQLite write queue has been closed."));
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    public Task<Result<Unit, AppError>> EnqueueAsync(
        Func<SqliteConnection, CancellationToken, Task> operation,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        return EnqueueAsync(
            async (conn, token) =>
            {
                await operation(conn, token).ConfigureAwait(false);
                return Unit.Value;
            },
            ct);
    }

    public async Task DrainAndCheckpointAsync(CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            await _consumerTask.ConfigureAwait(false);
            return;
        }

        _channel.Writer.TryComplete();
        await _consumerTask.WaitAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await DrainAndCheckpointAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _shutdownCts.Cancel();
            _shutdownCts.Dispose();
        }
    }

    private async Task RunWriterLoopAsync()
    {
        SqliteConnection? connection = null;
        try
        {
            connection = await _connectionFactory.OpenConnectionAsync(readOnly: false, _shutdownCts.Token)
                .ConfigureAwait(false);

            await foreach (var workItem in _channel.Reader.ReadAllAsync(_shutdownCts.Token).ConfigureAwait(false))
            {
                await workItem(connection).ConfigureAwait(false);
            }

            // Graceful WAL checkpoint on drain
            await using var checkpointCmd = connection.CreateCommand();
            checkpointCmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            await checkpointCmd.ExecuteNonQueryAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Fatal failure in SQLite single-writer consumer loop.");
        }
        finally
        {
            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
