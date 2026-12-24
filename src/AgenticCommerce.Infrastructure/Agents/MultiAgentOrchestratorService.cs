using AgenticCommerce.Core.Interfaces;
using AgenticCommerce.Core.Models;
using AgenticCommerce.Infrastructure.Data;
using AgenticCommerce.Infrastructure.Observability;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AgenticCommerce.Infrastructure.Agents;

/// <summary>
/// Multi-Agent Orchestrator using the Coordinator Pattern (Hub-and-Spoke).
/// Decomposes complex tasks into subtasks and delegates to specialized worker agents.
/// </summary>
public class MultiAgentOrchestratorService : IMultiAgentOrchestrator
{
    private readonly AgenticCommerceDbContext _dbContext;
    private readonly IWorkerAgentService _workerService;
    private readonly ILangSmithTracingService _tracingService;
    private readonly ILogger<MultiAgentOrchestratorService> _logger;
    private readonly AIOptions _aiOptions;
    private readonly Kernel? _coordinatorKernel;

    /// <summary>
    /// System prompt for the coordinator agent that decomposes tasks
    /// </summary>
    private const string CoordinatorSystemPrompt = @"You are a Coordinator Agent responsible for decomposing complex tasks into subtasks and delegating them to specialized worker agents.

AVAILABLE WORKERS:
- ResearchAgent: Researches services, compares options, analyzes data, finds information
- PaymentAgent: Handles payments, budget verification, executes USDC transfers
- HttpAgent: Makes API calls, handles x402 paid endpoints, retrieves external data
- AnalysisAgent: Processes data, generates reports, synthesizes findings

YOUR RESPONSIBILITIES:
1. Analyze the user's task
2. Break it into logical subtasks (maximum 5)
3. Assign each subtask to the most appropriate worker
4. Allocate budget portions to workers (you have ${BUDGET} total)
5. Define dependencies between subtasks

RESPONSE FORMAT:
You MUST respond with ONLY a valid JSON object in this exact format (no markdown, no explanation):

{
  ""reasoning"": ""Brief explanation of your decomposition strategy"",
  ""subtasks"": [
    {
      ""id"": 1,
      ""worker"": ""ResearchAgent"",
      ""task"": ""Research AI API providers and their pricing"",
      ""budget"": 0.05,
      ""dependsOn"": []
    },
    {
      ""id"": 2,
      ""worker"": ""AnalysisAgent"",
      ""task"": ""Analyze findings and recommend best option"",
      ""budget"": 0.02,
      ""dependsOn"": [1]
    }
  ]
}

RULES:
- Maximum 5 subtasks per orchestration
- Allocate budget wisely - workers can only spend their allocated portion
- Use dependsOn to create execution order (empty array = can run first/in parallel)
- Be specific in task descriptions
- Total allocated budgets must not exceed ${BUDGET}
- Each worker should have enough budget for their task type:
  * ResearchAgent: Usually needs $0.01-0.10 (no payments, just LLM)
  * PaymentAgent: Needs budget for actual USDC transfers
  * HttpAgent: Needs budget for x402 API payments
  * AnalysisAgent: Usually needs $0.01-0.10 (no payments, just LLM)

RESPOND WITH JSON ONLY - NO OTHER TEXT.";

    public MultiAgentOrchestratorService(
        AgenticCommerceDbContext dbContext,
        IWorkerAgentService workerService,
        ILangSmithTracingService tracingService,
        ILogger<MultiAgentOrchestratorService> logger,
        IOptions<AIOptions> aiOptions)
    {
        _dbContext = dbContext;
        _workerService = workerService;
        _tracingService = tracingService;
        _logger = logger;
        _aiOptions = aiOptions.Value;

        // Initialize coordinator kernel
        if (!string.IsNullOrEmpty(_aiOptions.OpenAIApiKey))
        {
            var builder = Kernel.CreateBuilder();
            builder.AddOpenAIChatCompletion(
                modelId: _aiOptions.OpenAIModel!,
                apiKey: _aiOptions.OpenAIApiKey!);
            _coordinatorKernel = builder.Build();
        }
    }

