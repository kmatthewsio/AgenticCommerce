using AgenticCommerce.API.Middleware;
using AgenticCommerce.Core.Interfaces;
using AgenticCommerce.Core.Models;
using Microsoft.AspNetCore.Mvc;

namespace AgenticCommerce.API.Controllers;

/// <summary>
/// Multi-Agent Orchestration API
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Tags("Multi-Agent Orchestration")]
public class OrchestrationsController : ControllerBase
{
    private readonly IMultiAgentOrchestrator _orchestrator;
    private readonly ILogger<OrchestrationsController> _logger;

    public OrchestrationsController(
        IMultiAgentOrchestrator orchestrator,
        ILogger<OrchestrationsController> logger)
    {
        _orchestrator = orchestrator;
        _logger = logger;
    }

    /// <summary>
    /// Start a new multi-agent orchestration
    /// </summary>
    /// <remarks>
    /// The coordinator agent will decompose the task into subtasks and delegate
    /// to specialized worker agents (Research, Payment, Http, Analysis).
    ///
    /// Example request:
    /// ```json
    /// {
    ///   "task": "Research the best AI image generation APIs under $0.05/image, then compare options",
    ///   "budget": 1.00
    /// }
    /// ```
    ///
    /// The coordinator will:
    /// 1. Analyze the task and create a decomposition plan
    /// 2. Assign subtasks to appropriate worker agents
    /// 3. Execute workers in dependency order
    /// 4. Aggregate results and return
    /// </remarks>
    /// <param name="request">The orchestration request with task and budget</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Orchestration result with aggregated worker outputs</returns>
    [HttpPost]
    [ProducesResponseType(typeof(OrchestrationResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<OrchestrationResult>> StartOrchestration(
        [FromBody] CreateOrchestrationRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(request.Task))
            {
                return BadRequest(new { error = "Task is required" });
            }

            if (request.Budget <= 0)
            {
                return BadRequest(new { error = "Budget must be greater than 0" });
            }

            var orgId = HttpContext.GetOrganizationId();

            _logger.LogInformation(
                "Starting orchestration for org {OrgId} with budget ${Budget}",
                orgId, request.Budget);

            var result = await _orchestrator.StartOrchestrationAsync(request, orgId, cancellationToken);

            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to start orchestration");
            return StatusCode(500, new { error = ex.Message });
        }
    }

    /// <summary>
    /// Get orchestration status and results
    /// </summary>
    /// <param name="id">The orchestration ID</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Orchestration status and results if completed</returns>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(OrchestrationStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrchestrationStatusResponse>> GetOrchestration(
        string id,
        CancellationToken cancellationToken)
    {
        var result = await _orchestrator.GetOrchestrationAsync(id, cancellationToken);

        if (result == null)
        {
            return NotFound(new { error = $"Orchestration {id} not found" });
        }

        return Ok(result);
    }

    /// <summary>
    /// Cancel a running orchestration
    /// </summary>
    /// <param name="id">The orchestration ID to cancel</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Success or not found</returns>
    [HttpPost("{id}/cancel")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> CancelOrchestration(
        string id,
        CancellationToken cancellationToken)
    {
        var success = await _orchestrator.CancelOrchestrationAsync(id, cancellationToken);

        if (!success)
        {
            return NotFound(new { error = $"Orchestration {id} not found or already completed" });
        }

        return Ok(new { message = $"Orchestration {id} cancelled" });
    }

    /// <summary>
    /// List orchestrations
    /// </summary>
    /// <param name="limit">Maximum results to return (default 50)</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>List of orchestration status responses</returns>
    [HttpGet]
    [ProducesResponseType(typeof(List<OrchestrationStatusResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<List<OrchestrationStatusResponse>>> ListOrchestrations(
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var orgId = HttpContext.GetOrganizationId();
        var results = await _orchestrator.ListOrchestrationsAsync(orgId, limit, cancellationToken);
        return Ok(results);
    }

    /// <summary>
    /// Get available worker agent types
    /// </summary>
    /// <returns>Dictionary of worker types and their configurations</returns>
    [HttpGet("workers")]
    [ProducesResponseType(typeof(Dictionary<string, WorkerAgentConfig>), StatusCodes.Status200OK)]
    public ActionResult<Dictionary<string, WorkerAgentConfig>> GetAvailableWorkers(
        [FromServices] IWorkerAgentService workerService)
    {
        var workers = workerService.GetAvailableWorkers();
        return Ok(workers);
    }
}
