using System.Net.Http.Json;
using System.Text.Json;
using AgenticCommerce.Core.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AgenticCommerce.Infrastructure.Observability;

/// <summary>
/// Implementation of LangSmith tracing for agent observability.
/// Uses LangSmith REST API to create and update runs.
/// </summary>
public class LangSmithTracingService : ILangSmithTracingService
{
    private readonly HttpClient _httpClient;
    private readonly LangSmithOptions _options;
    private readonly ILogger<LangSmithTracingService> _logger;
    private readonly Random _random = new();
    private static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(5);

    public bool IsEnabled => _options.Enabled && !string.IsNullOrEmpty(_options.ApiKey);

    public LangSmithTracingService(
        IOptions<LangSmithOptions> options,
        ILogger<LangSmithTracingService> logger,
        IHttpClientFactory httpClientFactory)
    {
        _options = options.Value;
        _logger = logger;
        _httpClient = httpClientFactory.CreateClient("LangSmith");

        if (IsEnabled)
        {
            _httpClient.BaseAddress = new Uri(_options.Endpoint);
            _httpClient.DefaultRequestHeaders.Add("x-api-key", _options.ApiKey);

            // Add agent headers if agent ID is configured
            if (!string.IsNullOrEmpty(_options.AgentId))
            {
                _httpClient.DefaultRequestHeaders.Add("x-langsmith-agent-id", _options.AgentId);
                _httpClient.DefaultRequestHeaders.Add("x-langsmith-environment", _options.AgentEnvironment);
            }

            _logger.LogInformation(
                "LangSmith tracing enabled for project: {Project}, agent: {AgentId}, endpoint: {Endpoint}",
                _options.ProjectName, _options.AgentId ?? "none", _options.Endpoint);
        }
        else if (_options.Enabled && string.IsNullOrEmpty(_options.ApiKey))
        {
            _logger.LogWarning(
                "LangSmith tracing is configured but missing API key. " +
                "Set LangSmith:ApiKey in appsettings or user secrets to enable tracing.");
        }
        else
        {
            _logger.LogInformation("LangSmith tracing is disabled");
        }
    }

    private bool ShouldSample()
    {
        return _random.NextDouble() <= _options.SamplingRate;
    }

