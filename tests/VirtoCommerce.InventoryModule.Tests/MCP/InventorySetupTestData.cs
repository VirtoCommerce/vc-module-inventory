using System.Collections.Generic;
using System.Linq;
using VirtoCommerce.CatalogModule.Core.Model;
using VirtoCommerce.InventoryModule.Core.Model;
using VirtoCommerce.InventoryModule.Core.Model.Search;
using VirtoCommerce.StoreModule.Core.Model;

namespace VirtoCommerce.InventoryModule.Tests.MCP;

// The data of the inventory setup tests. Centers: Chicago Branch (main) and New York Branch (extra) serve the store X; Los
// Angeles Branch (other) is the store Y's main center, and Y sells from Chicago too; Tennessee Branch (far) serves no store.
// The store Z sells from no center (Chicago is only its returns center), the store W names a main center that does not
// exist, and the store V has only an additional center. Each test adds the stock it needs.
public class InventorySetupTestData
{
    public const string StoreX = "store-x";
    public const string StoreY = "store-y";
    public const string StoreZ = "store-z";
    public const string StoreW = "store-w";
    public const string StoreV = "store-v";

    public const string MainCenter = "fc-main";
    public const string ExtraCenter = "fc-extra";
    public const string OtherCenter = "fc-other";
    public const string FarCenter = "fc-far";
    public const string MissingCenter = "fc-missing";

    public const string CatalogX = "catalog-x";

    public List<Store> Stores { get; } =
    [
        new() { Id = StoreX, Name = "Store X", Catalog = CatalogX, MainFulfillmentCenterId = MainCenter, AdditionalFulfillmentCenterIds = [ExtraCenter], ReturnsFulfillmentCenterIds = [] },
        new() { Id = StoreY, Name = "Store Y", Catalog = CatalogX, MainFulfillmentCenterId = OtherCenter, AdditionalFulfillmentCenterIds = [MainCenter], ReturnsFulfillmentCenterIds = [] },
        new() { Id = StoreZ, Name = "Store Z", Catalog = CatalogX, AdditionalFulfillmentCenterIds = [], ReturnsFulfillmentCenterIds = [MainCenter] },
        new() { Id = StoreW, Name = "Store W", Catalog = CatalogX, MainFulfillmentCenterId = MissingCenter, AdditionalFulfillmentCenterIds = [ExtraCenter], ReturnsFulfillmentCenterIds = [] },
        new() { Id = StoreV, Name = "Store V", Catalog = CatalogX, AdditionalFulfillmentCenterIds = [ExtraCenter], ReturnsFulfillmentCenterIds = [] },
    ];

    public List<FulfillmentCenter> Centers { get; } =
    [
        CreateCenter(MainCenter, "Chicago Branch", "1 Wacker Dr", "Chicago", "60601", "USA", "United States"),
        CreateCenter(ExtraCenter, "New York Branch", "5 Broadway", "New York", "10004", "USA", "United States"),
        CreateCenter(OtherCenter, "Los Angeles Branch", "7 Main St", "Los Angeles", "90012", "USA", "United States"),
        CreateCenter(FarCenter, "Tennessee Branch", "9 Elm St", "Nashville", "37201", "USA", "United States"),
    ];

    public List<InventoryInfo> Inventories { get; } = [];

    // Every write the services were asked for, in order: "save stock p1 fc-main 60", "save center Dallas Branch".
    public List<string> Writes { get; } = [];

    // How the stock was searched, in order.
    public List<InventorySearchCriteria> StockSearches { get; } = [];

    // How many times centers were read by their ids.
    public int CenterReads { get; set; }

    // The store save fails, as a database that refuses the store would.
    public bool FailStoreSaves { get; set; }

    public Store GetStore(string id)
    {
        return (Store)Stores.First(x => x.Id == id).Clone();
    }

    public InventoryInfo AddStock(string productId, string centerId, long inStock, long reserved = 0, bool backorder = false, bool preorder = false)
    {
        var stock = new InventoryInfo
        {
            Id = $"stock-{Inventories.Count + 1}",
            ProductId = productId,
            FulfillmentCenterId = centerId,
            InStockQuantity = inStock,
            ReservedQuantity = reserved,
            AllowBackorder = backorder,
            AllowPreorder = preorder,
        };
        Inventories.Add(stock);

        return stock;
    }

    public InventoryInfo FindStock(string productId, string centerId)
    {
        return Inventories.FirstOrDefault(x => x.ProductId == productId && x.FulfillmentCenterId == centerId);
    }

    public static CatalogProduct Product(string id, bool? tracksStock = true, int? minQuantity = null)
    {
        return new CatalogProduct { Id = id, Code = $"SKU-{id}", Name = $"Product {id}", CatalogId = CatalogX, TrackInventory = tracksStock, MinQuantity = minQuantity };
    }

    private static FulfillmentCenter CreateCenter(string id, string name, string line1, string city, string postalCode, string countryCode, string countryName)
    {
        return new FulfillmentCenter
        {
            Id = id,
            Name = name,
            Address = new Address { Line1 = line1, City = city, PostalCode = postalCode, CountryCode = countryCode, CountryName = countryName },
        };
    }
}