    /// <inheritdoc/>
    public async Task<OrchestrationResult> StartOrchestrationAsync(
        CreateOrchestrationRequest request,
        Guid? organizationId = null,
        CancellationToken cancellationToken = default)
    {
        var orchestrationId = $"orch_{Guid.NewGuid():N}";
        var startTime = DateTime.UtcNow;

        _logger.LogInformation(
            "Starting orchestration {OrchestrationId} with budget ${Budget}",
            orchestrationId, request.Budget);

        // Create orchestration entity
        var orchestration = new OrchestrationEntity
        {
            Id = orchestrationId,
            OrganizationId = organizationId,
            OriginalTask = request.Task,
            TotalBudget = request.Budget,
            RemainingBudget = request.Budget,
            TotalSpent = 0,
            Status = "Running",
            CreatedAt = DateTime.UtcNow,
            StartedAt = DateTime.UtcNow
        };

        _dbContext.Orchestrations.Add(orchestration);
        await _dbContext.SaveChangesAsync(cancellationToken);

        // Start LangSmith trace
        var traceId = await _tracingService.StartAgentRunAsync(
            agentId: orchestrationId,
            agentName: "Coordinator",
            task: request.Task,
            metadata: new Dictionary<string, object>
            {
                ["type"] = "orchestration",
                ["budget"] = request.Budget
            });

        orchestration.TraceId = traceId;
        await _dbContext.SaveChangesAsync(cancellationToken);

        using var traceScope = LangSmithTraceContext.BeginScope(traceId, orchestrationId);

        try
        {
            // Step 1: Decompose task using coordinator LLM
            var plan = await DecomposeTaskAsync(request.Task, request.Budget, cancellationToken);

            if (plan == null || plan.Subtasks.Count == 0)
            {
                throw new InvalidOperationException("Failed to decompose task into subtasks");
            }

            orchestration.DecomposedTasksJson = JsonSerializer.Serialize(plan);
            await _dbContext.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Orchestration {OrchestrationId} decomposed into {SubtaskCount} subtasks",
                orchestrationId, plan.Subtasks.Count);

            // Step 2: Create orchestration context
            var context = new OrchestrationContext
            {
                OrchestrationId = orchestrationId,
                ParentTraceId = traceId,
                OriginalTask = request.Task,
                TotalBudgetRemaining = request.Budget
            };

            // Step 3: Execute subtasks respecting dependencies
            var workerResults = await ExecuteSubtasksAsync(
                orchestration, plan, context, request, cancellationToken);

            // Step 4: Aggregate results
            var totalSpent = workerResults.Sum(r => r.AmountSpent);
            var allTransactionIds = workerResults.SelectMany(r => r.TransactionIds).ToList();
            var aggregatedResult = AggregateResults(request.Task, workerResults);

            // Update orchestration
            orchestration.Status = workerResults.All(r => r.Status == "Completed") ? "Completed" : "Failed";
            orchestration.Result = aggregatedResult;
            orchestration.TotalSpent = totalSpent;
            orchestration.RemainingBudget = request.Budget - totalSpent;
            orchestration.CompletedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync(cancellationToken);

            // Complete trace
            await _tracingService.CompleteAgentRunAsync(
                traceId, aggregatedResult, allTransactionIds, totalSpent);

            _logger.LogInformation(
                "Orchestration {OrchestrationId} completed. Spent ${TotalSpent}",
                orchestrationId, totalSpent);

            return new OrchestrationResult
            {
                OrchestrationId = orchestrationId,
                Status = orchestration.Status,
                Result = aggregatedResult,
                TotalSpent = totalSpent,
                RemainingBudget = orchestration.RemainingBudget,
                WorkerResults = workerResults,
                TransactionIds = allTransactionIds,
                StartedAt = startTime,
                CompletedAt = DateTime.UtcNow
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Orchestration {OrchestrationId} failed", orchestrationId);

            orchestration.Status = "Failed";
            orchestration.ErrorMessage = ex.Message;
            orchestration.CompletedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync(cancellationToken);

            await _tracingService.FailAgentRunAsync(traceId, ex.Message);

            return new OrchestrationResult
            {
                OrchestrationId = orchestrationId,
                Status = "Failed",
                ErrorMessage = ex.Message,
                TotalSpent = orchestration.TotalSpent,
                RemainingBudget = orchestration.RemainingBudget,
                StartedAt = startTime,
                CompletedAt = DateTime.UtcNow
            };
        }
    }

