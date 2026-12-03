using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using VirtoCommerce.InventoryModule.Core.MCP.ProductSetup;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.Platform.Core.Common;
using Xunit;
using static VirtoCommerce.InventoryModule.Tests.MCP.InventorySetupTestContext;
using static VirtoCommerce.InventoryModule.Tests.MCP.InventorySetupTestData;

namespace VirtoCommerce.InventoryModule.Tests.MCP;

// Inventory's "stock" part of a product as a store sells it. The store X sells from Chicago Branch (its main center) and
// New York Branch; Los Angeles Branch and Tennessee Branch hold stock it does not sell.
[Trait("Category", "Unit")]
public class StockProductSetupPartTests
{
    // A solution's own entry type, installed over StockSectionEntry, is what the section's entries are read as, one entry or a
    // list: its own field is read, not refused as unknown.
    [Fact]
    public void Section_ReadsItsEntriesAsTheTypeTheFactoryCreates()
    {
        // Arrange
        AbstractTypeFactory<StockSectionEntry>.OverrideType<StockSectionEntry, NotedStockSectionEntry>();

        try
        {
            // Act
            var one = Read("""{ "quantity": 60, "note": "one" }""");
            var two = Read("""[ { "quantity": 60 }, { "quantity": 5, "note": "two" } ]""");

            // Assert
            var entry = Assert.IsType<NotedStockSectionEntry>(Assert.Single(one.Centers));
            Assert.Equal(((long?)60, "one"), (entry.Quantity, entry.Note));
            Assert.Equal([null, "two"], two.Centers.Select(x => Assert.IsType<NotedStockSectionEntry>(x).Note));
        }
        finally
        {
            AbstractTypeFactory<StockSectionEntry>.OverrideType<NotedStockSectionEntry, StockSectionEntry>();
        }
    }

    [Fact]
    public void Permissions_AreInventorysOwn_AndCreateNeedsUpdate()
    {
        // Act
        var permissions = CreatePart(new InventorySetupTestData()).Permissions;

        // Assert
        Assert.Equal(("inventory:read", "inventory:update", "inventory:update", (string)null),
            (permissions.Read, permissions.Update, permissions.Create, permissions.ScopeType));
    }

    // The state lists the stock of the store's centers only, the main center first; sent back, it changes nothing.
    [Fact]
    public async Task GetStatesAsync_ListsTheStoreCenters_MainFirst_AndSentBackChangesNothing()
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", ExtraCenter, 5);
        data.AddStock("p1", MainCenter, 10, reserved: 3);
        data.AddStock("p1", OtherCenter, 7);
        var part = CreatePart(data);

        // Act
        var states = await part.GetStatesAsync(CreateContext(data, StoreX, Product("p1"), Product("p2")));
        var json = JsonSerializer.Serialize(states["p1"], ReadOptions);
        var row = CreateRow(1, Product("p1"), json);
        var plans = await PlanAsync(part, CreateContext(data, StoreX, row.Product), row);

