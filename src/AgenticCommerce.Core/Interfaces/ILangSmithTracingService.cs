namespace AgenticCommerce.Core.Interfaces;

/// <summary>
/// Service for tracing agent execution to LangSmith.
/// </summary>
public interface ILangSmithTracingService
{
    /// <summary>
    /// Whether LangSmith tracing is enabled and configured.
    /// </summary>
    bool IsEnabled { get; }

    /// <summary>
    /// Start a new agent run trace (top-level span).
    /// </summary>
    Task<Guid> StartAgentRunAsync(
        string agentId,
        string agentName,
        string task,
        Dictionary<string, object>? metadata = null);

    /// <summary>
    /// Complete an agent run with success.
    /// </summary>
    Task CompleteAgentRunAsync(
        Guid runId,
        string result,
        List<string>? transactionIds = null,
        decimal? amountSpent = null);

    /// <summary>
    /// Complete an agent run with error.
    /// </summary>
    Task FailAgentRunAsync(Guid runId, string error);

    /// <summary>
    /// Track an LLM call as a child span.
    /// </summary>
    Task<Guid> StartLlmCallAsync(
        Guid? parentRunId,
        string modelId,
        IEnumerable<(string role, string content)> messages,
        double? temperature = null,
        int? maxTokens = null);

    /// <summary>
    /// Complete an LLM call.
    /// </summary>
    Task CompleteLlmCallAsync(
        Guid runId,
        string response,
        int? inputTokens = null,
        int? outputTokens = null);

    /// <summary>
    /// Fail an LLM call.
    /// </summary>
    Task FailLlmCallAsync(Guid runId, string error);

    /// <summary>
    /// Track a function invocation as a child span.
    /// </summary>
    Task<Guid> StartFunctionCallAsync(
        Guid? parentRunId,
        string pluginName,
        string functionName,
        Dictionary<string, object?> arguments,
        bool isAutoInvoked = false);

    /// <summary>
    /// Complete a function call.
    /// </summary>
    Task CompleteFunctionCallAsync(Guid runId, object? result);

    /// <summary>
    /// Fail a function call.
    /// </summary>
    Task FailFunctionCallAsync(Guid runId, string error);

    /// <summary>
    /// Record an x402 payment associated with the current run.
    /// </summary>
    Task RecordPaymentAsync(
        Guid? parentRunId,
        string transactionHash,
        decimal amountUsdc,
        string network,
        string recipient);

    /// <summary>
    /// Submit feedback for a run (user rating, etc.).
    /// </summary>
    Task SubmitFeedbackAsync(
        Guid runId,
        string key,
        double score,
        string? comment = null);
}
