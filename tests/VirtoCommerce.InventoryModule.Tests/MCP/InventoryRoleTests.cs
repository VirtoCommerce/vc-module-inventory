using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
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
        var added = InventoryRolePermissions.ForCatalogManager().Select(x => x.Name).ToList();

        // Act
        var written = ReadReadmeJsonBlock(ReadmeRoleHeading);

        // Assert
        var notAdded = written.Except(added, StringComparer.OrdinalIgnoreCase).ToList();
        var notWritten = added.Except(written, StringComparer.OrdinalIgnoreCase).ToList();
        Assert.True(notAdded.Count == 0 && notWritten.Count == 0,
            $"README.md, '{ReadmeRoleHeading}': lists [{string.Join(", ", notAdded)}] that Inventory does not add, and lacks [{string.Join(", ", notWritten)}] that it adds.");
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

    // The json block that follows the heading in the repository's README.md.
    private static List<string> ReadReadmeJsonBlock(string heading)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "VirtoCommerce.InventoryModule.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var lines = File.ReadAllLines(Path.Combine(directory.FullName, "README.md"));
        var start = Array.FindIndex(lines, x => x.Trim() == heading);
        Assert.True(start >= 0, $"README.md has no '{heading}'.");
        var open = Array.FindIndex(lines, start + 1, x => x.Trim() == "```json");
        var close = open < 0 ? -1 : Array.FindIndex(lines, open + 1, x => x.Trim() == "```");
        Assert.True(open > start && close > open, $"README.md has no json block after '{heading}'.");

        return JsonSerializer.Deserialize<List<string>>(string.Join(Environment.NewLine, lines[(open + 1)..close]));
    }
}
