using AgenticCommerce.Core.Interfaces;
using AgenticCommerce.Core.Models;
using AgenticCommerce.Infrastructure.Data;
using AgenticCommerce.Infrastructure.Observability;
using AgenticCommerce.Infrastructure.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using System.Text.Json;
using System.Text.RegularExpressions;

#pragma warning disable SKEXP0001 // IAutoFunctionInvocationFilter is for evaluation purposes

namespace AgenticCommerce.Infrastructure.Agents;

/// <summary>
/// Service for executing specialized worker agents within multi-agent orchestrations
/// </summary>
public class WorkerAgentService : IWorkerAgentService
{
    private readonly IArcClient _arcClient;
    private readonly ILogger<WorkerAgentService> _logger;
    private readonly AIOptions _aiOptions;
    private readonly ILoggerFactory _loggerFactory;
    private readonly X402Client _x402Client;
    private readonly ILangSmithTracingService _tracingService;
    private readonly string _baseUrl;
    private readonly AgenticCommerceDbContext _dbContext;

    /// <summary>
    /// Worker agent configurations with their specific capabilities
    /// </summary>
    private static readonly Dictionary<string, WorkerAgentConfig> WorkerConfigs = new()
    {
        ["ResearchAgent"] = new WorkerAgentConfig
        {
            Type = "Research",
            Name = "ResearchAgent",
            SystemPrompt = @"You are a Research Agent specialized in finding information, comparing services, and analyzing data.

YOUR CAPABILITIES:
- Research AI/LLM API providers and their pricing
- Research image generation services
- Compare service options based on requirements
- Calculate cost estimates for usage patterns
- Access results from previous workers in this orchestration

YOUR TOOLS:
- Research.ResearchAIProviders: Get current AI API pricing
- Research.ResearchImageProviders: Get image generation pricing
- Research.CompareServices: Compare two service options
- Research.CalculateCosts: Calculate usage cost estimates
- Research.GetPreviousResults: See what previous workers found
- Research.GetOrchestrationContext: See overall orchestration status

RULES:
- Focus on gathering accurate information
- Provide structured, actionable findings
- Consider the orchestration's budget constraints
- Reference previous worker results when relevant",
            EnabledPlugins = new List<string> { "Research" }
        },
        ["PaymentAgent"] = new WorkerAgentConfig
        {
            Type = "Payment",
            Name = "PaymentAgent",
            SystemPrompt = @"You are a Payment Agent specialized in budget management and executing USDC payments.

YOUR CAPABILITIES:
- Check wallet balance
- Verify budget constraints
- Execute USDC payments to recipients
- Track spending within allocated budget

YOUR TOOLS:
- Payment.CheckBalance: Check current USDC wallet balance
- Payment.CheckBudget: Check your allocated budget status
- Payment.CheckAmount: Verify if an amount is within budget
- Payment.ExecutePurchase: Execute a USDC payment

BUDGET RULES:
- You have a LIMITED allocated budget - check it before spending
- NEVER exceed your allocated budget
- Verify amounts before executing payments
- Report remaining budget after each transaction

IMPORTANT:
- Always verify the recipient address is valid
- Double-check amounts before executing
- Provide clear confirmation of transactions",
            EnabledPlugins = new List<string> { "Payment" }
        },
        ["HttpAgent"] = new WorkerAgentConfig
        {
            Type = "Http",
            Name = "HttpAgent",
            SystemPrompt = @"You are an HTTP Agent specialized in making API calls with automatic x402 payment handling.

YOUR CAPABILITIES:
- Make HTTP GET requests to APIs
- Automatically handle x402 payment requirements
- Budget-constrained API access
- Track spending on paid APIs

YOUR TOOLS:
- Http.CheckBudget: Check your remaining HTTP budget
- Http.GetWithAutoPay: Make HTTP request with automatic payment
  * Provide endpoint and max budget for the call
  * System automatically handles 402 Payment Required
  * Signs EIP-3009 authorization and retries if needed

BUDGET RULES:
- You have a LIMITED allocated budget for API calls
- Each GetWithAutoPay call deducts from your budget
- Set appropriate maxBudgetUsdc for each call
- Monitor remaining budget

IMPORTANT:
- Use appropriate budget limits for each call
- Report API responses clearly
- Note any payments made in your response",
            EnabledPlugins = new List<string> { "Http" }
        },
        ["AnalysisAgent"] = new WorkerAgentConfig
        {
            Type = "Analysis",
            Name = "AnalysisAgent",
            SystemPrompt = @"You are an Analysis Agent specialized in processing data, synthesizing findings, and generating reports.

YOUR CAPABILITIES:
- Analyze data from previous workers
- Compare and contrast options
- Generate summaries and recommendations
- Calculate costs and projections

YOUR TOOLS:
- Research.GetPreviousResults: Access results from previous workers
- Research.GetOrchestrationContext: See overall orchestration status
- Research.CompareServices: Compare service options
- Research.CalculateCosts: Calculate cost projections

YOUR ROLE:
- Synthesize findings from other workers
- Provide clear recommendations
- Generate actionable insights
- Support decision-making for the coordinator

IMPORTANT:
- Base analysis on actual data from previous workers
- Be objective and thorough
- Highlight key findings and trade-offs
- Support conclusions with evidence",
            EnabledPlugins = new List<string> { "Research" }
        }
    };

