using System.Linq;
using System.Threading.Tasks;
using VirtoCommerce.InventoryModule.Data.MCP.StoreSetup;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.StoreModule.Core.MCP.StoreSetup;
using Xunit;
using static VirtoCommerce.InventoryModule.Tests.MCP.InventorySetupTestContext;
using static VirtoCommerce.InventoryModule.Tests.MCP.InventorySetupTestData;

namespace VirtoCommerce.InventoryModule.Tests.MCP;

// Inventory's "inventory" part of a store's setup: a main fulfillment center that exists, and the platform's centers as the
// choices for the store's main and additional centers.
[Trait("Category", "Unit")]
public class InventoryStoreSetupPartTests
{
    [Fact]
    public void Permissions_ShowToReadersOfTheCenters()
    {
        // Act
        var permissions = CreateStorePart(new InventorySetupTestData()).Permissions;

        // Assert
        Assert.Equal(("inventory:fulfillment:read", (string)null, (string)null), (permissions.Read, permissions.Update, permissions.ScopeType));
    }

    [Theory]
    [InlineData(StoreV, "The store has no main fulfillment center. Additional centers: fc-extra.")]
    [InlineData(StoreZ, "The store has no main fulfillment center. It has no additional center either.")]
    [InlineData(StoreW, "The store's main fulfillment center is 'fc-missing', which names no center. Additional centers: fc-extra.")]
    public async Task CheckAsync_NoMainCenter_OrOneThatDoesNotExist_IsAWarning(string storeId, string evidence)
    {
        // Arrange
        var data = new InventorySetupTestData();

        // Act
        var findings = await CreateStorePart(data).CheckAsync(new StoreSetupContext { Store = data.GetStore(storeId) });

        // Assert
        var finding = Assert.Single(findings);
        Assert.Equal(("inventory-no-main-center", McpFindingSeverities.Warning, InventoryStoreSetupPart.PartName, storeId),
            (finding.Id, finding.Severity, finding.Category, finding.ObjectId));
        Assert.Equal(evidence, finding.Evidence);
    }

    // The check reads the store as a setup plans it: a main center chosen in the same call counts.
    [Theory]
    [InlineData(StoreX, null)]
    [InlineData(StoreV, MainCenter)]
    public async Task CheckAsync_AMainCenterThatExists_FindsNothing(string storeId, string plannedMainCenter)
    {
        // Arrange
        var data = new InventorySetupTestData();
        var store = data.GetStore(storeId);
        store.MainFulfillmentCenterId ??= plannedMainCenter;

        // Act
        var findings = await CreateStorePart(data).CheckAsync(new StoreSetupContext { Store = store });

        // Assert
        Assert.Empty(findings);
    }

    [Fact]
    public async Task GetChoicesAsync_EveryCenter_ForTheMainAndTheAdditionalCenters()
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.Centers[0].Address.RegionName = "Illinois";

        // Act
        var choices = await CreateStorePart(data).GetChoicesAsync();

        // Assert
        Assert.Equal(
        [
            "basics.main_fulfillment_center_id fc-main", "basics.main_fulfillment_center_id fc-other", "basics.main_fulfillment_center_id fc-extra",
            "basics.main_fulfillment_center_id fc-far", "basics.additional_fulfillment_center_ids fc-main",
            "basics.additional_fulfillment_center_ids fc-other", "basics.additional_fulfillment_center_ids fc-extra",
            "basics.additional_fulfillment_center_ids fc-far",
        ], choices.Select(x => $"{x.Field} {x.Value}"));
        Assert.Equal(("Chicago Branch", "1 Wacker Dr, Chicago, Illinois, 60601, United States"), (choices[0].Title, choices[0].Description));
    }
}
