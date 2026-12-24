using AgenticCommerce.Core.Interfaces;
using AgenticCommerce.Core.Models;
using AgenticCommerce.Infrastructure.Observability;
using AgenticCommerce.Infrastructure.Payments;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel;
using System.ComponentModel;

namespace AgenticCommerce.Infrastructure.Agents;

/// <summary>
/// Payment plugin wrapper that enforces a budget limit for worker agents
/// </summary>
public class BudgetConstrainedPaymentPlugin
{
    private readonly IArcClient _arcClient;
    private readonly decimal _budgetLimit;
    private decimal _spent;
    private readonly ILogger _logger;
    private readonly OrchestrationContext _context;
    private readonly object _lock = new();

    public BudgetConstrainedPaymentPlugin(
        IArcClient arcClient,
        decimal budgetLimit,
        OrchestrationContext context,
        ILoggerFactory loggerFactory)
    {
        _arcClient = arcClient;
        _budgetLimit = budgetLimit;
        _spent = 0m;
        _context = context;
        _logger = loggerFactory.CreateLogger<BudgetConstrainedPaymentPlugin>();
    }

    /// <summary>
    /// Remaining budget for this worker
    /// </summary>
    public decimal RemainingBudget
    {
        get
        {
            lock (_lock)
            {
                return _budgetLimit - _spent;
            }
        }
    }

    /// <summary>
    /// Total spent by this worker
    /// </summary>
    public decimal TotalSpent
    {
        get
        {
            lock (_lock)
            {
                return _spent;
            }
        }
    }

    [KernelFunction, Description("Check the current USDC balance in the wallet")]
    public async Task<string> CheckBalance()
    {
        var balance = await _arcClient.GetBalanceAsync();
        return $"Current wallet balance: {balance:F2} USDC. Worker allocated budget: {_budgetLimit:F2} USDC. Remaining: {RemainingBudget:F2} USDC.";
    }

    [KernelFunction, Description("Get the wallet address for receiving payments")]
    public string GetWalletAddress()
    {
        var address = _arcClient.GetAddress();
        return $"Wallet address: {address}";
    }

    [KernelFunction, Description("Check remaining budget for this worker")]
    public string CheckBudget()
    {
        return $"Worker budget - Allocated: ${_budgetLimit:F2}, Spent: ${TotalSpent:F2}, Remaining: ${RemainingBudget:F2}";
    }

    [KernelFunction, Description("Check if a specific amount is within the worker's allocated budget")]
    public string CheckAmount(
        [Description("Amount in USDC to check")] decimal amount)
    {
        if (amount <= RemainingBudget)
        {
            return $"Amount ${amount:F2} is within budget (${RemainingBudget:F2} remaining)";
        }
        return $"DENIED: Amount ${amount:F2} exceeds remaining budget (${RemainingBudget:F2} available)";
    }

    [KernelFunction, Description("Execute a USDC payment to a recipient address within allocated budget")]
    public async Task<string> ExecutePurchase(
        [Description("Recipient wallet address")] string recipientAddress,
        [Description("Amount in USDC")] decimal amount,
        [Description("Description of the purchase")] string description)
    {
        // Check budget before executing
        if (amount > RemainingBudget)
        {
            _logger.LogWarning(
                "Worker payment DENIED: Amount ${Amount} exceeds remaining budget ${Remaining}",
                amount, RemainingBudget);
            return $"DENIED: Amount ${amount:F2} exceeds remaining worker budget ${RemainingBudget:F2}. Request a smaller amount or notify coordinator.";
        }

        try
        {
            _logger.LogInformation(
                "Worker executing purchase: {Amount} USDC to {Recipient} - {Description}",
                amount, recipientAddress, description);

            // Execute the transaction
            var txId = await _arcClient.SendUsdcAsync(recipientAddress, amount);

            // Update spent tracking (thread-safe)
            lock (_lock)
            {
                _spent += amount;
            }

            // Record in orchestration context
            _context.RecordSpending(amount);
            _context.AddTransactionId(txId);

            _logger.LogInformation(
                "Worker purchase successful: {TxId}, Amount: {Amount}, Remaining: {Remaining}",
                txId, amount, RemainingBudget);

            return $"Purchase successful! Transaction ID: {txId}. Amount: {amount:F2} USDC sent to {recipientAddress}. Remaining budget: {RemainingBudget:F2} USDC.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Worker purchase failed");
            return $"Purchase failed: {ex.Message}";
        }
    }
}

