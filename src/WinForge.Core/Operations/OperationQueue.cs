using System.Collections.Concurrent;
using WinForge.Common.Enums;
using WinForge.Core.Events;

namespace WinForge.Core.Operations;

public record OperationProgressInfo
{
    public string OperationId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public double Percentage { get; init; }
    public string CurrentItem { get; init; } = string.Empty;
    public int ProcessedCount { get; init; }
    public int TotalCount { get; init; }
    public string SpeedText { get; init; } = string.Empty;
    public TimeSpan? EstimatedTimeRemaining { get; init; }
    public OperationStatus Status { get; init; } = OperationStatus.Running;
}

public interface IOperation
{
    string Id { get; }
    string Title { get; }
    Task ExecuteAsync(IProgress<OperationProgressInfo> progress, CancellationToken cancellationToken);
}

public interface IOperationQueue
{
    string Enqueue(IOperation operation);
    void Cancel(string operationId);
    IReadOnlyList<OperationProgressInfo> GetActiveOperations();
}

public class OperationQueue : IOperationQueue
{
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _cancellations = new();
    private readonly ConcurrentDictionary<string, OperationProgressInfo> _operations = new();
    private readonly IEventBus _eventBus;

    public OperationQueue(IEventBus eventBus)
    {
        _eventBus = eventBus;
    }

    public string Enqueue(IOperation operation)
    {
        var cts = new CancellationTokenSource();
        _cancellations[operation.Id] = cts;

        var initialInfo = new OperationProgressInfo
        {
            OperationId = operation.Id,
            Title = operation.Title,
            Percentage = 0,
            Status = OperationStatus.Pending
        };
        _operations[operation.Id] = initialInfo;

        var progress = new Progress<OperationProgressInfo>(info =>
        {
            _operations[operation.Id] = info;
            _eventBus.Publish(new OperationProgressEvent(info.OperationId, info.Title, info.Percentage, info.CurrentItem));
        });

        _ = Task.Run(async () =>
        {
            try
            {
                await operation.ExecuteAsync(progress, cts.Token);
                _operations[operation.Id] = _operations[operation.Id] with { Status = OperationStatus.Completed, Percentage = 100 };
            }
            catch (OperationCanceledException)
            {
                _operations[operation.Id] = _operations[operation.Id] with { Status = OperationStatus.Cancelled };
            }
            catch (Exception ex)
            {
                _operations[operation.Id] = _operations[operation.Id] with { Status = OperationStatus.Failed, CurrentItem = ex.Message };
            }
            finally
            {
                _cancellations.TryRemove(operation.Id, out _);
                EvictOldCompletedOperations();
            }
        });

        return operation.Id;
    }

    private const int MaxRetainedCompletedOperations = 50;

    private void EvictOldCompletedOperations()
    {
        var inactive = _operations.Values
            .Where(o => o.Status is OperationStatus.Completed or OperationStatus.Cancelled or OperationStatus.Failed)
            .ToList();

        if (inactive.Count > MaxRetainedCompletedOperations)
        {
            var toRemove = inactive.Take(inactive.Count - MaxRetainedCompletedOperations);
            foreach (var item in toRemove)
            {
                _operations.TryRemove(item.OperationId, out _);
            }
        }
    }

    public void Cancel(string operationId)
    {
        if (_cancellations.TryGetValue(operationId, out var cts))
        {
            cts.Cancel();
        }
    }

    public IReadOnlyList<OperationProgressInfo> GetActiveOperations() => _operations.Values.ToList();
}
