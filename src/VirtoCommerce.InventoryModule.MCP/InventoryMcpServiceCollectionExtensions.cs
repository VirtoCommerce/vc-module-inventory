using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.CatalogModule.Core.MCP;
using VirtoCommerce.InventoryModule.Core;
using VirtoCommerce.InventoryModule.MCP.Services;
using VirtoCommerce.MCP.Core.Extensions;

namespace VirtoCommerce.InventoryModule.MCP;

public static class InventoryMcpServiceCollectionExtensions
{
    // The services of the fulfillment center tools, and Inventory's permissions in Catalog's catalog manager role for the MCP
    // module's Agent setup. The tools themselves are added by AddMcpCapabilities.
    public static IServiceCollection AddInventoryMcpServices(this IServiceCollection services)
    {
        services.AddTransient<InventoryAccess>();
        services.AddTransient<FulfillmentCenterPlanner>();

        services.AddMcpRolePermissions(CatalogManagerRole.Id, ModuleConstants.ModuleId, InventoryRolePermissions.ForCatalogManager());

        return services;
    }
}