    public WorkerAgentService(
        IArcClient arcClient,
        ILogger<WorkerAgentService> logger,
        IOptions<AIOptions> aiOptions,
        ILoggerFactory loggerFactory,
        X402Client x402Client,
        ILangSmithTracingService tracingService,
        IConfiguration configuration,
        AgenticCommerceDbContext dbContext)
    {
        _arcClient = arcClient;
        _logger = logger;
        _aiOptions = aiOptions.Value;
        _loggerFactory = loggerFactory;
        _x402Client = x402Client;
        _tracingService = tracingService;
        _dbContext = dbContext;

        // Determine base URL
        _baseUrl = configuration["BaseUrl"] ?? "https://localhost:7098";
        var env = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        if (env != "Development" && _baseUrl.Contains("localhost"))
        {
            _baseUrl = "https://api.agentrails.io";
        }
    }

    /// <inheritdoc/>
    public Dictionary<string, WorkerAgentConfig> GetAvailableWorkers()
    {
        return new Dictionary<string, WorkerAgentConfig>(WorkerConfigs);
    }

    /// <inheritdoc/>
    public async Task<WorkerExecutionResult> ExecuteWorkerTaskAsync(
        string orchestrationId,
        string workerType,
        string subtask,
        decimal allocatedBudget,
        OrchestrationContext context,
        CancellationToken cancellationToken = default)
    {
        if (!WorkerConfigs.TryGetValue(workerType, out var config))
        {
            return new WorkerExecutionResult
            {
                WorkerType = workerType,
                Subtask = subtask,
                Status = "Failed",
                ErrorMessage = $"Unknown worker type: {workerType}"
            };
        }

        var startTime = DateTime.UtcNow;
        var workerExecutionId = $"{orchestrationId}_{workerType}_{Guid.NewGuid():N}".Substring(0, 50);

        _logger.LogInformation(
            "Starting worker {WorkerType} for orchestration {OrchestrationId} with budget ${Budget}",
            workerType, orchestrationId, allocatedBudget);

        // Start LangSmith trace for this worker
        var traceId = await _tracingService.StartAgentRunAsync(
            agentId: workerExecutionId,
            agentName: config.Name,
            task: subtask,
            metadata: new Dictionary<string, object>
            {
                ["orchestration_id"] = orchestrationId,
                ["worker_type"] = workerType,
                ["allocated_budget"] = allocatedBudget,
                ["parent_trace_id"] = context.ParentTraceId.ToString()
            });

        using var traceScope = LangSmithTraceContext.BeginScope(traceId, workerExecutionId);

        try
        {
            // Check if AI is available
            if (string.IsNullOrEmpty(_aiOptions.OpenAIApiKey))
            {
                _logger.LogWarning("No OpenAI API key - worker {WorkerType} running in simulation mode", workerType);
                return SimulateWorkerExecution(workerType, subtask, allocatedBudget, startTime);
            }

            // Build worker-specific kernel
            var kernel = BuildWorkerKernel(config, allocatedBudget, context);

            // Execute with AI
            var (result, amountSpent, transactionIds) = await ExecuteWorkerWithAIAsync(
                kernel, config, subtask, allocatedBudget, context, cancellationToken);

            // Complete trace
            await _tracingService.CompleteAgentRunAsync(traceId, result, transactionIds, amountSpent);

            _logger.LogInformation(
                "Worker {WorkerType} completed. Spent ${AmountSpent}, Transactions: {TxCount}",
                workerType, amountSpent, transactionIds.Count);

            return new WorkerExecutionResult
            {
                WorkerType = workerType,
                Subtask = subtask,
                Status = "Completed",
                Result = result,
                AmountSpent = amountSpent,
                TransactionIds = transactionIds,
                Duration = DateTime.UtcNow - startTime
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Worker {WorkerType} failed for orchestration {OrchestrationId}",
                workerType, orchestrationId);

            await _tracingService.FailAgentRunAsync(traceId, ex.Message);

            return new WorkerExecutionResult
            {
                WorkerType = workerType,
                Subtask = subtask,
                Status = "Failed",
                ErrorMessage = ex.Message,
                Duration = DateTime.UtcNow - startTime
            };
        }
    }

    private Kernel BuildWorkerKernel(
        WorkerAgentConfig config,
        decimal budgetLimit,
        OrchestrationContext context)
    {
        var builder = Kernel.CreateBuilder();

        builder.AddOpenAIChatCompletion(
            modelId: _aiOptions.OpenAIModel!,
            apiKey: _aiOptions.OpenAIApiKey!);

        // Add only the plugins this worker is allowed to use
        foreach (var pluginName in config.EnabledPlugins)
        {
            switch (pluginName)
            {
                case "Payment":
                    builder.Plugins.AddFromObject(
                        new BudgetConstrainedPaymentPlugin(
                            _arcClient,
                            budgetLimit,
                            context,
                            _loggerFactory),
                        "Payment");
                    break;

                case "Research":
                    builder.Plugins.AddFromObject(
                        new WorkerResearchPlugin(context),
                        "Research");
                    break;

                case "Http":
                    builder.Plugins.AddFromObject(
                        new BudgetConstrainedHttpPlugin(
                            _x402Client,
                            budgetLimit,
                            _baseUrl,
                            context,
                            _tracingService,
                            _loggerFactory),
                        "Http");
                    break;
            }
        }

        return builder.Build();
    }

