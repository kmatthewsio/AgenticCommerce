using AgenticCommerce.Core.Interfaces;
using Microsoft.SemanticKernel;

#pragma warning disable SKEXP0001 // Type is for evaluation purposes only

namespace AgenticCommerce.Infrastructure.Observability;

/// <summary>
/// Tracks auto-invoked functions (called by the LLM during tool use).
/// Provides additional context about the automatic function calling loop.
/// </summary>
public class LangSmithAutoFunctionFilter : IAutoFunctionInvocationFilter
{
    private readonly ILangSmithTracingService _tracingService;

    public LangSmithAutoFunctionFilter(ILangSmithTracingService tracingService)
    {
        _tracingService = tracingService;
    }

    public async Task OnAutoFunctionInvocationAsync(
        AutoFunctionInvocationContext context,
        Func<AutoFunctionInvocationContext, Task> next)
    {
        if (!_tracingService.IsEnabled)
        {
            await next(context);
            return;
        }

        var pluginName = context.Function.PluginName ?? "Unknown";
        var functionName = context.Function.Name;

        // Extract arguments from the context
        var arguments = new Dictionary<string, object?>();
        foreach (var param in context.Arguments)
        {
            arguments[param.Key] = param.Value;
        }

        // Add auto-invocation metadata
        arguments["_request_sequence"] = context.RequestSequenceIndex;
        arguments["_function_sequence"] = context.FunctionSequenceIndex;
        arguments["_function_count"] = context.FunctionCount;

        var runId = await _tracingService.StartFunctionCallAsync(
            parentRunId: LangSmithTraceContext.CurrentRunId,
            pluginName: pluginName,
            functionName: functionName,
            arguments: arguments,
            isAutoInvoked: true);

        try
        {
            await next(context);

            var result = context.Result?.GetValue<object>();
            await _tracingService.CompleteFunctionCallAsync(runId, result);
        }
        catch (Exception ex)
        {
            await _tracingService.FailFunctionCallAsync(runId, ex.Message);
            throw;
        }
    }
}
