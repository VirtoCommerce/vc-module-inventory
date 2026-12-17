using System;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using Moq;
using VirtoCommerce.CatalogModule.Core.MCP;
using VirtoCommerce.CatalogModule.Core.MCP.ProductSetup;
using VirtoCommerce.InventoryModule.Data.MCP;
using VirtoCommerce.InventoryModule.Data.MCP.ProductSetup;
using VirtoCommerce.InventoryModule.Data.MCP.StoreSetup;
using VirtoCommerce.InventoryModule.MCP.Services;
using VirtoCommerce.InventoryModule.Web;
using VirtoCommerce.MCP.Core;
using VirtoCommerce.MCP.Core.Extensions;
using VirtoCommerce.MCP.Core.Roles;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.StoreModule.Core.MCP.StoreSetup;
using Xunit;

namespace VirtoCommerce.InventoryModule.Tests.MCP;

[Trait("Category", "Unit")]
public class InventoryModuleRegistrationTests
{
    // The stock part and the store part are registered with the MCP module installed or not, as Catalog's product tools and
    // Store's setup run them either way; the fulfillment center tools and their services only with it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Initialize_RegistersTheParts_AndTheToolsOnlyWithTheMcpModule(bool mcpInstalled)
    {
        // Arrange
        var moduleService = new Mock<IModuleService>();
        moduleService.Setup(x => x.IsInstalled("VirtoCommerce.MCP")).Returns(mcpInstalled);
        var module = new Module { Configuration = new ConfigurationBuilder().Build(), ModuleService = moduleService.Object };
        var services = new ServiceCollection();
        services.AddLogging();

        // Act
        module.Initialize(services);

        // Assert
        Assert.Contains(services, x => x.ServiceType == typeof(IProductSetupPart) && x.ImplementationType == typeof(StockProductSetupPart));
        Assert.Contains(services, x => x.ServiceType == typeof(IStoreSetupPart) && x.ImplementationType == typeof(InventoryStoreSetupPart));
        Assert.Contains(services, x => x.ServiceType == typeof(StoreCenters));
        Assert.Equal((mcpInstalled, mcpInstalled),
            (services.Any(x => x.ServiceType == typeof(InventoryAccess)), services.Any(x => x.ServiceType == typeof(FulfillmentCenterPlanner))));

        using var provider = services.BuildServiceProvider();
        var tools = provider.GetServices<McpServerTool>().Where(x => x.IsInMcpScope(McpScopes.Admin)).Select(x => x.ProtocolTool.Name);
        string[] expected = mcpInstalled ? ["list_fulfillment_centers", "set_up_fulfillment_center"] : [];
        Assert.Equal(expected, tools.Order(StringComparer.Ordinal));
    }

    // Inventory's permissions in the catalog manager's role go with the tools: none without the MCP module.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Initialize_AddsInventorysPermissionsToTheCatalogManagerRole_OnlyWithTheMcpModule(bool mcpInstalled)
    {
        // Arrange
        var moduleService = new Mock<IModuleService>();
        moduleService.Setup(x => x.IsInstalled("VirtoCommerce.MCP")).Returns(mcpInstalled);
        var module = new Module { Configuration = new ConfigurationBuilder().Build(), ModuleService = moduleService.Object };
        var services = new ServiceCollection();
        services.AddLogging();

        // Act
        module.Initialize(services);

        // Assert
        var additions = services.Where(x => x.ServiceType == typeof(McpRoleAddition)).Select(x => (McpRoleAddition)x.ImplementationInstance).ToList();
        Assert.Equal(mcpInstalled ? 1 : 0, additions.Count);
        if (mcpInstalled)
        {
            var addition = additions.Single();
            Assert.Equal((CatalogManagerRole.Id, "VirtoCommerce.Inventory"), (addition.RoleId, addition.ModuleId));
            Assert.Equal(["inventory:access", "inventory:fulfillment:read", "inventory:fulfillment:edit"], addition.Permissions.Select(x => x.Name));
        }
    }
}
