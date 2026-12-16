using System.Linq;
using System.Threading.Tasks;
using VirtoCommerce.CatalogModule.Core.MCP;
using VirtoCommerce.InventoryModule.MCP;
using VirtoCommerce.MCP.Core.Extensions;
using VirtoCommerce.MCP.Core.Roles;
using VirtoCommerce.MCP.Testing;
using Xunit;
using static VirtoCommerce.InventoryModule.Tests.MCP.InventorySetupTestContext;

namespace VirtoCommerce.InventoryModule.Tests.MCP;

// Inventory's permissions in Catalog's catalog manager role.
[Trait("Category", "Unit")]
public class InventoryRoleTests
{
    // The README heading whose json block lists the permissions Inventory adds.
    private const string ReadmeRoleHeading = "### The catalog manager's role";

    private static readonly string[] _inventoryTools = ["list_fulfillment_centers", "set_up_fulfillment_center"];

    // On a platform with Catalog and Inventory, the catalog manager's role opens Inventory's tools.
    [Fact]
    public async Task TheCatalogManagerRole_OpensInventorysTools()
    {
        // Arrange
        await using var harness = CreateHarness(new InventorySetupTestData(), services => services.AddMcpRole(CatalogManagerStandIn()));

        // Act
        var visible = harness.GetVisibleToolNames(McpTestUser.WithPermissions("catalog-manager", harness.GetRolePermissions(CatalogManagerRole.Id)));

        // Assert
        Assert.Equal(_inventoryTools, visible);
    }

    // Catalog's part of the role opens none of them: Inventory's addition does.
    [Fact]
    public async Task TheCatalogManagerRole_WithoutInventorysPermissions_OpensNoInventoryTool()
    {
        // Arrange
        await using var harness = CreateHarness(new InventorySetupTestData());

        // Act
        var visible = harness.GetVisibleToolNames(McpTestUser.WithPermissions("catalog-manager", CatalogManagerStandIn().Permissions.Select(x => x.Name).ToArray()));

        // Assert
        Assert.Empty(visible);
    }

    // The README writes down exactly what Inventory adds, so it cannot fall behind the code.
    [Fact]
    public void TheReadme_ListsThePermissionsInventoryAdds()
    {
        // Arrange
        var added = InventoryRolePermissions.ForCatalogManager().Select(x => x.Name);

        // Act & Assert
        McpReadme.Find().VerifyPermissions(ReadmeRoleHeading, added);
    }

    // Catalog declares the role in its MCP code, which ships in no package: a stand-in under the same id, with catalog
    // permissions only.
    private static McpRole CatalogManagerStandIn()
    {
        return new McpRole
        {
            Id = CatalogManagerRole.Id,
            ModuleId = "VirtoCommerce.Catalog",
            Permissions = [new McpRolePermission { Name = "catalog:read" }, new McpRolePermission { Name = "store:read" }],
        };
    }
}