    private async Task<(string Result, decimal AmountSpent, List<string> TransactionIds)> ExecuteWorkerWithAIAsync(
        Kernel kernel,
        WorkerAgentConfig config,
        string subtask,
        decimal allocatedBudget,
        OrchestrationContext context,
        CancellationToken cancellationToken)
    {
        var chatCompletion = kernel.GetRequiredService<IChatCompletionService>();

        // Build context-aware system prompt
        var systemPrompt = BuildWorkerSystemPrompt(config, allocatedBudget, context);

        var chatHistory = new ChatHistory(systemPrompt);
        chatHistory.AddUserMessage(subtask);

        var executionSettings = new OpenAIPromptExecutionSettings
        {
            ToolCallBehavior = ToolCallBehavior.AutoInvokeKernelFunctions,
            Temperature = 0.7,
            MaxTokens = 2000
        };

        _logger.LogInformation("Worker {WorkerType} executing with AI: {Subtask}",
            config.Type, subtask.Length > 100 ? subtask.Substring(0, 100) + "..." : subtask);

        // Track LLM call
        var messages = chatHistory.Select(m => (m.Role.ToString(), m.Content ?? "")).ToList();
        var llmRunId = await _tracingService.StartLlmCallAsync(
            parentRunId: LangSmithTraceContext.CurrentRunId,
            modelId: _aiOptions.OpenAIModel ?? "gpt-4o",
            messages: messages,
            temperature: 0.7,
            maxTokens: 2000);

        ChatMessageContent response;
        try
        {
            response = await chatCompletion.GetChatMessageContentAsync(
                chatHistory,
                executionSettings,
                kernel,
                cancellationToken);

            var responseContent = response.Content ?? "No response generated";

            // Extract token usage
            int? inputTokens = null;
            int? outputTokens = null;
            if (response.Metadata?.TryGetValue("Usage", out var usageObj) == true && usageObj != null)
            {
                var usageJson = JsonSerializer.Serialize(usageObj);
                using var doc = JsonDocument.Parse(usageJson);
                if (doc.RootElement.TryGetProperty("PromptTokens", out var promptTokens))
                    inputTokens = promptTokens.GetInt32();
                if (doc.RootElement.TryGetProperty("CompletionTokens", out var completionTokens))
                    outputTokens = completionTokens.GetInt32();
            }

            await _tracingService.CompleteLlmCallAsync(llmRunId, responseContent, inputTokens, outputTokens);
        }
        catch (Exception ex)
        {
            await _tracingService.FailLlmCallAsync(llmRunId, ex.Message);
            throw;
        }

        var result = response.Content ?? "No response generated";

        // Extract spending information from result
        var amountSpent = context.GetTotalSpent();
        var transactionIds = context.GetTransactionIds();

        return (result, amountSpent, transactionIds);
    }

    private string BuildWorkerSystemPrompt(
        WorkerAgentConfig config,
        decimal allocatedBudget,
        OrchestrationContext context)
    {
        var previousResultsSummary = context.PreviousResults.Count > 0
            ? string.Join("\n", context.PreviousResults.Select(r =>
                $"- {r.WorkerType}: {(r.Result?.Length > 100 ? r.Result.Substring(0, 100) + "..." : r.Result)}"))
            : "None yet";

        return $@"{config.SystemPrompt}

ORCHESTRATION CONTEXT:
- Original Task: {context.OriginalTask}
- Your Allocated Budget: ${allocatedBudget:F2} USDC
- Orchestration Budget Remaining: ${context.TotalBudgetRemaining:F2} USDC
- Previous Workers Completed: {context.PreviousResults.Count}

PREVIOUS WORKER RESULTS:
{previousResultsSummary}

BUDGET ENFORCEMENT:
- You have ${allocatedBudget:F2} allocated for this subtask
- Do NOT exceed your allocated budget
- Track spending and report remaining budget

Execute your assigned subtask efficiently and report your findings clearly.";
    }

    private WorkerExecutionResult SimulateWorkerExecution(
        string workerType,
        string subtask,
        decimal allocatedBudget,
        DateTime startTime)
    {
        return new WorkerExecutionResult
        {
            WorkerType = workerType,
            Subtask = subtask,
            Status = "Completed",
            Result = $@"[SIMULATION MODE - No AI API key]

Worker: {workerType}
Subtask: {subtask}
Budget: ${allocatedBudget:F2}

Simulated execution completed. Configure OpenAI API key for real AI execution.",
            AmountSpent = 0m,
            TransactionIds = new List<string>(),
            Duration = DateTime.UtcNow - startTime
        };
    }
}
