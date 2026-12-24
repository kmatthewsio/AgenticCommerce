using AgenticCommerce.Core.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AgenticCommerce.Infrastructure.Observability;

/// <summary>
/// Extension methods for registering LangSmith tracing services.
/// </summary>
public static class LangSmithExtensions
{
    /// <summary>
    /// Adds LangSmith tracing services to the service collection.
    /// </summary>
    /// <remarks>
    /// Call this in Program.cs to enable agent tracing:
    /// <code>
    /// builder.Services.AddLangSmithTracing(builder.Configuration);
    /// </code>
    ///
    /// Configure in appsettings.json:
    /// <code>
    /// {
    ///   "LangSmith": {
    ///     "Enabled": true,
    ///     "ApiKey": "lsv2_pt_...",
    ///     "ProjectName": "AgenticCommerce"
    ///   }
    /// }
    /// </code>
    /// </remarks>
    public static IServiceCollection AddLangSmithTracing(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Configure options from appsettings
        services.Configure<LangSmithOptions>(configuration.GetSection("LangSmith"));

        // Register HTTP client for LangSmith API
        services.AddHttpClient("LangSmith", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        // Core tracing service
        services.AddSingleton<ILangSmithTracingService, LangSmithTracingService>();

        // Semantic Kernel filters
        services.AddSingleton<LangSmithFunctionFilter>();
        services.AddSingleton<LangSmithAutoFunctionFilter>();

        return services;
    }
}