    /// <inheritdoc/>
    public async Task<OrchestrationStatusResponse?> GetOrchestrationAsync(
        string orchestrationId,
        CancellationToken cancellationToken = default)
    {
        var orchestration = await _dbContext.Orchestrations
            .Include(o => o.WorkerExecutions)
            .FirstOrDefaultAsync(o => o.Id == orchestrationId, cancellationToken);

        if (orchestration == null)
            return null;

        return MapToStatusResponse(orchestration);
    }

    /// <inheritdoc/>
    public async Task<bool> CancelOrchestrationAsync(
        string orchestrationId,
        CancellationToken cancellationToken = default)
    {
        var orchestration = await _dbContext.Orchestrations
            .FirstOrDefaultAsync(o => o.Id == orchestrationId, cancellationToken);

        if (orchestration == null || orchestration.Status == "Completed" || orchestration.Status == "Failed")
            return false;

        orchestration.Status = "Cancelled";
        orchestration.CompletedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Orchestration {OrchestrationId} cancelled", orchestrationId);
        return true;
    }

    /// <inheritdoc/>
    public async Task<List<OrchestrationStatusResponse>> ListOrchestrationsAsync(
        Guid? organizationId = null,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Orchestrations
            .Include(o => o.WorkerExecutions)
            .AsQueryable();

        if (organizationId.HasValue)
        {
            query = query.Where(o => o.OrganizationId == organizationId);
        }

        var orchestrations = await query
            .OrderByDescending(o => o.CreatedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return orchestrations.Select(MapToStatusResponse).ToList();
    }

    /// <summary>
    /// Use the coordinator LLM to decompose the task into subtasks
    /// </summary>
    private async Task<TaskDecompositionPlan?> DecomposeTaskAsync(
        string task,
        decimal budget,
        CancellationToken cancellationToken)
    {
        if (_coordinatorKernel == null)
        {
            // Fallback: simple single-task plan
            _logger.LogWarning("No AI available - using simple decomposition");
            return new TaskDecompositionPlan
            {
                Reasoning = "AI not available - executing as single research task",
                Subtasks = new List<SubtaskDefinition>
                {
                    new SubtaskDefinition
                    {
                        Id = 1,
                        Worker = "ResearchAgent",
                        Task = task,
                        Budget = budget * 0.9m,
                        DependsOn = new List<int>()
                    }
                }
            };
        }

        var chatCompletion = _coordinatorKernel.GetRequiredService<IChatCompletionService>();
        var prompt = CoordinatorSystemPrompt.Replace("${BUDGET}", budget.ToString("F2"));

        var chatHistory = new ChatHistory(prompt);
        chatHistory.AddUserMessage($"Decompose this task:\n\n{task}");

        var settings = new OpenAIPromptExecutionSettings
        {
            Temperature = 0.3, // Lower temperature for more consistent JSON
            MaxTokens = 1000
        };

        // Track LLM call
        var llmRunId = await _tracingService.StartLlmCallAsync(
            parentRunId: LangSmithTraceContext.CurrentRunId,
            modelId: _aiOptions.OpenAIModel ?? "gpt-4o",
            messages: new List<(string, string)> { ("system", prompt), ("user", task) },
            temperature: 0.3,
            maxTokens: 1000);

        try
        {
            var response = await chatCompletion.GetChatMessageContentAsync(
                chatHistory, settings, _coordinatorKernel, cancellationToken);

            var content = response.Content ?? "";
            await _tracingService.CompleteLlmCallAsync(llmRunId, content, null, null);

            _logger.LogDebug("Coordinator response: {Response}", content);

            // Parse JSON from response (handle markdown code blocks)
            var jsonContent = ExtractJson(content);
            if (string.IsNullOrEmpty(jsonContent))
            {
                _logger.LogError("Failed to extract JSON from coordinator response");
                return null;
            }

            var plan = JsonSerializer.Deserialize<TaskDecompositionPlan>(jsonContent, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            return plan;
        }
        catch (Exception ex)
        {
            await _tracingService.FailLlmCallAsync(llmRunId, ex.Message);
            _logger.LogError(ex, "Failed to decompose task");
            throw;
        }
    }

    /// <summary>
    /// Execute subtasks in order based on dependencies
    /// </summary>
    private async Task<List<WorkerExecutionResult>> ExecuteSubtasksAsync(
        OrchestrationEntity orchestration,
        TaskDecompositionPlan plan,
        OrchestrationContext context,
        CreateOrchestrationRequest request,
        CancellationToken cancellationToken)
    {
        var results = new List<WorkerExecutionResult>();
        var completedIds = new HashSet<int>();

        // Sort by dependencies (topological sort)
        var pending = new Queue<SubtaskDefinition>(
            plan.Subtasks.OrderBy(s => s.DependsOn.Count));

        var maxIterations = plan.Subtasks.Count * 2; // Prevent infinite loops
        var iterations = 0;

        while (pending.Count > 0 && iterations < maxIterations)
        {
            iterations++;
            var subtask = pending.Dequeue();

            // Check if dependencies are satisfied
            if (!subtask.DependsOn.All(d => completedIds.Contains(d)))
            {
                // Dependencies not met, re-queue
                pending.Enqueue(subtask);
                continue;
            }

            // Apply worker budget limits if specified
            var allocatedBudget = subtask.Budget;
            if (request.WorkerBudgets?.TryGetValue(subtask.Worker, out var workerLimit) == true)
            {
                allocatedBudget = Math.Min(allocatedBudget, workerLimit);
            }

            // Create worker execution record
            var workerExecution = new WorkerExecutionEntity
            {
                OrchestrationId = orchestration.Id,
                WorkerType = subtask.Worker,
                Subtask = subtask.Task,
                AllocatedBudget = allocatedBudget,
                ExecutionOrder = subtask.Id,
                Status = "Running",
                CreatedAt = DateTime.UtcNow,
                StartedAt = DateTime.UtcNow
            };

            _dbContext.WorkerExecutions.Add(workerExecution);
            await _dbContext.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Executing subtask {SubtaskId}: {Worker} - {Task}",
                subtask.Id, subtask.Worker, subtask.Task);

            // Execute worker
            var result = await _workerService.ExecuteWorkerTaskAsync(
                orchestration.Id,
                subtask.Worker,
                subtask.Task,
                allocatedBudget,
                context,
                cancellationToken);

            // Update worker execution record
            workerExecution.Status = result.Status;
            workerExecution.Result = result.Result;
            workerExecution.ErrorMessage = result.ErrorMessage;
            workerExecution.AmountSpent = result.AmountSpent;
            workerExecution.CompletedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync(cancellationToken);

            // Add to context for dependent workers
            context.PreviousResults.Add(result);
            results.Add(result);
            completedIds.Add(subtask.Id);

            // Update orchestration spending
            orchestration.TotalSpent += result.AmountSpent;
            orchestration.RemainingBudget -= result.AmountSpent;
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return results;
    }

    /// <summary>
    /// Aggregate worker results into final output
    /// </summary>
    private string AggregateResults(string originalTask, List<WorkerExecutionResult> workerResults)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("## Orchestration Complete");
        sb.AppendLine();
        sb.AppendLine($"**Original Task:** {originalTask}");
        sb.AppendLine();
        sb.AppendLine("### Worker Results:");
        sb.AppendLine();

        foreach (var result in workerResults)
        {
            sb.AppendLine($"#### {result.WorkerType} ({result.Status})");
            sb.AppendLine($"- **Subtask:** {result.Subtask}");
            sb.AppendLine($"- **Spent:** ${result.AmountSpent:F4} USDC");
            if (result.TransactionIds.Count > 0)
            {
                sb.AppendLine($"- **Transactions:** {string.Join(", ", result.TransactionIds)}");
            }
            sb.AppendLine();
            sb.AppendLine("**Result:**");
            sb.AppendLine(result.Result ?? "No result");
            sb.AppendLine();
        }

        sb.AppendLine("### Summary:");
        sb.AppendLine($"- **Workers Executed:** {workerResults.Count}");
        sb.AppendLine($"- **Successful:** {workerResults.Count(r => r.Status == "Completed")}");
        sb.AppendLine($"- **Failed:** {workerResults.Count(r => r.Status == "Failed")}");
        sb.AppendLine($"- **Total Spent:** ${workerResults.Sum(r => r.AmountSpent):F4} USDC");

        return sb.ToString();
    }

    /// <summary>
    /// Extract JSON from response (handles markdown code blocks)
    /// </summary>
    private string? ExtractJson(string content)
    {
        // Try to extract from markdown code block
        var codeBlockMatch = Regex.Match(content, @"```(?:json)?\s*(\{[\s\S]*?\})\s*```");
        if (codeBlockMatch.Success)
        {
            return codeBlockMatch.Groups[1].Value;
        }

        // Try to find raw JSON object
        var jsonMatch = Regex.Match(content, @"\{[\s\S]*\}");
        if (jsonMatch.Success)
        {
            return jsonMatch.Value;
        }

        return null;
    }

    private OrchestrationStatusResponse MapToStatusResponse(OrchestrationEntity entity)
    {
        var workerResults = entity.WorkerExecutions.Select(w => new WorkerExecutionResult
        {
            WorkerType = w.WorkerType,
            Subtask = w.Subtask,
            Status = w.Status,
            Result = w.Result,
            ErrorMessage = w.ErrorMessage,
            AmountSpent = w.AmountSpent,
            Duration = w.CompletedAt.HasValue && w.StartedAt.HasValue
                ? w.CompletedAt.Value - w.StartedAt.Value
                : null
        }).ToList();

        return new OrchestrationStatusResponse
        {
            Id = entity.Id,
            Status = entity.Status,
            OriginalTask = entity.OriginalTask,
            TotalBudget = entity.TotalBudget,
            RemainingBudget = entity.RemainingBudget,
            TotalSpent = entity.TotalSpent,
            WorkerCount = entity.WorkerExecutions.Count,
            CompletedWorkers = entity.WorkerExecutions.Count(w => w.Status == "Completed"),
            CreatedAt = entity.CreatedAt,
            StartedAt = entity.StartedAt,
            CompletedAt = entity.CompletedAt,
            Result = entity.Status == "Completed" || entity.Status == "Failed"
                ? new OrchestrationResult
                {
                    OrchestrationId = entity.Id,
                    Status = entity.Status,
                    Result = entity.Result,
                    ErrorMessage = entity.ErrorMessage,
                    TotalSpent = entity.TotalSpent,
                    RemainingBudget = entity.RemainingBudget,
                    WorkerResults = workerResults,
                    StartedAt = entity.StartedAt ?? entity.CreatedAt,
                    CompletedAt = entity.CompletedAt
                }
                : null
        };
    }
}