/// <summary>
/// HTTP plugin wrapper that enforces a budget limit for x402 payments
/// </summary>
public class BudgetConstrainedHttpPlugin
{
    private readonly X402Client _x402Client;
    private readonly decimal _budgetLimit;
    private decimal _spent;
    private readonly ILogger _logger;
    private readonly string _baseUrl;
    private readonly ILangSmithTracingService _tracingService;
    private readonly OrchestrationContext _context;
    private readonly object _lock = new();

    public BudgetConstrainedHttpPlugin(
        X402Client x402Client,
        decimal budgetLimit,
        string baseUrl,
        OrchestrationContext context,
        ILangSmithTracingService tracingService,
        ILoggerFactory loggerFactory)
    {
        _x402Client = x402Client;
        _budgetLimit = budgetLimit;
        _baseUrl = baseUrl;
        _context = context;
        _tracingService = tracingService;
        _spent = 0m;
        _logger = loggerFactory.CreateLogger<BudgetConstrainedHttpPlugin>();
    }

    /// <summary>
    /// Remaining budget for this worker
    /// </summary>
    public decimal RemainingBudget
    {
        get
        {
            lock (_lock)
            {
                return _budgetLimit - _spent;
            }
        }
    }

    /// <summary>
    /// Total spent by this worker on x402 payments
    /// </summary>
    public decimal TotalSpent
    {
        get
        {
            lock (_lock)
            {
                return _spent;
            }
        }
    }

    [KernelFunction, Description("Check remaining x402 budget for this worker")]
    public string CheckBudget()
    {
        return $"Worker HTTP budget - Allocated: ${_budgetLimit:F2}, Spent: ${TotalSpent:F2}, Remaining: ${RemainingBudget:F2}";
    }

    [KernelFunction, Description("Make HTTP GET request with automatic x402 payment within worker's budget. If the API requires payment (402), it will automatically sign and pay using EIP-3009.")]
    public async Task<string> GetWithAutoPay(
        [Description("API endpoint path (e.g., /api/x402-example/simple) or full URL")] string endpoint,
        [Description("Maximum USDC to spend on this request")] decimal maxBudgetUsdc = 0.10m)
    {
        // Enforce worker budget limit
        var effectiveBudget = Math.Min(maxBudgetUsdc, RemainingBudget);

        if (effectiveBudget <= 0)
        {
            _logger.LogWarning("Worker HTTP budget exhausted: Requested ${Requested}, Remaining ${Remaining}",
                maxBudgetUsdc, RemainingBudget);
            return $"DENIED: Worker HTTP budget exhausted. Spent ${TotalSpent:F2} of ${_budgetLimit:F2} allocated.";
        }

        var url = endpoint.StartsWith("http") ? endpoint : $"{_baseUrl}{endpoint}";

        _logger.LogInformation(
            "Worker x402 request to {Url} with effective budget {Budget} USDC (worker limit: {WorkerLimit})",
            url, effectiveBudget, _budgetLimit);

        var response = await _x402Client.GetWithPaymentAsync<System.Text.Json.JsonElement>(url, effectiveBudget);

        if (response.IsSuccess)
        {
            var result = response.Data.GetRawText();
            if (response.AmountPaidUsdc > 0)
            {
                // Update spent tracking (thread-safe)
                lock (_lock)
                {
                    _spent += response.AmountPaidUsdc;
                }

                // Record in orchestration context
                _context.RecordSpending(response.AmountPaidUsdc);
                if (!string.IsNullOrEmpty(response.TransactionHash))
                {
                    _context.AddTransactionId(response.TransactionHash);
                }

                _logger.LogInformation(
                    "Worker auto-pay successful: {Amount} USDC, TX: {TxHash}, Remaining: {Remaining}",
                    response.AmountPaidUsdc, response.TransactionHash, RemainingBudget);

                // Record payment in LangSmith trace
                await _tracingService.RecordPaymentAsync(
                    parentRunId: LangSmithTraceContext.CurrentRunId,
                    transactionHash: response.TransactionHash ?? "unknown",
                    amountUsdc: response.AmountPaidUsdc,
                    network: "eip155:5042002",
                    recipient: url);

                return $"[PAID {response.AmountPaidUsdc:F4} USDC | TX: {response.TransactionHash} | Remaining: ${RemainingBudget:F2}]\n\n{result}";
            }
            return result;
        }

        _logger.LogWarning("Worker x402 request failed: {Error}", response.Error);
        return $"Request failed: {response.Error}";
    }
}

/// <summary>
/// Research plugin for worker agents (no budget constraints needed)
/// </summary>
public class WorkerResearchPlugin
{
    private readonly OrchestrationContext _context;

