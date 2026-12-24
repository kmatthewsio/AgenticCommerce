using AgenticCommerce.Core.Models;

namespace AgenticCommerce.Core.Interfaces;

/// <summary>
/// Service for orchestrating multi-agent task execution using the Coordinator Pattern
/// </summary>
public interface IMultiAgentOrchestrator
{
    /// <summary>
    /// Start a new multi-agent orchestration.
    /// The coordinator agent will decompose the task into subtasks and delegate to specialized workers.
    /// </summary>
    /// <param name="request">The orchestration request with task and budget</param>
    /// <param name="organizationId">Optional organization ID for multi-tenancy</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>The orchestration result with aggregated worker outputs</returns>
    Task<OrchestrationResult> StartOrchestrationAsync(
        CreateOrchestrationRequest request,
        Guid? organizationId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Get orchestration status and results
    /// </summary>
    /// <param name="orchestrationId">The orchestration ID</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Status response or null if not found</returns>
    Task<OrchestrationStatusResponse?> GetOrchestrationAsync(
        string orchestrationId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Cancel a running orchestration
    /// </summary>
    /// <param name="orchestrationId">The orchestration ID to cancel</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>True if cancelled, false if not found or already completed</returns>
    Task<bool> CancelOrchestrationAsync(
        string orchestrationId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// List orchestrations for an organization
    /// </summary>
    /// <param name="organizationId">Optional organization filter</param>
    /// <param name="limit">Maximum results to return</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>List of orchestration status responses</returns>
    Task<List<OrchestrationStatusResponse>> ListOrchestrationsAsync(
        Guid? organizationId = null,
        int limit = 50,
        CancellationToken cancellationToken = default);
}
