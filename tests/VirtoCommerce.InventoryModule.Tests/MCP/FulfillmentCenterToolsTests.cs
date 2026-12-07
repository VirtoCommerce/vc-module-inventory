using System;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.InventoryModule.Core.Model;
using VirtoCommerce.InventoryModule.MCP;
using VirtoCommerce.InventoryModule.MCP.Models;
using VirtoCommerce.InventoryModule.MCP.Services;
using VirtoCommerce.MCP.Testing;
using Xunit;
using static VirtoCommerce.InventoryModule.Tests.MCP.InventorySetupTestContext;
using static VirtoCommerce.InventoryModule.Tests.MCP.InventorySetupTestData;

namespace VirtoCommerce.InventoryModule.Tests.MCP;

// list_fulfillment_centers and set_up_fulfillment_center. The user manages the centers and reads the store X only; linking a
// center to a store needs store:update for it too.
[Trait("Category", "Unit")]
public class FulfillmentCenterToolsTests
{
    private const string List = "list_fulfillment_centers";
    private const string SetUp = "set_up_fulfillment_center";

    private static readonly McpToolCallOptions _approved = new() { AsApprovedChange = true };

    private static readonly object _dallas = new { line1 = "2 Elm St", city = "Dallas", region = "texas", postal_code = "75201", country_code = "usa" };

    [Fact]
    public void Toolset_FollowsTheMcpConventions()
    {
        McpToolsetConventions.Verify<McpAssemblyMarker>();
    }

    [Theory]
    [InlineData("inventory:fulfillment:read,inventory:fulfillment:edit", "list_fulfillment_centers,set_up_fulfillment_center")]
    [InlineData("inventory:fulfillment:read", "list_fulfillment_centers")]
    [InlineData("store:read,store:update,inventory:read,inventory:update", "")]
    public async Task Tools_AreVisible_WithTheirFulfillmentPermissions(string permissions, string expected)
    {
        // Arrange
        await using var harness = CreateHarness(new InventorySetupTestData());

        // Act
        var visible = harness.GetVisibleToolNames(McpTestUser.WithPermissions("user", permissions.Split(',')));

        // Assert
        Assert.Equal(expected.Split(',', System.StringSplitOptions.RemoveEmptyEntries), visible);
    }