    public WorkerResearchPlugin(OrchestrationContext context)
    {
        _context = context;
    }

    [KernelFunction, Description("Research AI/LLM API providers and their current pricing")]
    public string ResearchAIProviders()
    {
        return @"AI/LLM API Providers (January 2026 pricing):

1. OpenAI
   - GPT-4o: $2.50/1M input tokens, $10/1M output tokens
   - GPT-4o-mini: $0.15/1M input tokens, $0.60/1M output tokens
   - Best for: General purpose, reasoning tasks

2. Anthropic Claude
   - Claude 3.5 Sonnet: $3/1M input tokens, $15/1M output tokens
   - Claude 3.5 Haiku: $0.80/1M input tokens, $4/1M output tokens
   - Best for: Long context, analysis, coding

3. Google Gemini
   - Gemini 1.5 Pro: $1.25/1M input tokens, $5/1M output tokens
   - Gemini 1.5 Flash: $0.075/1M input tokens, $0.30/1M output tokens
   - Best for: Multimodal, fast responses

4. Together.ai
   - Various open models: $0.20-$0.80/1M tokens
   - Best for: Cost optimization, experimentation";
    }

    [KernelFunction, Description("Research image generation API providers and pricing")]
    public string ResearchImageProviders()
    {
        return @"Image Generation API Providers (January 2026):

1. OpenAI DALL-E 3
   - Standard (1024x1024): $0.040 per image
   - HD (1024x1792): $0.080 per image

2. Midjourney API
   - Standard plan: $10/month for 200 images
   - Pro plan: $30/month for unlimited relaxed

3. Stability.ai
   - SDXL: $0.002 per image
   - SD 3: $0.035 per image

4. Leonardo.ai
   - Free: 150 tokens/day
   - Apprentice: $12/month unlimited";
    }

    [KernelFunction, Description("Analyze and compare two service options")]
    public string CompareServices(
        string service1Name,
        decimal service1Cost,
        string service2Name,
        decimal service2Cost,
        string requirements)
    {
        var recommendation = service1Cost <= service2Cost ? service1Name : service2Name;
        var savings = Math.Abs(service1Cost - service2Cost);
        var orchestrationBudget = _context.TotalBudgetRemaining;

        return $@"Service Comparison Analysis:

Option 1: {service1Name} - ${service1Cost:F2}
Option 2: {service2Name} - ${service2Cost:F2}

Orchestration Budget Remaining: ${orchestrationBudget:F2}
Requirements: {requirements}

Analysis:
- Both options are {(service1Cost <= orchestrationBudget && service2Cost <= orchestrationBudget ? "within" : "may exceed")} available budget
- Cost difference: ${savings:F2}
- Recommended: {recommendation}

Previous worker results available: {_context.PreviousResults.Count} results";
    }

    [KernelFunction, Description("Calculate cost estimates for API usage")]
    public string CalculateCosts(string serviceType, int estimatedUsage, decimal pricePerUnit)
    {
        var totalCost = estimatedUsage * pricePerUnit;

        return $@"Cost Estimation:

Service Type: {serviceType}
Estimated Usage: {estimatedUsage:N0} units
Price Per Unit: ${pricePerUnit:F6}

Total Estimated Cost: ${totalCost:F2}

Usage Tiers:
- Light: {estimatedUsage * 0.5:N0} units = ${totalCost * 0.5m:F2}
- Medium: {estimatedUsage:N0} units = ${totalCost:F2}
- Heavy: {estimatedUsage * 2:N0} units = ${totalCost * 2:F2}";
    }

    [KernelFunction, Description("Get results from previous workers in this orchestration")]
    public string GetPreviousResults()
    {
        if (_context.PreviousResults.Count == 0)
        {
            return "No previous worker results available yet.";
        }

        var results = _context.PreviousResults
            .Select(r => $"- {r.WorkerType}: {r.Status} - {r.Result?.Substring(0, Math.Min(200, r.Result?.Length ?? 0))}...")
            .ToList();

        return $"Previous worker results:\n{string.Join("\n", results)}";
    }

    [KernelFunction, Description("Get the current orchestration context and shared state")]
    public string GetOrchestrationContext()
    {
        return $@"Orchestration Context:
- Original Task: {_context.OriginalTask}
- Total Budget Remaining: ${_context.TotalBudgetRemaining:F2}
- Total Spent So Far: ${_context.GetTotalSpent():F2}
- Previous Workers Completed: {_context.PreviousResults.Count}
- Transactions So Far: {_context.GetTransactionIds().Count}";
    }
}
