using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VirtoCommerce.CatalogModule.Core.MCP.ProductSetup;
using VirtoCommerce.CatalogModule.Core.Model;
using VirtoCommerce.InventoryModule.Core.MCP.ProductSetup;
using VirtoCommerce.InventoryModule.Core.Model;
using VirtoCommerce.InventoryModule.Core.Model.Search;
using VirtoCommerce.InventoryModule.Core.Services;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.Model;
using InventoryPermissions = VirtoCommerce.InventoryModule.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.InventoryModule.Data.MCP.ProductSetup;

// Inventory's part of a product as a store sells it, "stock": the product's stock in the store's fulfillment centers, the
// main one and the additional ones (StoreCenters). Its check mirrors the storefront: X-Catalog counts a product that tracks
// its stock as available while the store's centers allow a backorder or a preorder for it, or hold at least one that
// orders have not reserved, and the cart refuses less than its minimum quantity. Inventory cannot call those modules,
// which depend on it, so each rule is a protected virtual method. Inventory registers the part with AddProductSetupPart,
// with or without the MCP module.
public partial class StockProductSetupPart(
    StoreCenters storeCenters,
    IInventorySearchService inventorySearchService,
    IInventoryService inventoryService,
    IFulfillmentCenterService fulfillmentCenterService,
    IProductSetupFindings setupFindings)
    : IProductSetupState, IProductSetupCheck, IProductSetupSection
{
    public const string PartName = "stock";

    // The largest quantity in stock a save takes. The Inventory table's column holds more, but the product index
    // (ProductAvailabilityDocumentBuilder) and the storefront's promotions (X-Catalog's ProductPromoEntry) read a product's
    // stock as an int: a larger quantity would be indexed, and seen by promotions, as a negative number.
    public const long MaxQuantity = int.MaxValue;

    // Stock rows per search page: at the criteria's default of 20, every 20 rows would cost a search, a count and a load.
    private const int SearchPageSize = 1000;

    public static class FindingIds
    {
        public const string None = "stock-none";
        public const string BelowMinQuantity = "stock-below-min-quantity";
        public const string InOtherCenters = "stock-in-other-centers";
    }

    public virtual string Name => PartName;

    public virtual string Title => "Stock";

    // Inventory's permissions cannot be limited, so they count only when granted globally. The stock API saves new stock
    // with inventory:update, so a row of a new product names it too.
    public virtual McpSetupPermissions Permissions
    {
        get
        {
            var permissions = AbstractTypeFactory<McpSetupPermissions>.TryCreateInstance();
            permissions.Read = InventoryPermissions.Read;
            permissions.Update = InventoryPermissions.Update;
            permissions.Create = InventoryPermissions.Update;

            return permissions;
        }
    }

    public virtual Type SectionType => typeof(StockProductSection);

    // Each product's stock in the store's centers, in the section's shape: the main center first, each entry naming its
    // center. Sent back in a row, it changes nothing.
    public virtual async Task<IDictionary<string, object>> GetStatesAsync(ProductSetupContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var productIds = context.Products.Select(x => x.Id).Where(x => !string.IsNullOrEmpty(x)).ToList();
        var centerIds = storeCenters.GetCenterIds(context.Store);

        if (productIds.Count == 0 || centerIds.Count == 0)
        {
            return result;
        }

        var rows = await SearchRowsAsync(productIds, centerIds, clone: false);

        foreach (var productId in productIds)
        {
            var section = AbstractTypeFactory<StockProductSection>.TryCreateInstance();

            foreach (var centerId in centerIds)
            {
                var row = FindRow(rows, productId, centerId);
                if (row != null)
                {
                    section.Centers.Add(CreateStateEntry(centerId, row));
                }
            }

            if (section.Centers.Count > 0)
            {
                result[productId] = section;
            }
        }

        return result;
    }

    // What keeps each product that tracks its stock from being bought for want of stock in the store's centers. One search
    // reads the products' stock in every center, so stock held only elsewhere is found too.
    public virtual async Task<IList<McpFinding>> CheckAsync(ProductSetupContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var findings = new List<McpFinding>();
        var products = context.Products.Where(TracksStock).ToList();

        if (products.Count == 0)
        {
            return findings;
        }

        var centerIds = storeCenters.GetCenterIds(context.Store);
        var rows = await SearchRowsAsync(products.Select(x => x.Id).ToList(), centerIds: null, clone: false);
        var names = await GetCenterNamesAsync(centerIds.Concat(rows.Select(x => x.FulfillmentCenterId)).ToList());

        foreach (var product in products)
        {
            var productRows = rows.Where(x => x.ProductId.EqualsIgnoreCase(product.Id)).ToList();
            var storeRows = productRows.Where(x => centerIds.ContainsIgnoreCase(x.FulfillmentCenterId)).ToList();
            var otherRows = productRows.Where(x => !centerIds.ContainsIgnoreCase(x.FulfillmentCenterId) && GetAvailable(x) > 0).ToList();
            var productFindings = new[]
            {
                CheckNone(context.Store, product, centerIds, storeRows, names),
                CheckMinQuantity(context.Store, product, storeRows),
                CheckOtherCenters(context.Store, product, centerIds, storeRows, otherRows, names),
            };

            findings.AddRange(productFindings.Where(x => x != null));
        }

        return findings;
    }

    // The storefront checks stock only for a product that tracks it; a product saved without the flag does not.
    protected virtual bool TracksStock(CatalogProduct product)
    {
        return product.TrackInventory == true;
    }

    // Nothing to sell in the store's centers, and no backorder or preorder there: the storefront shows the product as out
    // of stock, and the cart refuses it (PRODUCT_FFC_QTY).
    protected virtual McpFinding CheckNone(Store store, CatalogProduct product, IList<string> centerIds, IList<InventoryInfo> storeRows, IDictionary<string, string> names)
    {
        if (AllowsOrdersWithoutStock(storeRows) || GetAvailable(storeRows) >= 1)
        {
            return null;
        }

        var finding = CreateFinding(product, FindingIds.None, McpFindingSeverities.Critical);
        finding.Title = "The product is out of stock in the store's fulfillment centers";
        finding.Why = "The product tracks its stock: the storefront sells it only while the store's centers hold some that orders have " +
            "not reserved, or allow a backorder or a preorder.";
        finding.Evidence = centerIds.Count == 0
            ? "The store sells from no fulfillment center."
            : $"The store's centers: {FormatStoreCenters(store, centerIds, storeRows, names)}.";
        finding.Fix = centerIds.Count == 0
            ? "A store administrator links a fulfillment center to the store; then set the product's stock there."
            : "Set the product's stock in one of the store's centers, or stop tracking its stock.";

        return finding;
    }

    // Some to sell, but less than the product's minimum quantity: the cart refuses the minimum quantity
    // (PRODUCT_MIN_QTY_NOT_AVAILABLE), unless the one row it judges the product by allows a backorder or a preorder.
    protected virtual McpFinding CheckMinQuantity(Store store, CatalogProduct product, IList<InventoryInfo> storeRows)
    {
        var available = GetAvailable(storeRows);

        if (!(product.MinQuantity > 0) || available < 1 || available >= product.MinQuantity)
        {
            return null;
        }

        var cartRow = SelectCartRow(store, storeRows);

        if (cartRow == null || AllowsOrdersWithoutStock([cartRow]))
        {
            return null;
        }

        var finding = CreateFinding(product, FindingIds.BelowMinQuantity, McpFindingSeverities.Warning);
        finding.Title = "The store's centers hold less of the product than its minimum quantity";
        finding.Why = "The cart refuses the product while less than its minimum quantity is available.";
        finding.Evidence = $"Available in the store's centers: {available}. Minimum quantity: {product.MinQuantity}.";
        finding.Fix = "Raise the product's stock in the store's centers to its minimum quantity, or lower the minimum quantity.";

        return finding;
    }

    // Stock held only by centers the store does not sell from: the storefront counts only the store's own centers, so the
    // product looks out of stock although stock exists, unless the store's centers allow a backorder or a preorder.
    protected virtual McpFinding CheckOtherCenters(Store store, CatalogProduct product, IList<string> centerIds, IList<InventoryInfo> storeRows,
        IList<InventoryInfo> otherRows, IDictionary<string, string> names)
    {
        if (otherRows.Count == 0 || AllowsOrdersWithoutStock(storeRows) || GetAvailable(storeRows) >= 1)
        {
            return null;
        }

        var held = string.Join(", ", otherRows
            .OrderBy(x => GetCenterName(x.FulfillmentCenterId, names), StringComparer.OrdinalIgnoreCase)
            .Select(x => $"{FormatCenter(x.FulfillmentCenterId, names)}: {GetAvailable(x)}"));

        var finding = CreateFinding(product, FindingIds.InOtherCenters, McpFindingSeverities.Warning);
        finding.Title = "Only fulfillment centers the store does not sell from hold the product";
        finding.Why = "The storefront counts only the stock of the store's main and additional centers, so the product looks out of stock.";
        finding.Evidence = $"Available in centers the store does not sell from: {held}. The store's centers: " +
            (centerIds.Count == 0 ? "none" : FormatStoreCenters(store, centerIds, storeRows, names)) + ".";
        finding.Fix = "A store administrator links one of these centers to the store; or set the product's stock in one of the store's centers.";

        return finding;
    }

    // A backorder or a preorder allowed on one of the rows sells the product without stock: X-Catalog looks at every row of
    // the store's centers, the cart at the one row it picks (SelectCartRow).
    protected virtual bool AllowsOrdersWithoutStock(IList<InventoryInfo> rows)
    {
        return rows.Any(x => x.AllowBackorder || x.AllowPreorder);
    }

    // The row the cart judges the product by (X-Cart's CartProduct.ApplyInventories): the main center's while it holds some
    // that orders have not reserved, otherwise the one that holds the most.
    protected virtual InventoryInfo SelectCartRow(Store store, IList<InventoryInfo> storeRows)
    {
        return storeRows.FirstOrDefault(x => storeCenters.IsMainCenter(store, x.FulfillmentCenterId) && GetAvailable(x) > 0)
            ?? storeRows.OrderByDescending(GetAvailable).FirstOrDefault();
    }

    // What orders have not reserved: the storefront's available quantity.
    protected virtual long GetAvailable(InventoryInfo row)
    {
        return Math.Max(0, row.InStockQuantity - row.ReservedQuantity);
    }

    protected virtual long GetAvailable(IList<InventoryInfo> rows)
    {
        return rows.Sum(GetAvailable);
    }

    protected virtual async Task<IList<InventoryInfo>> SearchRowsAsync(IList<string> productIds, IList<string> centerIds, bool clone)
    {
        if (productIds.Count == 0 || centerIds?.Count == 0)
        {
            return [];
        }

        var criteria = AbstractTypeFactory<InventorySearchCriteria>.TryCreateInstance();
        criteria.ProductIds = productIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        criteria.FulfillmentCenterIds = centerIds?.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        criteria.Take = SearchPageSize;

        return await inventorySearchService.SearchAllAsync(criteria, clone);
    }

    // The centers' names by id; a center that does not exist is left out.
    protected virtual async Task<IDictionary<string, string>> GetCenterNamesAsync(IList<string> centerIds)
    {
        var ids = centerIds.Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var centers = ids.Count == 0 ? [] : await fulfillmentCenterService.GetNoCloneAsync(ids);

        return centers.ToDictionary(x => x.Id, x => x.Name, StringComparer.OrdinalIgnoreCase);
    }

    protected virtual InventoryInfo FindRow(IList<InventoryInfo> rows, string productId, string centerId)
    {
        return rows.FirstOrDefault(x => x.ProductId.EqualsIgnoreCase(productId) && x.FulfillmentCenterId.EqualsIgnoreCase(centerId));
    }

    protected virtual StockSectionEntry CreateStateEntry(string centerId, InventoryInfo row)
    {
        var entry = AbstractTypeFactory<StockSectionEntry>.TryCreateInstance();
        entry.Quantity = row.InStockQuantity;
        entry.FulfillmentCenterId = centerId;

        return entry;
    }

    protected virtual McpFinding CreateFinding(CatalogProduct product, string id, string severity)
    {
        return setupFindings.ForProduct(product, Name, id, severity);
    }

    // "Chicago Branch (main): 5 in stock, 5 reserved, New York Branch: no stock".
    protected virtual string FormatStoreCenters(Store store, IList<string> centerIds, IList<InventoryInfo> storeRows, IDictionary<string, string> names)
    {
        return string.Join(", ", centerIds.Select(centerId =>
        {
            var text = storeCenters.IsMainCenter(store, centerId) ? $"{FormatCenter(centerId, names)} (main)" : FormatCenter(centerId, names);
            var row = storeRows.FirstOrDefault(x => x.FulfillmentCenterId.EqualsIgnoreCase(centerId));

            return row == null ? $"{text}: no stock" : $"{text}: {row.InStockQuantity} in stock, {row.ReservedQuantity} reserved";
        }));
    }

    // "Chicago Branch", or the id of a center that does not exist: "'dist-x' (not found)".
    protected static string FormatCenter(string centerId, IDictionary<string, string> names)
    {
        return names.TryGetValue(centerId, out var name) ? name : $"'{centerId}' (not found)";
    }

    protected static string GetCenterName(string centerId, IDictionary<string, string> names)
    {
        return names.TryGetValue(centerId, out var name) ? name : centerId;
    }
}