    // Each center names the stores the user may read that sell from it, and counts the others; a store's returns center
    // does not count.
    [Fact]
    public async Task List_EveryCenterByName_NamesTheReadableStores()
    {
        // Arrange
        await using var harness = CreateHarness(new InventorySetupTestData());

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), List);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(["Chicago Branch", "Los Angeles Branch", "New York Branch", "Tennessee Branch"], Names(result.Json));
        Assert.Equal(4, result.Json.GetProperty("total_count").GetInt32());
        var rows = result.Json.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["store-x main | 1", "| 1", "store-x additional | 2", "| 0"], rows.Select(DescribeStores));
        var address = rows[0].GetProperty("address");
        Assert.Equal(("1 Wacker Dr", "60601", "USA"), (address.GetProperty("line1").GetString(), address.GetProperty("postal_code").GetString(),
            address.GetProperty("country_code").GetString()));
    }

    [Fact]
    public async Task List_WithAStore_ItsMainCenterComesFirst_ThenItsAdditionalOnes()
    {
        // Arrange
        await using var harness = CreateHarness(new InventorySetupTestData());

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), List, new { store_id = StoreX });

        // Assert
        Assert.Equal(["Chicago Branch", "New York Branch", "Los Angeles Branch", "Tennessee Branch"], Names(result.Json));
    }

    [Fact]
    public async Task List_WithAStoreTheUserMayNotRead_IsForbidden()
    {
        // Arrange
        await using var harness = CreateHarness(new InventorySetupTestData());

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), List, new { store_id = StoreY });

        // Assert
        Assert.Equal(McpToolCallOutcome.Forbidden, result.Outcome);
        Assert.Equal("Your store:read permission does not cover store 'store-y'.", result.Error);
    }

    [Fact]
    public async Task List_PagesTheCentersThatMatchTheKeyword()
    {
        // Arrange
        await using var harness = CreateHarness(new InventorySetupTestData());

        // Act
        var page = await CallAsync(harness, CenterManagerOfStoreX(), List, new { keyword = " Branch ", skip = 1, take = 2 });
        var york = await CallAsync(harness, CenterManagerOfStoreX(), List, new { keyword = "York" });

        // Assert
        Assert.Equal(["Los Angeles Branch", "New York Branch"], Names(page.Json));
        Assert.Equal((4, 3), (page.Json.GetProperty("total_count").GetInt32(), page.Json.GetProperty("next_skip").GetInt32()));
        Assert.Equal(["New York Branch"], Names(york.Json));
    }

    // The requester's call is a dry run: the preview is what the approver reviews, and nothing is saved.
    [Fact]
    public async Task SetUp_AsTheRequester_PreviewsTheNewCenter_AndSavesNothing()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, new { center = new { name = "Dallas Branch", address = _dallas } });

        // Assert
        Assert.Equal(McpToolCallOutcome.PendingApproval, result.Outcome);
        Assert.Empty(data.Writes);
        Assert.Equal(("create", true), (result.Json.GetProperty("action").GetString(), result.Json.GetProperty("dry_run").GetBoolean()));
        Assert.Equal(["id: (the new center)", "name: Dallas Branch", "address.line1: 2 Elm St", "address.city: Dallas", "address.postal_code: 75201",
            "address.country_code: USA", "address.region: Texas"], Changes(result.Json));
        Assert.Equal("no store", result.Json.GetProperty("sold_by").GetString());
        Assert.StartsWith("Only a store's own centers count for its customers", result.Json.GetProperty("next_step").GetString());
    }

    [Fact]
    public async Task SetUp_Approved_SavesTheCenter_WithThePlatformsCountryAndRegion()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, new { center = new { name = "Dallas Branch", address = _dallas } }, _approved);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(["save center fc-new-5 Dallas Branch"], data.Writes);
        var center = data.Centers.Single(x => x.Id == "fc-new-5");
        Assert.Equal(("Dallas Branch", "USA", "United States", "TX", "Texas"),
            (center.Name, center.Address.CountryCode, center.Address.CountryName, center.Address.RegionId, center.Address.RegionName));
        Assert.Equal("fc-new-5", result.Json.GetProperty("object_id").GetString());
        Assert.Equal("id: fc-new-5", Changes(result.Json)[0]);
    }

    [Theory]
    [InlineData("""{ "description": "Somewhere" }""", "A new center needs a name. A new center needs an address: { line1, city, postal_code, country_code }.")]
    [InlineData("""{ "name": "A", "address": { "line1": "1 Road" } }""", "The center's address needs city, postal_code, country_code.")]
    [InlineData("""{ "name": "A", "address": { "line1": "1 Road", "city": "B", "postal_code": "1", "country_code": "ZZZ" } }""",
        "Country 'ZZZ' is not one of the platform's countries: send its ISO 3166-1 alpha-3 code, such as USA or DEU.")]
    [InlineData("""{ "name": "A", "address": { "line1": "1 Road", "city": "B", "postal_code": "1", "country_code": "USA", "region": "Ontario" } }""",
        "Region 'Ontario' is not one of the platform's regions of United States: send its code or its name, such as CA or California.")]
    [InlineData("""{ "name": "A", "address": { "line1": "1 Ring", "city": "Munich", "postal_code": "1", "country_code": "DEU", "region": "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB" } }""",
        "address.region takes at most 128 characters.")]
    [InlineData("""{ "name": "", "address": { "line1": "", "city": "B", "postal_code": "1", "country_code": "USA" } }""",
        "name cannot be empty. address.line1 cannot be empty.")]
    [InlineData("""{ "name": "A", "fax": "1" }""", "center.fax: not a field it takes. The tool's description lists the fields.")]
    [InlineData("""{ "name": 5 }""", "center.name: a value of the wrong kind. The tool's description lists the fields.")]
    [InlineData("""[ "A" ]""", "center is an object: { id?, name, description?, address: { line1, city, postal_code, country_code, ... } }.")]
    public async Task SetUp_RefusesACenterTheSaveWouldNotTake(string centerJson, string expected)
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, new { center = JsonDocument.Parse(centerJson).RootElement }, _approved);

        // Assert
        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Equal(expected, result.Error);
        Assert.Empty(data.Writes);
    }

    // The column lengths of a center: what the save would refuse, the plan refuses.
    [Theory]
    [InlineData("id", 129, "A center's id takes at most 128 characters.")]
    [InlineData("name", 129, "name takes at most 128 characters.")]
    [InlineData("postal_code", 33, "address.postal_code takes at most 32 characters.")]
    public async Task SetUp_RefusesATextLongerThanItsColumn(string field, int length, string expected)
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);
        var text = new string('x', length);
        var center = field switch
        {
            "id" => (object)new { id = text, name = "A", address = _dallas },
            "name" => new { name = text, address = _dallas },
            _ => new { name = "A", address = new { line1 = "1 Road", city = "B", postal_code = text, country_code = "USA" } },
        };

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, new { center }, _approved);

        // Assert
        Assert.Equal(expected, result.Error);
    }

    // A platform without regions for a country takes any region text.
    [Fact]
    public async Task SetUp_ARegionOfACountryWithoutPlatformRegions_IsKeptAsWritten()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);
        var address = new { line1 = "1 Ring", city = "Munich", region = "Bayern", postal_code = "80331", country_code = "DEU" };

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, new { center = new { id = "dist-a", name = "Dist A", address } }, _approved);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        var center = data.Centers.Single(x => x.Id == "dist-a");
        Assert.Equal(("Bayern", (string)null, "Germany"), (center.Address.RegionName, center.Address.RegionId, center.Address.CountryName));
        // An id that names no center creates the center with it.
        Assert.Equal(("create", "dist-a"), (result.Json.GetProperty("action").GetString(), result.Json.GetProperty("object_id").GetString()));
        Assert.Equal(["save center dist-a Dist A"], data.Writes);
    }

    // A region belongs to its country: a center moved to another country loses the old country's region, and the preview
    // says so; a region the call names is the center's new one.
    [Theory]
    [InlineData(null, "address.region: Texas -> null", null)]
    [InlineData("Bayern", "address.region: Texas -> Bayern", "Bayern")]
    public async Task SetUp_AnotherCountry_ClearsTheOldCountrysRegion_UnlessTheCallNamesOne(string region, string expectedChange, string expectedRegion)
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.Centers[0].Address.RegionId = "TX";
        data.Centers[0].Address.RegionName = "Texas";
        await using var harness = CreateHarness(data);
        var arguments = new { center = new { id = MainCenter, address = new { country_code = "DEU", region } } };

        // Act
        var dryRun = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, arguments);
        var approved = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, arguments, _approved);

        // Assert
        Assert.Equal(["address.country_code: USA -> DEU", expectedChange], ChangesWithFrom(dryRun.Json));
        Assert.True(approved.Succeeded, approved.Error);
        var address = data.Centers.Single(x => x.Id == MainCenter).Address;
        Assert.Equal(("DEU", "Germany", (string)null, expectedRegion),
            (address.CountryCode, address.CountryName, address.RegionId, address.RegionName));
    }

    // A country code in another case is the same country: the region stays.
    [Fact]
    public async Task SetUp_TheSameCountryInAnotherCase_KeepsTheRegion()
    {
        // Arrange
        var data = new InventorySetupTestData();
        var stored = data.Centers[0].Address;
        (stored.CountryCode, stored.RegionId, stored.RegionName) = ("usa", "TX", "Texas");
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, new { center = new { id = MainCenter, address = new { country_code = "USA" } } }, _approved);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(["address.country_code: usa -> USA"], ChangesWithFrom(result.Json));
        var address = data.Centers.Single(x => x.Id == MainCenter).Address;
        Assert.Equal(("USA", "TX", "Texas"), (address.CountryCode, address.RegionId, address.RegionName));
    }

    // An existing center changes in the fields the call names; the change reaches every store that sells from it, which the
    // approved run counts.
    [Fact]
    public async Task SetUp_AnExistingCenter_ChangesTheNamedFieldsOnly_AndCountsTheStoresItReaches()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, new { center = new { id = " fc-extra ", address = new { phone = "555-0100" } } }, _approved);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(["address.phone: 555-0100"], Changes(result.Json));
        var center = data.Centers.Single(x => x.Id == ExtraCenter);
        Assert.Equal(("New York Branch", "5 Broadway", "555-0100"), (center.Name, center.Address.Line1, center.Address.Phone));
        Assert.Equal("3 stores", result.Json.GetProperty("sold_by").GetString());
        Assert.Equal(["The change reaches every store that sells from the center: 3 stores."], Warnings(result.Json));
        Assert.StartsWith("save_products sets the products' stock in this center", result.Json.GetProperty("next_step").GetString());
    }

    // The approved run runs as the approver, and its answer is kept for the requester (get_pending_change): it names no
    // store, as the requester may not read the stores the approver reads. The requester's dry run names the ones it reads.
    [Fact]
    public async Task SetUp_TheApprovedRun_CountsTheStores_AsItsAnswerIsKeptForTheRequester()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);
        var arguments = new { center = new { id = MainCenter, address = new { phone = "555-0100" } } };

        // Act
        var requested = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, arguments);
        var approved = await CallAsync(harness, ApproverOfStoresXAndY(), SetUp, arguments, _approved);

        // Assert
        Assert.Equal(McpToolCallOutcome.PendingApproval, requested.Outcome);
        Assert.Equal("Store X (main) and 1 other store", requested.Json.GetProperty("sold_by").GetString());
        Assert.Equal(["The change reaches every store that sells from the center: Store X (main) and 1 other store."], Warnings(requested.Json));
        Assert.True(approved.Succeeded, approved.Error);
        Assert.Equal("2 stores", approved.Json.GetProperty("sold_by").GetString());
        Assert.Equal(["The change reaches every store that sells from the center: 2 stores."], Warnings(approved.Json));
    }

    [Fact]
    public async Task SetUp_EmptyText_ClearsAnOptionalField()
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.Centers[0].Description = "Old";
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, new { center = new { id = MainCenter, description = "" } }, _approved);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Null(data.Centers.Single(x => x.Id == MainCenter).Description);
        var change = result.Json.GetProperty("changes")[0];
        // A null may be left out of the answer.
        var to = change.TryGetProperty("to", out var value) ? value.ValueKind : JsonValueKind.Null;
        Assert.Equal(("description", "Old", JsonValueKind.Null), (change.GetProperty("field").GetString(), change.GetProperty("from").GetString(), to));
    }

    [Fact]
    public async Task SetUp_ANewCenterNamedLikeAnother_IsWarned()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, new { center = new { name = "Chicago Branch", address = _dallas } });

        // Assert
        Assert.Equal(["Another fulfillment center is named 'Chicago Branch': 'fc-main'."], Warnings(result.Json));
    }

    // Every center is read, so a name found among more than a page of names that contain it is warned too, in any case.
    [Theory]
    [InlineData("Branch")]
    [InlineData("branch")]
    public async Task SetUp_ANewCenterNamedLikeAnother_IsWarned_AmongManyNamesThatContainIt(string name)
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.Centers.Add(new FulfillmentCenter { Id = "fc-branch", Name = "Branch" });
        data.Centers.AddRange(Enumerable.Range(1, 10).Select(x => new FulfillmentCenter { Id = $"fc-a{x:00}", Name = $"A{x:00} Branch" }));
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, new { center = new { name, address = _dallas } });

        // Assert
        Assert.Equal(["Another fulfillment center is named 'Branch': 'fc-branch'."], Warnings(result.Json));
    }

    // Linking as main replaces the store's main center: its stock stops counting for the store, so the preview says so.
    [Fact]
    public async Task SetUp_LinkMain_ReplacesTheStoresMainCenter_AndWarns()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, LinkerOfStoreX(), SetUp, new { center = new { id = FarCenter }, store_id = StoreX, link = " MAIN " }, _approved);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(["store.store-x.main_fulfillment_center_id: fc-main -> fc-far"], ChangesWithFrom(result.Json));
        Assert.Equal(["Store 'store-x' sold from 'Chicago Branch' as its main center: its stock stops counting for the store's customers, unless " +
            "the center is linked to the store again as an additional one."], Warnings(result.Json));
        Assert.Equal(["save store store-x main fc-far additional fc-extra"], data.Writes);
    }

    [Fact]
    public async Task SetUp_LinkAdditional_AddsTheCenterToTheStoresOthers()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, LinkerOfStoreX(), SetUp, new { center = new { id = FarCenter }, store_id = StoreX, link = "additional" }, _approved);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(["store.store-x.additional_fulfillment_center_ids: [\"fc-extra\"] -> [\"fc-extra\",\"fc-far\"]"], ChangesWithFrom(result.Json));
        Assert.Empty(Warnings(result.Json));
        Assert.Equal(["save store store-x main fc-main additional fc-extra, fc-far"], data.Writes);
    }

    // A new center gets its id when it is saved: the store is linked to that id, and the answer names it.
    [Fact]
    public async Task SetUp_ANewCenterLinkedToAStore_TheStoreGetsItsSavedId()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, LinkerOfStoreX(), SetUp, new { center = new { name = "Dallas Branch", address = _dallas }, store_id = StoreX, link = "main" },
            _approved);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(["save center fc-new-5 Dallas Branch", "save store store-x main fc-new-5 additional fc-extra"], data.Writes);
        Assert.Contains("store.store-x.main_fulfillment_center_id: fc-main -> fc-new-5", ChangesWithFrom(result.Json));
    }

    // The store a call links sells from the center after the change: the answer names it, also for a new center, and
    // the approved run's answer counts it.
    [Fact]
    public async Task SetUp_ANewCenterLinkedToAStore_IsSoldByThatStore()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);
        var arguments = new { center = new { name = "Dallas Branch", address = _dallas }, store_id = StoreX, link = "main" };

        // Act
        var requested = await CallAsync(harness, LinkerOfStoreX(), SetUp, arguments);
        var approved = await CallAsync(harness, LinkerOfStoreX(), SetUp, arguments, _approved);

        // Assert
        Assert.Equal("Store X (main, linked by this change)", requested.Json.GetProperty("sold_by").GetString());
        Assert.DoesNotContain(Warnings(requested.Json), x => x.StartsWith("The change reaches", StringComparison.Ordinal));
        Assert.Equal("1 store", approved.EnsureSucceeded().Json.GetProperty("sold_by").GetString());
    }

    // A store that sells from the center already and gets another link counts once, with the link the call gives it.
    [Fact]
    public async Task SetUp_ANewLinkOfAStoreThatSellsFromTheCenter_NamesTheStoreOnce()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, LinkerOfStoreX(), SetUp, new { center = new { id = ExtraCenter }, store_id = StoreX, link = "main" });

        // Assert
        Assert.Equal("Store X (main, linked by this change) and 2 other stores", result.Json.GetProperty("sold_by").GetString());
    }

    // Design section 9: linking changes the store, which the catalog manager's role may not.
    [Fact]
    public async Task SetUp_LinkWithoutStoreUpdate_IsRefused_NamingTheStoreSetup()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, CenterManagerOfStoreX(), SetUp, new { center = new { id = FarCenter }, store_id = StoreX, link = "main" });

        // Assert
        Assert.Equal(McpToolCallOutcome.Forbidden, result.Outcome);
        Assert.Equal("Linking a center changes the store: it needs store:update for store 'store-x'. A store administrator links it with " +
            "apply_store_setup, basics.main_fulfillment_center_id.", result.Error);
        Assert.Empty(data.Writes);
    }

    [Theory]
    [InlineData(null, "main", "link needs store_id: the store the center serves.")]
    [InlineData(StoreX, null, "store_id needs link: main or additional, how the center serves the store.")]
    [InlineData(StoreX, "primary", "store_id needs link: main or additional, how the center serves the store.")]
    public async Task SetUp_AStoreAndALink_GoTogether(string storeId, string link, string expected)
    {
        // Arrange
        await using var harness = CreateHarness(new InventorySetupTestData());

        // Act
        var result = await CallAsync(harness, LinkerOfStoreX(), SetUp, new { center = new { id = FarCenter, name = "Far" }, store_id = storeId, link });

        // Assert
        Assert.Equal(expected, result.Error);
    }

    // A center still linked as an additional one keeps counting for the store: nothing to warn.
    [Fact]
    public async Task SetUp_LinkMain_ThePreviousMainStillAdditional_IsNotWarned()
    {
        // Arrange
        var data = new InventorySetupTestData();
        data.Stores[0].AdditionalFulfillmentCenterIds = [ExtraCenter, MainCenter];
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, LinkerOfStoreX(), SetUp, new { center = new { id = FarCenter }, store_id = StoreX, link = "main" });

        // Assert
        Assert.Equal(McpToolCallOutcome.PendingApproval, result.Outcome);
        Assert.Empty(Warnings(result.Json));
    }

    // Linking changes the store, not the center: the center's other stores are not reached.
    [Fact]
    public async Task SetUp_LinkingACenterOtherStoresUse_WarnsNothingAboutThem()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, LinkerOfStoreX(), SetUp, new { center = new { id = OtherCenter }, store_id = StoreX, link = "additional" });

        // Assert
        Assert.Equal("Store X (additional, linked by this change) and 1 other store", result.Json.GetProperty("sold_by").GetString());
        Assert.Empty(Warnings(result.Json));
    }

    // A change made to the store since the plan is kept: the store is read again before its save.
    [Fact]
    public async Task SetUp_TheStore_IsReadAgainBeforeItsSave()
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);
        var planner = harness.Services.GetRequiredService<FulfillmentCenterPlanner>();
        var plan = await planner.PlanAsync(LinkerOfStoreX(), new FulfillmentCenterInput { Id = FarCenter }, data.GetStore(StoreX), "additional", isApprovedRun: true);
        data.Stores[0].Name = "Store X, renamed";

        // Act
        await planner.ApplyAsync(plan);

        // Assert
        Assert.Equal("Store X, renamed", data.Stores[0].Name);
        Assert.Equal([ExtraCenter, FarCenter], data.Stores[0].AdditionalFulfillmentCenterIds);
    }

    // The center is saved before the link: a link that fails says so, and the same call repeated links it.
    [Fact]
    public async Task SetUp_ALinkThatFailsAfterTheCenterIsSaved_SaysTheCenterIsSaved()
    {
        // Arrange
        var data = new InventorySetupTestData { FailStoreSaves = true };
        await using var harness = CreateHarness(data);

        // Act
        var result = await CallAsync(harness, LinkerOfStoreX(), SetUp, new { center = new { name = "Dallas Branch", address = _dallas }, store_id = StoreX, link = "main" },
            _approved);

        // Assert
        Assert.Equal(McpToolCallOutcome.Failed, result.Outcome);
        Assert.Equal("Fulfillment center 'Dallas Branch' was saved with id 'fc-new-5', but linking it to store 'store-x' failed. Repeat the call with " +
            "that id to link it: the center's fields are saved already.", result.Error);
        Assert.Equal(["save center fc-new-5 Dallas Branch"], data.Writes);
    }

    [Theory]
    [InlineData(MainCenter, null, null, "Nothing to change: fulfillment center 'Chicago Branch' already has these values.")]
    [InlineData(MainCenter, StoreX, "main",
        "Nothing to change: fulfillment center 'Chicago Branch' already has these values, and store 'store-x' sells from it already.")]
    [InlineData(MainCenter, StoreX, "additional",
        "Nothing to change: fulfillment center 'Chicago Branch' already has these values, and store 'store-x' sells from it already.")]
    [InlineData(ExtraCenter, StoreX, "additional",
        "Nothing to change: fulfillment center 'New York Branch' already has these values, and store 'store-x' sells from it already.")]
    public async Task SetUp_NothingToChange_IsRefused(string centerId, string storeId, string link, string expected)
    {
        // Arrange
        var data = new InventorySetupTestData();
        await using var harness = CreateHarness(data);
        var name = data.Centers.Single(x => x.Id == centerId).Name;

        // Act
        var result = await CallAsync(harness, LinkerOfStoreX(), SetUp, new { center = new { id = centerId, name }, store_id = storeId, link });

        // Assert
        Assert.Equal(expected, result.Error);
    }

    // Every call as the test runs it: cancelled when the test is.
    private static Task<McpToolCallResult> CallAsync(McpToolHarness harness, ClaimsPrincipal user, string tool, object arguments = null,
        McpToolCallOptions options = null)
    {
        return harness.CallAsync(user, tool, arguments, options, TestContext.Current.CancellationToken);
    }

    private static ClaimsPrincipal LinkerOfStoreX()
    {
        return CenterManagerOfStoreX().WithScopedPermission("store:update", "StoreSelectedScope", StoreX);
    }

    // An approver who manages the centers and reads the stores X and Y.
    private static ClaimsPrincipal ApproverOfStoresXAndY()
    {
        return McpTestUser.Create("approver")
            .WithPermissions("inventory:fulfillment:read", "inventory:fulfillment:edit", "mcp:approve")
            .WithScopedPermission("store:read", "StoreSelectedScope", StoreX, StoreY);
    }

    private static string[] Names(JsonElement page)
    {
        return page.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray();
    }

    // "store-x main | 1": the stores named, then how many others.
    private static string DescribeStores(JsonElement row)
    {
        var stores = row.GetProperty("stores").EnumerateArray().Select(x => $"{x.GetProperty("store_id").GetString()} {x.GetProperty("link").GetString()} ");

        return $"{string.Concat(stores)}| {row.GetProperty("other_stores").GetInt32()}";
    }

    // "name: Dallas Branch": each change's field and new value.
    private static string[] Changes(JsonElement preview)
    {
        return preview.GetProperty("changes").EnumerateArray().Select(x => $"{x.GetProperty("field").GetString()}: {Text(x, "to")}").ToArray();
    }

    private static string[] ChangesWithFrom(JsonElement preview)
    {
        return preview.GetProperty("changes").EnumerateArray()
            .Select(x => $"{x.GetProperty("field").GetString()}: {Text(x, "from")} -> {Text(x, "to")}")
            .ToArray();
    }

    private static string[] Warnings(JsonElement preview)
    {
        return preview.GetProperty("warnings").EnumerateArray().Select(x => x.GetString()).ToArray();
    }

    // A value of a change; a null one is left out of the answer.
    private static string Text(JsonElement change, string name)
    {
        if (!change.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return "null";
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
    }
}
