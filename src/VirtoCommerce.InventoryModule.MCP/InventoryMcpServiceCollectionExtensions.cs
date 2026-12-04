using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.InventoryModule.MCP.Services;

namespace VirtoCommerce.InventoryModule.MCP;

public static class InventoryMcpServiceCollectionExtensions
{
    // The tools themselves are added by AddMcpCapabilities.
    public static IServiceCollection AddInventoryMcpServices(this IServiceCollection services)
    {
        services.AddTransient<InventoryAccess>();
        services.AddTransient<FulfillmentCenterPlanner>();

        return services;
    }
}
