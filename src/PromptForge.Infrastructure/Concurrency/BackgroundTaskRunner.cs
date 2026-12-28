using System.Collections.Concurrent;
using PromptForge.Application.Ports;
using PromptForge.Domain.Common;

namespace PromptForge.Infrastructure.Concurrency;

public sealed class BackgroundTaskRunner : IBackgroundTaskRunner
{
    private readonly SemaphoreSlim _networkGate;
    private readonly SemaphoreSlim _ioGate;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeTasks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, BackgroundTaskState> _taskStates = new(StringComparer.Ordinal);
    private int _disposed;

    public event EventHandler<IReadOnlyList<BackgroundTaskState>>? ActiveTasksChanged;

    public IReadOnlyList<BackgroundTaskState> ActiveTasks => _taskStates.Values.ToList();

    public BackgroundTaskRunner(int maxNetworkConcurrency = 3, int maxIoConcurrency = 2)
    {
        _networkGate = new SemaphoreSlim(Math.Max(1, maxNetworkConcurrency), Math.Max(1, maxNetworkConcurrency));
        _ioGate = new SemaphoreSlim(Math.Max(1, maxIoConcurrency), Math.Max(1, maxIoConcurrency));
    }

    public async Task<Result<T, AppError>> RunAsync<T>(
        string taskId,
        BackgroundTaskCategory category,
        Func<IProgress<BackgroundTaskProgress>, CancellationToken, Task<Result<T, AppError>>> work,
        IProgress<BackgroundTaskProgress>? progress = null,
        CancellationToken externalCt = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (string.IsNullOrWhiteSpace(taskId))
        {
            taskId = $"task_{Guid.NewGuid():N}";
        }

        if (Volatile.Read(ref _disposed) == 1)
        {
            return Result<T, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled, technicalDetail: "BackgroundTaskRunner is disposed."));
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        if (!_activeTasks.TryAdd(taskId, linkedCts))
        {
            return Result<T, AppError>.Fail(
                AppError.Create(ErrorCodes.ValidationFailed, technicalDetail: $"Background task '{taskId}' is already running."));
        }

        var gate = category == BackgroundTaskCategory.Network ? _networkGate : _ioGate;
        var acquired = false;
        var reporter = new ForwardingProgress(p =>
        {
            if (p.Status is BackgroundTaskStatus.Queued or BackgroundTaskStatus.Running)
            {
                _taskStates[taskId] = new BackgroundTaskState(taskId, category, p.Percent, p.CurrentStep, p.Status);
                PublishState();
            }

            progress?.Report(p);
        });

        try
        {
            reporter.Report(new BackgroundTaskProgress(taskId, 0, "Queued", BackgroundTaskStatus.Queued));
            await gate.WaitAsync(linkedCts.Token).ConfigureAwait(false);
            acquired = true;

            reporter.Report(new BackgroundTaskProgress(taskId, 5, "Running", BackgroundTaskStatus.Running));
            var result = await work(reporter, linkedCts.Token).ConfigureAwait(false);

            if (result.IsSuccess)
            {
                reporter.Report(new BackgroundTaskProgress(taskId, 100, "Completed", BackgroundTaskStatus.Completed));
            }
            else if (result.Error?.Code == ErrorCodes.InternalCancelled)
            {
                reporter.Report(new BackgroundTaskProgress(taskId, 0, "Cancelled", BackgroundTaskStatus.Cancelled));
            }
            else
            {
                reporter.Report(new BackgroundTaskProgress(taskId, 0, "Failed", BackgroundTaskStatus.Failed));
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            reporter.Report(new BackgroundTaskProgress(taskId, 0, "Cancelled", BackgroundTaskStatus.Cancelled));
            return Result<T, AppError>.Fail(AppError.Create(ErrorCodes.InternalCancelled));
        }
        catch (Exception ex)
        {
            reporter.Report(new BackgroundTaskProgress(taskId, 0, "Failed", BackgroundTaskStatus.Failed));
            return Result<T, AppError>.Fail(
                AppError.Create(ErrorCodes.InternalUnexpected, technicalDetail: ex.Message));
        }
        finally
        {
            _activeTasks.TryRemove(taskId, out _);
            _taskStates.TryRemove(taskId, out _);
            PublishState();
            if (acquired)
            {
                gate.Release();
            }
        }
    }

    public bool CancelTask(string taskId)
    {
        if (string.IsNullOrWhiteSpace(taskId) || !_activeTasks.TryGetValue(taskId, out var cts))
        {
            return false;
        }

        try
        {
            cts.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    public void CancelAll()
    {
        foreach (var kv in _activeTasks)
        {
            try
            {
                kv.Value.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed by RunAsync finally
            }
        }
    }

    public IReadOnlyCollection<string> GetActiveTaskIds() => _activeTasks.Keys.ToList();

    private void PublishState()
    {
        ActiveTasksChanged?.Invoke(this, _taskStates.Values.ToList());
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        CancelAll();
        _activeTasks.Clear();
        _taskStates.Clear();
        _networkGate.Dispose();
        _ioGate.Dispose();
    }

    private sealed class ForwardingProgress(Action<BackgroundTaskProgress> onReport) : IProgress<BackgroundTaskProgress>
    {
        public void Report(BackgroundTaskProgress value) => onReport(value);
    }
}