        // Assert
        Assert.Equal(["p1"], states.Keys);
        Assert.Equal("""[{"quantity":10,"fulfillment_center_id":"fc-main"},{"quantity":5,"fulfillment_center_id":"fc-extra"}]""", json);
        Assert.Empty(plans[0].Changes);
        Assert.Empty(plans[0].Errors);
    }

    [Fact]
    public async Task CheckAsync_NoStockInTheStoreCenters_IsStockNone()
    {
        // Arrange
        var data = new InventorySetupTestData();

        // Act
        var findings = await CreatePart(data).CheckAsync(CreateContext(data, StoreX, Product("p1")));

        // Assert
        var finding = Assert.Single(findings);
        Assert.Equal(("stock-none", McpFindingSeverities.Critical, "p1"), (finding.Id, finding.Severity, finding.ObjectId));
        Assert.Equal("The store's centers: Chicago Branch (main): no stock, New York Branch: no stock.", finding.Evidence);
        Assert.Equal("Set the product's stock in one of the store's centers, or stop tracking its stock.", finding.Fix);
    }

    // What orders reserved is not for sale.
    [Fact]
    public async Task CheckAsync_StockAllReserved_IsStockNone()
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", MainCenter, 5, reserved: 5);
        data.AddStock("p1", ExtraCenter, 2, reserved: 3);

        // Act
        var findings = await CreatePart(data).CheckAsync(CreateContext(data, StoreX, Product("p1")));

        // Assert
        var finding = Assert.Single(findings);
        Assert.Equal("stock-none", finding.Id);
        Assert.Equal("The store's centers: Chicago Branch (main): 5 in stock, 5 reserved, New York Branch: 2 in stock, 3 reserved.", finding.Evidence);
    }

    // One unreserved item in any of the store's centers is enough: the main one, or an additional one.
    [Theory]
    [InlineData(MainCenter)]
    [InlineData(ExtraCenter)]
    public async Task CheckAsync_OneAvailableInAStoreCenter_FindsNothing(string centerId)
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", centerId, 3, reserved: 2);

        // Act
        var findings = await CreatePart(data).CheckAsync(CreateContext(data, StoreX, Product("p1")));

        // Assert
        Assert.Empty(findings);
    }

    // A backorder or a preorder in a store's center sells the product without stock; in another center it does not count.
    [Theory]
    [InlineData(MainCenter, true, false, 0)]
    [InlineData(ExtraCenter, false, true, 0)]
    [InlineData(OtherCenter, true, true, 1)]
    public async Task CheckAsync_BackorderOrPreorder_CountsInTheStoreCentersOnly(string centerId, bool backorder, bool preorder, int expected)
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", centerId, 0, backorder: backorder, preorder: preorder);

        // Act
        var findings = await CreatePart(data).CheckAsync(CreateContext(data, StoreX, Product("p1")));

        // Assert
        Assert.Equal(expected, findings.Count(x => x.Id == "stock-none"));
    }

    // The storefront checks stock only for a product that tracks it: not tracked, or the flag never saved.
    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task CheckAsync_ProductNotTrackingStock_FindsNothing(bool? tracksStock)
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", OtherCenter, 40);

        // Act
        var findings = await CreatePart(data).CheckAsync(CreateContext(data, StoreX, Product("p1", tracksStock)));

        // Assert
        Assert.Empty(findings);
        Assert.Empty(data.StockSearches);
    }

    // Nothing available is stock-none's case, not this one.
    [Theory]
    [InlineData(3, 5, true)]
    [InlineData(5, 5, false)]
    [InlineData(4, null, false)]
    [InlineData(0, 5, false)]
    public async Task CheckAsync_LessAvailableThanTheMinimumQuantity_IsAWarning(long available, int? minQuantity, bool expected)
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", MainCenter, available + 1, reserved: 1);

        // Act
        var findings = await CreatePart(data).CheckAsync(CreateContext(data, StoreX, Product("p1", minQuantity: minQuantity)));

        // Assert
        var warnings = findings.Where(x => x.Id == "stock-below-min-quantity").ToList();
        Assert.Equal(expected, warnings.Count == 1);
        if (expected)
        {
            var finding = Assert.Single(findings);
            Assert.Equal(McpFindingSeverities.Warning, finding.Severity);
            Assert.Equal($"Available in the store's centers: {available}. Minimum quantity: {minQuantity}.", finding.Evidence);
        }
    }

    // A backorder sells any quantity, so the minimum does not matter.
    [Fact]
    public async Task CheckAsync_BelowTheMinimumWithABackorder_FindsNothing()
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", MainCenter, 2, backorder: true);

        // Act
        var findings = await CreatePart(data).CheckAsync(CreateContext(data, StoreX, Product("p1", minQuantity: 5)));

        // Assert
        Assert.Empty(findings);
    }

    // The cart judges the backorder of the one row it picks: the main center's while it holds some to sell, otherwise the
    // one that holds the most. A backorder in another of the store's centers does not lift the minimum.
    [Theory]
    [InlineData(3, 0, true)]
    [InlineData(0, 3, false)]
    public async Task CheckAsync_BelowTheMinimum_OnlyTheCartsRowsBackorderCounts(long main, long extraWithBackorder, bool expected)
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", MainCenter, main);
        data.AddStock("p1", ExtraCenter, extraWithBackorder, backorder: true);

        // Act
        var findings = await CreatePart(data).CheckAsync(CreateContext(data, StoreX, Product("p1", minQuantity: 5)));

        // Assert
        Assert.Equal(expected ? "stock-below-min-quantity" : "", string.Join(", ", findings.Select(x => x.Id)));
    }

    // Criterion 32: stock held only by centers the store does not sell from is named, with the quantities and the store's
    // own centers.
    [Fact]
    public async Task CheckAsync_StockOnlyInOtherCenters_NamesThemWithTheirQuantities()
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", OtherCenter, 40);
        data.AddStock("p1", FarCenter, 7, reserved: 2);
        data.AddStock("p1", MainCenter, 0);

        // Act
        var findings = await CreatePart(data).CheckAsync(CreateContext(data, StoreX, Product("p1")));

        // Assert
        Assert.Equal(["stock-none", "stock-in-other-centers"], findings.Select(x => x.Id));
        var other = findings[1];
        Assert.Equal(McpFindingSeverities.Warning, other.Severity);
        Assert.Equal("Available in centers the store does not sell from: Los Angeles Branch: 40, Tennessee Branch: 5. The store's centers: " +
            "Chicago Branch (main): 0 in stock, 0 reserved, New York Branch: no stock.", other.Evidence);
    }

    // Stock the store sells, or stock elsewhere that orders reserved, is no finding of its own.
    [Theory]
    [InlineData(1, 0, false)]
    [InlineData(0, 0, true)]
    public async Task CheckAsync_OtherCenters_NamedOnlyWhenTheStoreHasNothing(long storeStock, long otherReserved, bool expected)
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", ExtraCenter, storeStock);
        data.AddStock("p1", OtherCenter, 3, reserved: otherReserved);
        data.AddStock("p2", OtherCenter, 3, reserved: 3);

        // Act
        var findings = await CreatePart(data).CheckAsync(CreateContext(data, StoreX, Product("p1"), Product("p2")));

        // Assert
        Assert.Equal(expected, findings.Any(x => x.Id == "stock-in-other-centers" && x.ObjectId == "p1"));
        Assert.DoesNotContain(findings, x => x.Id == "stock-in-other-centers" && x.ObjectId == "p2");
    }

    // A backorder or a preorder in the store's centers sells the product without stock: stock held elsewhere is no finding.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CheckAsync_OtherCenters_NotNamedWhileTheStoreCentersAllowOrdersWithoutStock(bool backorder, bool preorder)
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", MainCenter, 0, backorder: backorder, preorder: preorder);
        data.AddStock("p1", OtherCenter, 40);

        // Act
        var findings = await CreatePart(data).CheckAsync(CreateContext(data, StoreX, Product("p1")));

        // Assert
        Assert.Empty(findings.Select(x => x.Id));
    }

    // A store's returns center is none of its selling centers.
    [Fact]
    public async Task CheckAsync_StoreWithoutCenters_SaysSo()
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", MainCenter, 10);

        // Act
        var findings = await CreatePart(data).CheckAsync(CreateContext(data, StoreZ, Product("p1")));

        // Assert
        Assert.Equal(["stock-none", "stock-in-other-centers"], findings.Select(x => x.Id));
        Assert.Equal("The store sells from no fulfillment center.", findings[0].Evidence);
        Assert.Equal("A store administrator links a fulfillment center to the store; then set the product's stock there.", findings[0].Fix);
        Assert.Equal("Available in centers the store does not sell from: Chicago Branch: 10. The store's centers: none.", findings[1].Evidence);
    }

    [Fact]
    public async Task CheckAsync_AMainCenterThatDoesNotExist_IsNamedAsNotFound()
    {
        // Arrange
        var data = new InventorySetupTestData();

        // Act
        var findings = await CreatePart(data).CheckAsync(CreateContext(data, StoreW, Product("p1")));

        // Assert
        Assert.Equal("The store's centers: 'fc-missing' (not found) (main): no stock, New York Branch: no stock.", Assert.Single(findings).Evidence);
    }

    // One search reads the stock of the products that track it, in every center.
    [Fact]
    public async Task CheckAsync_ReadsTheTrackedProductsInEveryCenter_InOneSearch()
    {
        // Arrange
        var data = new InventorySetupTestData();

        // Act
        await CreatePart(data).CheckAsync(CreateContext(data, StoreX, Product("p1"), Product("p2", tracksStock: false), Product("p3")));

        // Assert
        var search = Assert.Single(data.StockSearches);
        Assert.Equal(["p1", "p3"], search.ProductIds);
        Assert.Null(search.FulfillmentCenterIds);
    }

    // An entry without a center goes to the store's main one; a center that serves other stores is counted.
    [Fact]
    public async Task PlanAsync_AnEntryWithoutACenter_GoesToTheMainCenter()
    {
        // Arrange
        var data = new InventorySetupTestData();
        var row = CreateRow(1, Product("p1"), """[ { "quantity": 60 } ]""");

        // Act
        var plan = (await PlanAsync(CreatePart(data), CreateContext(data, StoreX, row.Product), row))[0];

        // Assert
        var change = Assert.Single(plan.Changes);
        Assert.Equal(("stock.fc-main.quantity", (object)null, (object)60L), (change.Field, change.From, change.To));
        Assert.Equal(["inventory:update"], plan.RequiredPermissions);
        var stock = Assert.Single(plan.Stock);
        Assert.Equal(("p1", MainCenter, 60L), (stock.ProductId, stock.FulfillmentCenterId, stock.InStockQuantity));
        // The store Y sells from Chicago too; the store Z only returns goods there.
        Assert.Equal(["The stock of fulfillment center 'Chicago Branch' counts for this store and 1 other store."], plan.Warnings);
        Assert.Empty(data.Writes);
    }

    [Fact]
    public async Task PlanAsync_ANamedCenterOfTheStore_IsMatchedIgnoringCase()
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", ExtraCenter, 4);
        var row = CreateRow(1, Product("p1"), """[ { "quantity": 9, "fulfillment_center_id": " FC-EXTRA " } ]""");

        // Act
        var plan = (await PlanAsync(CreatePart(data), CreateContext(data, StoreX, row.Product), row))[0];

        // Assert
        var change = Assert.Single(plan.Changes);
        Assert.Equal(("stock.fc-extra.quantity", (object)4L, (object)9L), (change.Field, change.From, change.To));
        Assert.Equal(["The stock of fulfillment center 'New York Branch' counts for this store and 2 other stores."], plan.Warnings);
    }

    // Q3: a center the store does not sell from is refused, as its stock would not count for the store's customers.
    [Fact]
    public async Task PlanAsync_ACenterNotLinkedToTheStore_IsRefused()
    {
        // Arrange
        var data = new InventorySetupTestData();
        var row = CreateRow(1, Product("p1"), """[ { "quantity": 9, "fulfillment_center_id": "fc-other" } ]""");

        // Act
        var plan = (await PlanAsync(CreatePart(data), CreateContext(data, StoreX, row.Product), row))[0];

        // Assert
        Assert.Equal(["Fulfillment center 'fc-other' is not one of store 'store-x''s centers, so its stock would not count for the store's " +
            "customers. The store's centers: 'fc-main' (Chicago Branch, main), 'fc-extra' (New York Branch). A store administrator links a " +
            "center to the store in its setup."], plan.Errors);
        Assert.Empty(plan.Changes);
        Assert.Empty(plan.Stock);
    }

    [Theory]
    [InlineData(StoreV, """[ { "quantity": 1 } ]""", "Store 'store-v' has no main fulfillment center: name one of its centers in fulfillment_center_id. Its centers: 'fc-extra' (New York Branch).")]
    [InlineData(StoreZ, """[ { "quantity": 1, "fulfillment_center_id": "fc-main" } ]""", "Store 'store-z' sells from no fulfillment center: a store administrator links one to it in its setup.")]
    [InlineData(StoreW, """[ { "quantity": 1 } ]""", "Fulfillment center 'fc-missing' of store 'store-w' does not exist: a store administrator corrects the store's centers in its setup.")]
    [InlineData(StoreX, """[ { } ]""", "The stock in the main center 'Chicago Branch' has no quantity: send the quantity in stock.")]
    [InlineData(StoreX, """[ { "quantity": -1, "fulfillment_center_id": "fc-extra" } ]""", "The stock in center 'New York Branch' is -1: the quantity in stock is 0 or more.")]
    [InlineData(StoreX, """[ { "quantity": 1 }, { "quantity": 2, "fulfillment_center_id": "fc-main" } ]""", "Two quantities for the main center 'Chicago Branch': a row has one per fulfillment center.")]
    [InlineData(StoreX, """[ null ]""", "A stock entry is an object: { \"quantity\": 60, \"fulfillment_center_id\": \"...\" }.")]
    public async Task PlanAsync_RefusesAnEntryTheStoreCannotTake(string storeId, string stockJson, string expected)
    {
        // Arrange
        var data = new InventorySetupTestData();
        var row = CreateRow(1, Product("p1"), stockJson);

        // Act
        var plan = (await PlanAsync(CreatePart(data), CreateContext(data, storeId, row.Product), row))[0];

        // Assert
        Assert.Equal([expected], plan.Errors);
        Assert.Empty(plan.Changes);
    }

    // An error that several entries of a row meet is named once: a store without centers, or entries without a center in a
    // store without a main one. Different errors are each named.
    [Theory]
    [InlineData(StoreZ, """[ { "quantity": 1 }, { "quantity": 2, "fulfillment_center_id": "fc-main" } ]""",
        new[] { "Store 'store-z' sells from no fulfillment center: a store administrator links one to it in its setup." })]
    [InlineData(StoreV, """[ { "quantity": 1 }, { "quantity": 2 } ]""",
        new[] { "Store 'store-v' has no main fulfillment center: name one of its centers in fulfillment_center_id. Its centers: 'fc-extra' (New York Branch)." })]
    [InlineData(StoreV, """[ { "quantity": 1 }, { "quantity": 2, "fulfillment_center_id": "fc-main" }, { "quantity": 3 } ]""",
        new[]
        {
            "Store 'store-v' has no main fulfillment center: name one of its centers in fulfillment_center_id. Its centers: 'fc-extra' (New York Branch).",
            "Fulfillment center 'fc-main' is not one of store 'store-v''s centers, so its stock would not count for the store's customers. The store's " +
                "centers: 'fc-extra' (New York Branch). A store administrator links a center to the store in its setup.",
        })]
    public async Task PlanAsync_AnErrorSeveralEntriesMeet_IsNamedOnce(string storeId, string stockJson, string[] expected)
    {
        // Arrange
        var data = new InventorySetupTestData();
        var row = CreateRow(1, Product("p1"), stockJson);

        // Act
        var plan = (await PlanAsync(CreatePart(data), CreateContext(data, storeId, row.Product), row))[0];

        // Assert
        Assert.Equal(expected, plan.Errors);
        Assert.Empty(plan.Changes);
    }

    // The product index and the storefront read a product's stock as an int: a larger quantity refuses its row, rather than
    // being indexed as a negative number; the section's shape names the limit.
    [Fact]
    public async Task PlanAsync_AQuantityTheIndexCannotHold_IsRefused()
    {
        // Arrange
        var data = new InventorySetupTestData();
        var part = CreatePart(data);
        var largest = CreateRow(1, Product("p1"), """[ { "quantity": 2147483647 } ]""");
        var larger = CreateRow(2, Product("p2"), """[ { "quantity": 2147483648 } ]""");

        // Act
        var plans = await PlanAsync(part, CreateContext(data, StoreX, largest.Product, larger.Product), largest, larger);

        // Assert
        Assert.Empty(plans[0].Errors);
        Assert.Equal(2147483647L, Assert.Single(plans[0].Stock).InStockQuantity);
        Assert.Equal(["The stock in the main center 'Chicago Branch' is 2147483648: the quantity in stock is at most 2147483647."],
            plans[1].Errors);
        Assert.Empty(plans[1].Stock);
        Assert.Contains("from 0 to 2147483647", part.SectionType.GetCustomAttribute<DescriptionAttribute>()?.Description);
    }

    // A refused row is the row's own: the others are planned.
    [Fact]
    public async Task PlanAsync_ARefusedRow_LeavesTheOthersPlanned()
    {
        // Arrange
        var data = new InventorySetupTestData();
        var refused = CreateRow(1, Product("p1"), """[ { "quantity": 2 }, { "quantity": 9, "fulfillment_center_id": "fc-other" } ]""");
        var planned = CreateRow(2, Product("p2"), """[ { "quantity": 3 } ]""");

        // Act
        var plans = await PlanAsync(CreatePart(data), CreateContext(data, StoreX, refused.Product, planned.Product), refused, planned);

        // Assert
        Assert.Single(plans[0].Errors);
        Assert.Empty(plans[0].Changes);
        Assert.Empty(plans[0].Stock);
        Assert.Equal(["stock.fc-main.quantity"], plans[1].Changes.Select(x => x.Field));
    }

    [Fact]
    public async Task PlanAsync_TheSameQuantity_ChangesNothing()
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.AddStock("p1", MainCenter, 10, reserved: 4);
        var row = CreateRow(1, Product("p1"), """[ { "quantity": 10 } ]""");

        // Act
        var plan = (await PlanAsync(CreatePart(data), CreateContext(data, StoreX, row.Product), row))[0];

        // Assert
        Assert.Empty(plan.Changes);
        Assert.Null(plan.RequiredPermissions);
        Assert.Empty(plan.Warnings);
    }

    // A new product has no stock to read: its rows are new.
    [Fact]
    public async Task PlanAsync_ANewProduct_ReadsNoStock()
    {
        // Arrange
        var data = new InventorySetupTestData();
        var row = CreateRow(1, Product("p9"), """{ "quantity": 3, "fulfillment_center_id": "fc-extra" }""", isNew: true);

        // Act
        var plan = (await PlanAsync(CreatePart(data), CreateContext(data, StoreX, row.Product), row))[0];

        // Assert
        Assert.Equal(["stock.fc-extra.quantity"], plan.Changes.Select(x => x.Field));
        Assert.Empty(data.StockSearches);
    }

    // Most rows of a large call change other parts only: they read nothing.
    [Fact]
    public async Task PlanAsync_RowsWithoutStock_ReadNothing()
    {
        // Arrange
        var data = new InventorySetupTestData();
        var row = CreateRow(1, Product("p1"), null);

        // Act
        var plan = (await PlanAsync(CreatePart(data), CreateContext(data, StoreX, row.Product), row))[0];

        // Assert
        Assert.Empty(plan.Changes);
        Assert.Empty(plan.Errors);
        Assert.Empty(data.StockSearches);
        Assert.Equal(0, data.CenterReads);
    }

    // The shape Catalog's row reader repeats when a row's stock cannot be read.
    [Fact]
    public void SectionType_DescribesTheSectionsShape()
    {
        // Act
        var description = CreatePart(new InventorySetupTestData()).SectionType.GetCustomAttribute<DescriptionAttribute>()?.Description;

        // Assert
        Assert.StartsWith("The product's stock in the store's fulfillment centers, one entry per center: [ { \"quantity\": 60 }", description);
        Assert.Contains("fulfillment_center_id", description);
    }

    [Fact]
    public void Read_OneObject_IsOneCenter_AndAnUnknownFieldIsRefused()
    {
        // Act
        var section = Read("""{ "quantity": 5 }""");

        // Assert
        Assert.Equal(5, Assert.Single(section.Centers).Quantity);
        Assert.Throws<JsonException>(() => Read("""[ { "qty": 5 } ]"""));
        Assert.Throws<JsonException>(() => Read("5"));
    }

    // Orders may reserve stock between the plan and the apply: only the quantity in stock is the row's.
    [Fact]
    public async Task ApplyAsync_SetsTheQuantity_AndKeepsWhatOrdersReservedSinceThePlan()
    {
        // Arrange
        var data = new InventorySetupTestData();
        var stock = data.AddStock("p1", MainCenter, 10, reserved: 4);
        var part = CreatePart(data);
        var context = CreateContext(data, StoreX, Product("p1"));
        var row = CreateRow(1, context.Products[0], """[ { "quantity": 60 } ]""");
        await PlanAsync(part, context, row);
        stock.ReservedQuantity = 6;

        // Act
        await part.ApplyAsync(context, [row]);

        // Assert
        var saved = Assert.Single(data.Inventories);
        Assert.Equal((stock.Id, 60L, 6L), (saved.Id, saved.InStockQuantity, saved.ReservedQuantity));
        Assert.Equal(["save stock p1 fc-main 60"], data.Writes);
    }

    // A row another writer created since the plan is updated, not doubled.
    [Fact]
    public async Task ApplyAsync_ARowCreatedSinceThePlan_IsUpdated()
    {
        // Arrange
        var data = new InventorySetupTestData();
        var part = CreatePart(data);
        var context = CreateContext(data, StoreX, Product("p1"));
        var row = CreateRow(1, context.Products[0], """[ { "quantity": 60 } ]""");
        await PlanAsync(part, context, row);
        data.AddStock("p1", MainCenter, 5, reserved: 2);

        // Act
        await part.ApplyAsync(context, [row]);

        // Assert
        var saved = Assert.Single(data.Inventories);
        Assert.Equal((60L, 2L), (saved.InStockQuantity, saved.ReservedQuantity));
    }

    [Fact]
    public async Task ApplyAsync_SavesEveryRowOnce_AndARepeatChangesNothing()
    {
        // Arrange
        var data = new InventorySetupTestData();
        var part = CreatePart(data);
        var context = CreateContext(data, StoreX, Product("p1"), Product("p2"));
        var first = CreateRow(1, context.Products[0], """[ { "quantity": 1 }, { "quantity": 0, "fulfillment_center_id": "fc-extra" } ]""");
        var second = CreateRow(2, context.Products[1], """[ { "quantity": 2, "fulfillment_center_id": "fc-extra" } ]""");
        await PlanAsync(part, context, first, second);

        // Act
        await part.ApplyAsync(context, [first, second]);
        var repeat = await PlanAsync(part, context, CreateRow(1, context.Products[0], """[ { "quantity": 1 }, { "quantity": 0, "fulfillment_center_id": "fc-extra" } ]"""));

        // Assert
        Assert.Equal(["save stock p1 fc-main 1, p1 fc-extra 0, p2 fc-extra 2"], data.Writes);
        Assert.Empty(repeat[0].Changes);
    }
}
