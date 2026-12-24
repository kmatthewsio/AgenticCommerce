namespace AgenticCommerce.Infrastructure.Observability;

/// <summary>
/// Holds current trace context for async propagation using AsyncLocal.
/// Enables parent-child run relationships across async boundaries.
/// </summary>
public static class LangSmithTraceContext
{
    private static readonly AsyncLocal<Guid?> _currentRunId = new();
    private static readonly AsyncLocal<string?> _currentAgentId = new();
    private static readonly AsyncLocal<List<PaymentTraceInfo>?> _payments = new();

    /// <summary>
    /// Current parent run ID for creating child spans.
    /// </summary>
    public static Guid? CurrentRunId
    {
        get => _currentRunId.Value;
        set => _currentRunId.Value = value;
    }

    /// <summary>
    /// Current agent ID for correlation.
    /// </summary>
    public static string? CurrentAgentId
    {
        get => _currentAgentId.Value;
        set => _currentAgentId.Value = value;
    }

    /// <summary>
    /// Payments recorded during the current agent run.
    /// </summary>
    public static List<PaymentTraceInfo> Payments
    {
        get => _payments.Value ??= new List<PaymentTraceInfo>();
        set => _payments.Value = value;
    }

    /// <summary>
    /// Begin a new trace scope. Disposes to restore previous context.
    /// </summary>
    public static IDisposable BeginScope(Guid runId, string? agentId = null)
    {
        var previousRunId = CurrentRunId;
        var previousAgentId = CurrentAgentId;
        var previousPayments = _payments.Value;

        CurrentRunId = runId;
        CurrentAgentId = agentId;
        _payments.Value = new List<PaymentTraceInfo>();

        return new TraceScope(previousRunId, previousAgentId, previousPayments);
    }

    /// <summary>
    /// Clear the current trace context.
    /// </summary>
    public static void Clear()
    {
        CurrentRunId = null;
        CurrentAgentId = null;
        _payments.Value = null;
    }

    private sealed class TraceScope : IDisposable
    {
        private readonly Guid? _previousRunId;
        private readonly string? _previousAgentId;
        private readonly List<PaymentTraceInfo>? _previousPayments;

        public TraceScope(Guid? previousRunId, string? previousAgentId, List<PaymentTraceInfo>? previousPayments)
        {
            _previousRunId = previousRunId;
            _previousAgentId = previousAgentId;
            _previousPayments = previousPayments;
        }

        public void Dispose()
        {
            CurrentRunId = _previousRunId;
            CurrentAgentId = _previousAgentId;
            _payments.Value = _previousPayments;
        }
    }
}

/// <summary>
/// Information about an x402 payment for trace correlation.
/// </summary>
public record PaymentTraceInfo(
    string TransactionHash,
    decimal AmountUsdc,
    string Network,
    string Recipient,
    DateTimeOffset Timestamp);
