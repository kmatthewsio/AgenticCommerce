using AgenticCommerce.Core.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AgenticCommerce.Infrastructure.Agents;

/// <summary>
/// Extension methods for registering multi-agent orchestration services
/// </summary>
public static class OrchestrationExtensions
{
    /// <summary>
    /// Add multi-agent orchestration services to the DI container
    /// </summary>
    public static IServiceCollection AddMultiAgentOrchestration(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Worker agent service (builds worker-specific kernels)
        services.AddScoped<IWorkerAgentService, WorkerAgentService>();

        // Main orchestrator service (coordinator pattern)
        services.AddScoped<IMultiAgentOrchestrator, MultiAgentOrchestratorService>();

        return services;
    }
}
