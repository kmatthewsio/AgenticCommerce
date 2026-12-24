namespace AgenticCommerce.Core.Models;

/// <summary>
/// Request to create a new multi-agent orchestration
/// </summary>
public class CreateOrchestrationRequest
{
    /// <summary>
    /// The complex task to be decomposed and executed by multiple agents
    /// </summary>
    public string Task { get; set; } = string.Empty;

    /// <summary>
    /// Total budget in USDC for the entire orchestration
    /// </summary>
    public decimal Budget { get; set; }

    /// <summary>
    /// Optional per-worker budget limits (e.g., {"PaymentAgent": 5.00})
    /// </summary>
    public Dictionary<string, decimal>? WorkerBudgets { get; set; }

    /// <summary>
    /// Maximum number of workers that can run in parallel
    /// </summary>
    public int? MaxParallelWorkers { get; set; }

    /// <summary>
    /// Maximum iterations to prevent infinite loops
    /// </summary>
    public int? MaxIterations { get; set; }
}

/// <summary>
/// Result of a multi-agent orchestration
/// </summary>
public class OrchestrationResult
{
    /// <summary>
    /// Unique identifier for the orchestration
    /// </summary>
    public string OrchestrationId { get; set; } = string.Empty;

    /// <summary>
    /// Current status (Pending, Running, Completed, Failed, Cancelled)
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// Final aggregated result from all workers
    /// </summary>
    public string? Result { get; set; }

    /// <summary>
    /// Error message if status is Failed
    /// </summary>
    public string? ErrorMessage { get; set; }

    /// <summary>
    /// Total amount spent across all workers
    /// </summary>
    public decimal TotalSpent { get; set; }

    /// <summary>
    /// Remaining budget after orchestration
    /// </summary>
    public decimal RemainingBudget { get; set; }

    /// <summary>
    /// Results from each worker agent
    /// </summary>
    public List<WorkerExecutionResult> WorkerResults { get; set; } = new();

    /// <summary>
    /// All transaction IDs from payments
    /// </summary>
    public List<string> TransactionIds { get; set; } = new();

    /// <summary>
    /// When the orchestration started
    /// </summary>
    public DateTime StartedAt { get; set; }

    /// <summary>
    /// When the orchestration completed (null if still running)
    /// </summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>
    /// Total duration of the orchestration
    /// </summary>
    public TimeSpan? Duration => CompletedAt.HasValue ? CompletedAt - StartedAt : null;
}

/// <summary>
/// Result from an individual worker agent execution
/// </summary>
public class WorkerExecutionResult
{
    /// <summary>
    /// Type of worker (Research, Payment, Http, Analysis)
    /// </summary>
    public string WorkerType { get; set; } = string.Empty;

    /// <summary>
    /// The subtask this worker was assigned
    /// </summary>
    public string Subtask { get; set; } = string.Empty;

    /// <summary>
    /// Execution status (Pending, Running, Completed, Failed)
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// Result output from the worker
    /// </summary>
    public string? Result { get; set; }

    /// <summary>
    /// Error message if worker failed
    /// </summary>
    public string? ErrorMessage { get; set; }

    /// <summary>
    /// Amount spent by this worker
    /// </summary>
    public decimal AmountSpent { get; set; }

    /// <summary>
    /// Execution duration
    /// </summary>
    public TimeSpan? Duration { get; set; }

    /// <summary>
    /// Transaction IDs for any payments made
    /// </summary>
    public List<string> TransactionIds { get; set; } = new();
}

/// <summary>
/// Response for orchestration status queries
/// </summary>
public class OrchestrationStatusResponse
{
    public string Id { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string OriginalTask { get; set; } = string.Empty;
    public decimal TotalBudget { get; set; }
    public decimal RemainingBudget { get; set; }
    public decimal TotalSpent { get; set; }
    public int WorkerCount { get; set; }
    public int CompletedWorkers { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public OrchestrationResult? Result { get; set; }
}

/// <summary>
/// Shared context passed between coordinator and workers
/// </summary>
public class OrchestrationContext
{
    /// <summary>
    /// Unique identifier for the orchestration
    /// </summary>
    public string OrchestrationId { get; set; } = string.Empty;

    /// <summary>
    /// LangSmith parent trace ID for hierarchical tracing
    /// </summary>
    public Guid ParentTraceId { get; set; }

    /// <summary>
    /// Original task provided by the user
    /// </summary>
    public string OriginalTask { get; set; } = string.Empty;

    /// <summary>
    /// Results from previously completed workers
    /// </summary>
    public List<WorkerExecutionResult> PreviousResults { get; set; } = new();

    /// <summary>
    /// Shared state across workers (key-value store)
    /// </summary>
    public Dictionary<string, object> SharedState { get; set; } = new();

    /// <summary>
    /// Total remaining budget across all workers
    /// </summary>
    public decimal TotalBudgetRemaining { get; set; }

    /// <summary>
    /// Record spending and update remaining budget
    /// </summary>
    public void RecordSpending(decimal amount)
    {
        TotalBudgetRemaining -= amount;
        var currentSpent = SharedState.TryGetValue("total_spent", out var spent) ? (decimal)spent : 0m;
        SharedState["total_spent"] = currentSpent + amount;
    }

    /// <summary>
    /// Get the total amount spent so far
    /// </summary>
    public decimal GetTotalSpent()
    {
        return SharedState.TryGetValue("total_spent", out var spent) ? (decimal)spent : 0m;
    }

    /// <summary>
    /// Add a transaction ID to the shared state
    /// </summary>
    public void AddTransactionId(string transactionId)
    {
        if (!SharedState.ContainsKey("transaction_ids"))
        {
            SharedState["transaction_ids"] = new List<string>();
        }
        ((List<string>)SharedState["transaction_ids"]).Add(transactionId);
    }

    /// <summary>
    /// Get all transaction IDs collected during orchestration
    /// </summary>
    public List<string> GetTransactionIds()
    {
        return SharedState.TryGetValue("transaction_ids", out var ids) ? (List<string>)ids : new List<string>();
    }
}
