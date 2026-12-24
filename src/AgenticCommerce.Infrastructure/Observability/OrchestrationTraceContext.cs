namespace AgenticCommerce.Infrastructure.Observability;

/// <summary>
/// Extended trace context for multi-agent orchestrations.
/// Tracks hierarchical relationships between orchestration and workers.
/// Uses AsyncLocal for thread-safe propagation across async operations.
/// </summary>
public static class OrchestrationTraceContext
{
    private static readonly AsyncLocal<Guid?> _orchestrationTraceId = new();
    private static readonly AsyncLocal<string?> _orchestrationId = new();
    private static readonly AsyncLocal<string?> _currentWorkerType = new();
    private static readonly AsyncLocal<Dictionary<string, decimal>?> _workerSpending = new();

    /// <summary>
    /// Current orchestration's LangSmith trace ID
    /// </summary>
    public static Guid? OrchestrationTraceId
    {
        get => _orchestrationTraceId.Value;
        set => _orchestrationTraceId.Value = value;
    }

    /// <summary>
    /// Current orchestration ID
    /// </summary>
    public static string? OrchestrationId
    {
        get => _orchestrationId.Value;
        set => _orchestrationId.Value = value;
    }

    /// <summary>
    /// Current worker type being executed
    /// </summary>
    public static string? CurrentWorkerType
    {
        get => _currentWorkerType.Value;
        set => _currentWorkerType.Value = value;
    }

    /// <summary>
    /// Spending tracker per worker type
    /// </summary>
    public static Dictionary<string, decimal> WorkerSpending =>
        _workerSpending.Value ??= new Dictionary<string, decimal>();

    /// <summary>
    /// Record spending for a worker type
    /// </summary>
    public static void RecordWorkerSpending(string workerType, decimal amount)
    {
        var spending = WorkerSpending;
        spending[workerType] = spending.GetValueOrDefault(workerType, 0m) + amount;
    }

    /// <summary>
    /// Get total spending across all workers
    /// </summary>
    public static decimal GetTotalSpending()
    {
        return WorkerSpending.Values.Sum();
    }

    /// <summary>
    /// Begin a new orchestration scope
    /// </summary>
    public static IDisposable BeginOrchestrationScope(Guid traceId, string orchestrationId)
    {
        var previous = (OrchestrationTraceId, OrchestrationId, _workerSpending.Value);

        OrchestrationTraceId = traceId;
        OrchestrationId = orchestrationId;
        _workerSpending.Value = new Dictionary<string, decimal>();

        return new OrchestrationScope(previous);
    }

    /// <summary>
    /// Begin a worker scope within an orchestration
    /// </summary>
    public static IDisposable BeginWorkerScope(string workerType)
    {
        var previousWorker = CurrentWorkerType;
        CurrentWorkerType = workerType;
        return new WorkerScope(previousWorker);
    }

    private sealed class OrchestrationScope : IDisposable
    {
        private readonly (Guid?, string?, Dictionary<string, decimal>?) _previous;

        public OrchestrationScope((Guid?, string?, Dictionary<string, decimal>?) previous)
            => _previous = previous;

        public void Dispose()
        {
            OrchestrationTraceId = _previous.Item1;
            OrchestrationId = _previous.Item2;
            _workerSpending.Value = _previous.Item3;
        }
    }

    private sealed class WorkerScope : IDisposable
    {
        private readonly string? _previousWorkerType;

        public WorkerScope(string? previousWorkerType)
            => _previousWorkerType = previousWorkerType;

        public void Dispose()
        {
            CurrentWorkerType = _previousWorkerType;
        }
    }
}
