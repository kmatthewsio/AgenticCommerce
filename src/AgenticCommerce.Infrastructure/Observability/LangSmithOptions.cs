namespace AgenticCommerce.Infrastructure.Observability;

/// <summary>
/// Configuration options for LangSmith tracing integration.
/// </summary>
public class LangSmithOptions
{
    /// <summary>
    /// Whether LangSmith tracing is enabled.
    /// </summary>
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// LangSmith API key (starts with lsv2_pt_).
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// Project name in LangSmith for organizing traces.
    /// </summary>
    public string ProjectName { get; set; } = "AgenticCommerce";

    /// <summary>
    /// LangSmith API endpoint.
    /// </summary>
    public string Endpoint { get; set; } = "https://api.smith.langchain.com";

    /// <summary>
    /// LangSmith Agent ID for agent-based tracing.
    /// </summary>
    public string? AgentId { get; set; }

    /// <summary>
    /// LangSmith Agent Environment (e.g., "local", "staging", "production").
    /// </summary>
    public string AgentEnvironment { get; set; } = "local";

    /// <summary>
    /// Whether to track token usage from LLM calls.
    /// </summary>
    public bool TrackTokenUsage { get; set; } = true;

    /// <summary>
    /// Whether to track Semantic Kernel function calls.
    /// </summary>
    public bool TrackFunctionCalls { get; set; } = true;

    /// <summary>
    /// Whether to track x402 payments as trace events.
    /// </summary>
    public bool TrackX402Payments { get; set; } = true;

    /// <summary>
    /// Sampling rate for traces (0.0 to 1.0). 1.0 = 100% of traces.
    /// </summary>
    public double SamplingRate { get; set; } = 1.0;
}
