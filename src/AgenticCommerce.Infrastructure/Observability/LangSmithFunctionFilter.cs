using AgenticCommerce.Core.Interfaces;
using Microsoft.SemanticKernel;

namespace AgenticCommerce.Infrastructure.Observability;

/// <summary>
/// Semantic Kernel filter that tracks all function invocations to LangSmith.
/// Registered via DI to automatically instrument all plugin function calls.
/// </summary>
public class LangSmithFunctionFilter : IFunctionInvocationFilter
{
    private readonly ILangSmithTracingService _tracingService;

    public LangSmithFunctionFilter(ILangSmithTracingService tracingService)
    {
        _tracingService = tracingService;
    }

    public async Task OnFunctionInvocationAsync(
        FunctionInvocationContext context,
        Func<FunctionInvocationContext, Task> next)
    {
        if (!_tracingService.IsEnabled)
        {
            await next(context);
            return;
        }

        var pluginName = context.Function.PluginName ?? "Unknown";
        var functionName = context.Function.Name;

        // Extract arguments
        var arguments = new Dictionary<string, object?>();
        foreach (var param in context.Arguments)
        {
            arguments[param.Key] = param.Value;
        }

        var runId = await _tracingService.StartFunctionCallAsync(
            parentRunId: LangSmithTraceContext.CurrentRunId,
            pluginName: pluginName,
            functionName: functionName,
            arguments: arguments,
            isAutoInvoked: false);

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