    public async Task<Guid> StartAgentRunAsync(
        string agentId,
        string agentName,
        string task,
        Dictionary<string, object>? metadata = null)
    {
        var runId = Guid.NewGuid();

        if (!IsEnabled || !ShouldSample())
        {
            return runId;
        }

        try
        {

            var inputs = new Dictionary<string, object>
            {
                ["task"] = task,
                ["agent_id"] = agentId,
                ["agent_name"] = agentName
            };

            if (metadata != null)
            {
                foreach (var kvp in metadata)
                    inputs[$"metadata_{kvp.Key}"] = kvp.Value;
            }

            // Build request with optional agent address
            object? address = null;
            if (!string.IsNullOrEmpty(_options.AgentId))
            {
                address = new
                {
                    agent_id = _options.AgentId,
                    environment = _options.AgentEnvironment
                };
            }

            var request = new
            {
                id = runId.ToString(),
                name = $"Agent: {agentName}",
                run_type = "chain",
                inputs = inputs,
                start_time = DateTimeOffset.UtcNow.ToString("o"),
                session_name = _options.ProjectName,
                extra = new
                {
                    metadata = new { source = "AgenticCommerce", agent_id = agentId },
                    address = address
                }
            };

            using var cts = new CancellationTokenSource(ApiTimeout);
            var response = await _httpClient.PostAsJsonAsync("/api/v1/runs", request, cts.Token);

            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogWarning("LangSmith API returned {StatusCode}: {Error}", response.StatusCode, errorContent);
            }
            else
            {
                _logger.LogDebug("LangSmith trace created: {RunId}", runId);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("LangSmith API call timed out for agent run {RunId}", runId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to create agent run trace {RunId}", runId);
        }

        return runId;
    }

    public async Task CompleteAgentRunAsync(
        Guid runId,
        string result,
        List<string>? transactionIds = null,
        decimal? amountSpent = null)
    {
        if (!IsEnabled) return;

        try
        {
            var outputs = new Dictionary<string, object>
            {
                ["result"] = result,
                ["status"] = "success"
            };

            if (transactionIds?.Any() == true)
                outputs["transaction_ids"] = transactionIds;
            if (amountSpent.HasValue)
                outputs["amount_spent_usdc"] = amountSpent.Value;

            // Include any recorded payments from context
            var payments = LangSmithTraceContext.Payments;
            if (payments.Any())
            {
                outputs["payments"] = payments.Select(p => new
                {
                    transaction_hash = p.TransactionHash,
                    amount_usdc = p.AmountUsdc,
                    network = p.Network,
                    recipient = p.Recipient,
                    timestamp = p.Timestamp.ToString("o")
                }).ToList();
                outputs["total_payments_usdc"] = payments.Sum(p => p.AmountUsdc);
            }

            var request = new
            {
                outputs = outputs,
                end_time = DateTimeOffset.UtcNow.ToString("o")
            };

            using var cts = new CancellationTokenSource(ApiTimeout);
            var response = await _httpClient.PatchAsJsonAsync($"/api/v1/runs/{runId}", request, cts.Token);
            response.EnsureSuccessStatusCode();

            _logger.LogDebug("Completed agent run trace {RunId}", runId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to complete agent run trace {RunId}", runId);
        }
    }

    public async Task FailAgentRunAsync(Guid runId, string error)
    {
        if (!IsEnabled) return;

        try
        {
            var request = new
            {
                outputs = new Dictionary<string, object>
                {
                    ["status"] = "error",
                    ["error"] = error
                },
                error = error,
                end_time = DateTimeOffset.UtcNow.ToString("o")
            };

            using var cts = new CancellationTokenSource(ApiTimeout);
            var response = await _httpClient.PatchAsJsonAsync($"/api/v1/runs/{runId}", request, cts.Token);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record agent run failure {RunId}", runId);
        }
    }

    public async Task<Guid> StartLlmCallAsync(
        Guid? parentRunId,
        string modelId,
        IEnumerable<(string role, string content)> messages,
        double? temperature = null,
        int? maxTokens = null)
    {
        var runId = Guid.NewGuid();

        if (!IsEnabled) return runId;

        try
        {
            var inputs = new Dictionary<string, object>
            {
                ["model"] = modelId,
                ["messages"] = messages.Select(m => new { role = m.role, content = m.content }).ToList()
            };

            if (temperature.HasValue)
                inputs["temperature"] = temperature.Value;
            if (maxTokens.HasValue)
                inputs["max_tokens"] = maxTokens.Value;

            var request = new
            {
                id = runId.ToString(),
                name = $"LLM: {modelId}",
                run_type = "llm",
                parent_run_id = (parentRunId ?? LangSmithTraceContext.CurrentRunId)?.ToString(),
                inputs = inputs,
                start_time = DateTimeOffset.UtcNow.ToString("o"),
                session_name = _options.ProjectName,
                extra = new { metadata = new { provider = "openai", model = modelId } }
            };

            using var cts = new CancellationTokenSource(ApiTimeout);
            var response = await _httpClient.PostAsJsonAsync("/api/v1/runs", request, cts.Token);
            response.EnsureSuccessStatusCode();

            _logger.LogDebug("Started LLM call trace {RunId} for {Model}", runId, modelId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to create LLM call trace");
        }

        return runId;
    }

    public async Task CompleteLlmCallAsync(
        Guid runId,
        string response,
        int? inputTokens = null,
        int? outputTokens = null)
    {
        if (!IsEnabled) return;

        try
        {
            var outputs = new Dictionary<string, object>
            {
                ["response"] = response
            };

            if (_options.TrackTokenUsage)
            {
                if (inputTokens.HasValue)
                    outputs["input_tokens"] = inputTokens.Value;
                if (outputTokens.HasValue)
                    outputs["output_tokens"] = outputTokens.Value;
                if (inputTokens.HasValue && outputTokens.HasValue)
                    outputs["total_tokens"] = inputTokens.Value + outputTokens.Value;
            }

            var request = new
            {
                outputs = outputs,
                end_time = DateTimeOffset.UtcNow.ToString("o")
            };

            using var cts = new CancellationTokenSource(ApiTimeout);
            var httpResponse = await _httpClient.PatchAsJsonAsync($"/api/v1/runs/{runId}", request, cts.Token);
            httpResponse.EnsureSuccessStatusCode();

            _logger.LogDebug("Completed LLM call trace {RunId}", runId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to complete LLM call trace {RunId}", runId);
        }
    }

    public async Task FailLlmCallAsync(Guid runId, string error)
    {
        if (!IsEnabled) return;

        try
        {
            var request = new
            {
                error = error,
                outputs = new Dictionary<string, object> { ["error"] = error },
                end_time = DateTimeOffset.UtcNow.ToString("o")
            };

            using var cts = new CancellationTokenSource(ApiTimeout);
            var response = await _httpClient.PatchAsJsonAsync($"/api/v1/runs/{runId}", request, cts.Token);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record LLM call failure {RunId}", runId);
        }
    }

    public async Task<Guid> StartFunctionCallAsync(
        Guid? parentRunId,
        string pluginName,
        string functionName,
        Dictionary<string, object?> arguments,
        bool isAutoInvoked = false)
    {
        var runId = Guid.NewGuid();

        if (!IsEnabled || !_options.TrackFunctionCalls) return runId;

        try
        {
            var request = new
            {
                id = runId.ToString(),
                name = $"{pluginName}.{functionName}",
                run_type = "tool",
                parent_run_id = (parentRunId ?? LangSmithTraceContext.CurrentRunId)?.ToString(),
                inputs = new Dictionary<string, object>
                {
                    ["plugin"] = pluginName,
                    ["function"] = functionName,
                    ["arguments"] = arguments,
                    ["auto_invoked"] = isAutoInvoked
                },
                start_time = DateTimeOffset.UtcNow.ToString("o"),
                session_name = _options.ProjectName,
                extra = new { metadata = new { plugin = pluginName, auto_invoked = isAutoInvoked } }
            };

            using var cts = new CancellationTokenSource(ApiTimeout);
            var response = await _httpClient.PostAsJsonAsync("/api/v1/runs", request, cts.Token);
            response.EnsureSuccessStatusCode();

            _logger.LogDebug("Started function call trace {RunId} for {Plugin}.{Function}",
                runId, pluginName, functionName);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to create function call trace");
        }

        return runId;
    }

    public async Task CompleteFunctionCallAsync(Guid runId, object? result)
    {
        if (!IsEnabled) return;

        try
        {
            var resultStr = result switch
            {
                null => "null",
                string s => s,
                _ => JsonSerializer.Serialize(result)
            };

            var request = new
            {
                outputs = new Dictionary<string, object>
                {
                    ["result"] = resultStr
                },
                end_time = DateTimeOffset.UtcNow.ToString("o")
            };

            using var cts = new CancellationTokenSource(ApiTimeout);
            var response = await _httpClient.PatchAsJsonAsync($"/api/v1/runs/{runId}", request, cts.Token);
            response.EnsureSuccessStatusCode();

            _logger.LogDebug("Completed function call trace {RunId}", runId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to complete function call trace {RunId}", runId);
        }
    }

    public async Task FailFunctionCallAsync(Guid runId, string error)
    {
        if (!IsEnabled) return;

        try
        {
            var request = new
            {
                error = error,
                outputs = new Dictionary<string, object> { ["error"] = error },
                end_time = DateTimeOffset.UtcNow.ToString("o")
            };

            using var cts = new CancellationTokenSource(ApiTimeout);
            var response = await _httpClient.PatchAsJsonAsync($"/api/v1/runs/{runId}", request, cts.Token);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record function call failure {RunId}", runId);
        }
    }

    public async Task RecordPaymentAsync(
        Guid? parentRunId,
        string transactionHash,
        decimal amountUsdc,
        string network,
        string recipient)
    {
        if (!IsEnabled || !_options.TrackX402Payments) return;

        // Store in context for aggregation at run completion
        LangSmithTraceContext.Payments.Add(new PaymentTraceInfo(
            transactionHash, amountUsdc, network, recipient, DateTimeOffset.UtcNow));

        try
        {
            // Also create a child run for the payment
            var runId = Guid.NewGuid();

            var createRequest = new
            {
                id = runId.ToString(),
                name = $"x402 Payment: ${amountUsdc:F4} USDC",
                run_type = "tool",
                parent_run_id = (parentRunId ?? LangSmithTraceContext.CurrentRunId)?.ToString(),
                inputs = new Dictionary<string, object>
                {
                    ["amount_usdc"] = amountUsdc,
                    ["network"] = network,
                    ["recipient"] = recipient
                },
                start_time = DateTimeOffset.UtcNow.ToString("o"),
                session_name = _options.ProjectName,
                extra = new { metadata = new { payment_type = "x402", network = network } }
            };

            using var cts1 = new CancellationTokenSource(ApiTimeout);
            var response1 = await _httpClient.PostAsJsonAsync("/api/v1/runs", createRequest, cts1.Token);
            response1.EnsureSuccessStatusCode();

            var updateRequest = new
            {
                outputs = new Dictionary<string, object>
                {
                    ["transaction_hash"] = transactionHash,
                    ["status"] = "completed"
                },
                end_time = DateTimeOffset.UtcNow.ToString("o")
            };

            using var cts2 = new CancellationTokenSource(ApiTimeout);
            var response2 = await _httpClient.PatchAsJsonAsync($"/api/v1/runs/{runId}", updateRequest, cts2.Token);
            response2.EnsureSuccessStatusCode();

            _logger.LogDebug("Recorded payment trace: ${Amount} USDC, TX: {TxHash}",
                amountUsdc, transactionHash[..Math.Min(16, transactionHash.Length)]);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record payment trace");
        }
    }

    public async Task SubmitFeedbackAsync(
        Guid runId,
        string key,
        double score,
        string? comment = null)
    {
        if (!IsEnabled) return;

        try
        {
            var request = new
            {
                run_id = runId.ToString(),
                key = key,
                score = score,
                comment = comment
            };

            using var cts = new CancellationTokenSource(ApiTimeout);
            var response = await _httpClient.PostAsJsonAsync("/api/v1/feedback", request, cts.Token);
            response.EnsureSuccessStatusCode();

            _logger.LogDebug("Submitted feedback for run {RunId}: {Key}={Score}", runId, key, score);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to submit feedback for run {RunId}", runId);
        }
    }
}
