using AgenticCommerce.Core.Models;

namespace AgenticCommerce.Core.Interfaces;

/// <summary>
/// Service for executing specialized worker agents within an orchestration
/// </summary>
public interface IWorkerAgentService
{
    /// <summary>
    /// Execute a subtask with a specialized worker agent
    /// </summary>
    /// <param name="orchestrationId">Parent orchestration ID</param>
    /// <param name="workerType">Type of worker (Research, Payment, Http, Analysis)</param>
    /// <param name="subtask">The subtask description to execute</param>
    /// <param name="allocatedBudget">Budget allocated to this worker</param>
    /// <param name="context">Shared orchestration context</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Result of the worker execution</returns>
    Task<WorkerExecutionResult> ExecuteWorkerTaskAsync(
        string orchestrationId,
        string workerType,
        string subtask,
        decimal allocatedBudget,
        OrchestrationContext context,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Get available worker types and their capabilities
    /// </summary>
    /// <returns>Dictionary of worker type to configuration</returns>
    Dictionary<string, WorkerAgentConfig> GetAvailableWorkers();
}
