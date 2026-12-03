using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VirtoCommerce.CatalogModule.Core.MCP.ProductSetup;
using VirtoCommerce.InventoryModule.Core.MCP.ProductSetup;
using VirtoCommerce.InventoryModule.Core.Model;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.Model;

namespace VirtoCommerce.InventoryModule.Data.MCP.ProductSetup;

// The stock section of product rows, planned and applied. Each entry sets the quantity in stock in one of the store's
// centers, the main one when it names none; a center the store does not sell from is refused, as its stock would not count
// for the store's customers. Centers a row does not name keep their stock, and stock reserved by orders stays as it is.
public partial class StockProductSetupPart
{
    // One plan per row, without side effects; an error refuses its row only.
    public virtual async Task<IList<McpSetupPartPlan>> PlanAsync(ProductSetupContext context, IList<ProductSetupRow> rows)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(rows);

        var store = context.Store;
        var plans = rows.Select(_ => AbstractTypeFactory<StockPartPlan>.TryCreateInstance()).ToList();

        // Rows without a stock section read nothing: most rows of a large call change other parts only.
        if (!rows.Any(x => x.GetSection(Name) is StockProductSection))
        {
            return [.. plans];
        }

        var centerIds = storeCenters.GetCenterIds(store);
        var names = await GetCenterNamesAsync(centerIds);
        var entries = new List<(int Row, string CenterId, long Quantity)>();

        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].GetSection(Name) is StockProductSection section)
            {
                var rowEntries = ReadEntries(store, centerIds, names, section, plans[i]);

                // A section refused for one of its centers refuses the row: nothing of it is planned.
                if (plans[i].Errors.Count == 0)
                {
                    entries.AddRange(rowEntries.Select(x => (i, x.CenterId, x.Quantity)));
                }
            }
        }

        // The current stock of every existing product of the call in the store's centers, in one search.
        var productIds = entries.Where(x => !rows[x.Row].IsNewProduct).Select(x => rows[x.Row].Product.Id).ToList();
        var current = await SearchRowsAsync(productIds, centerIds, clone: false);

        foreach (var (row, centerId, quantity) in entries)
        {
            PlanEntry(rows[row], plans[row], centerId, quantity, current);
        }

        await AddReachWarningsAsync(store, plans, names);

        return [.. plans];
    }

    // Saves the planned quantities on the stock as it is now: a save writes every field of a stock row, and orders may have
    // reserved stock since the plan, so only the quantity in stock is taken from the plan.
    public virtual async Task ApplyAsync(ProductSetupContext context, IList<ProductSetupRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var planned = rows
            .Select(x => x.Plans.TryGetValue(Name, out var plan) ? plan : null)
            .OfType<StockPartPlan>()
            .SelectMany(x => x.Stock)
            .ToList();

        if (planned.Count == 0)
        {
            return;
        }

        var current = await SearchRowsAsync(planned.Select(x => x.ProductId).ToList(), planned.Select(x => x.FulfillmentCenterId).ToList(), clone: true);
        var saved = new List<InventoryInfo>();

        foreach (var stock in planned)
        {
            var row = MergeStock(stock, FindRow(current, stock.ProductId, stock.FulfillmentCenterId));

            if (row != null)
            {
                saved.Add(row);
            }
        }

        if (saved.Count > 0)
        {
            await inventoryService.SaveChangesAsync(saved);
        }
    }

    // The row to save for a planned stock row, or null when there is nothing to save: without a current row, the planned one
    // as it is; otherwise the current row, read again, with the planned quantity in stock.
    protected virtual InventoryInfo MergeStock(InventoryInfo planned, InventoryInfo current)
    {
        if (current == null)
        {
            return planned;
        }

        if (current.InStockQuantity == planned.InStockQuantity)
        {
            return null;
        }

        current.InStockQuantity = planned.InStockQuantity;

        return current;
    }

    // The section's entries with their centers, as the store spells them: the main center when an entry names none, a
    // center the store sells from that exists, one entry per center, a quantity from 0 to MaxQuantity.
    protected virtual IList<(string CenterId, long Quantity)> ReadEntries(Store store, IList<string> centerIds, IDictionary<string, string> names,
        StockProductSection section, StockPartPlan plan)
    {
        var result = new List<(string CenterId, long Quantity)>();

        foreach (var entry in section.Centers ?? [])
        {
            if (entry == null)
            {
                AddError(plan, "A stock entry is an object: { \"quantity\": 60, \"fulfillment_center_id\": \"...\" }.");
                continue;
            }

            var centerId = ResolveCenter(store, centerIds, names, entry, plan);
            if (centerId == null)
            {
                continue;
            }

            var center = DescribeCenter(store, centerId, names);

            if (entry.Quantity == null || entry.Quantity < 0)
            {
                AddError(plan, entry.Quantity == null
                    ? $"The stock in {center} has no quantity: send the quantity in stock."
                    : $"The stock in {center} is {entry.Quantity}: the quantity in stock is 0 or more.");
                continue;
            }

            if (entry.Quantity > MaxQuantity)
            {
                AddError(plan, $"The stock in {center} is {entry.Quantity}: the quantity in stock is at most {MaxQuantity}.");
                continue;
            }

            if (result.Any(x => x.CenterId.EqualsIgnoreCase(centerId)))
            {
                AddError(plan, $"Two quantities for {center}: a row has one per fulfillment center.");
                continue;
            }

            result.Add((centerId, entry.Quantity.Value));
        }

        return result;
    }

    // The store's spelling of the entry's center, or null with the error that refuses the row.
    protected virtual string ResolveCenter(Store store, IList<string> centerIds, IDictionary<string, string> names, StockSectionEntry entry, StockPartPlan plan)
    {
        var named = entry.FulfillmentCenterId.WhiteSpaceToNull()?.Trim();

        if (centerIds.Count == 0)
        {
            AddError(plan, $"Store '{store.Id}' sells from no fulfillment center: a store administrator links one to it in its setup.");
            return null;
        }

        var centerId = named == null ? store.MainFulfillmentCenterId : storeCenters.FindCenterId(store, named);

        if (named == null && string.IsNullOrEmpty(centerId))
        {
            AddError(plan, $"Store '{store.Id}' has no main fulfillment center: name one of its centers in fulfillment_center_id. " +
                $"Its centers: {ListCenters(store, centerIds, names)}.");
            return null;
        }

        if (centerId == null)
        {
            AddError(plan, $"Fulfillment center '{named}' is not one of store '{store.Id}''s centers, so its stock would not count for the " +
                $"store's customers. The store's centers: {ListCenters(store, centerIds, names)}. A store administrator links a center to the " +
                "store in its setup.");
            return null;
        }

        if (!names.ContainsKey(centerId))
        {
            AddError(plan, $"Fulfillment center '{centerId}' of store '{store.Id}' does not exist: a store administrator corrects the store's " +
                "centers in its setup.");
            return null;
        }

        return centerId;
    }

    // An error is the row's once: several entries can meet the same one, such as a store that sells from no center.
    protected virtual void AddError(StockPartPlan plan, string error)
    {
        if (!plan.Errors.Contains(error))
        {
            plan.Errors.Add(error);
        }
    }

    // The new quantity of one center; equal to the current one, nothing changes.
    protected virtual void PlanEntry(ProductSetupRow row, StockPartPlan plan, string centerId, long quantity, IList<InventoryInfo> current)
    {
        var existing = row.IsNewProduct ? null : FindRow(current, row.Product.Id, centerId);

        if (existing?.InStockQuantity == quantity)
        {
            return;
        }

        plan.AddChange($"stock.{centerId}.quantity", existing?.InStockQuantity, quantity);
        plan.RequirePermission(Permissions.Update);
        plan.Stock.Add(CreateStock(row, centerId, quantity));
    }

    // How far each changed center's stock reaches: the stores that sell from it besides this one, counted, as a part does
    // not know who reads the preview.
    protected virtual async Task AddReachWarningsAsync(Store store, IList<StockPartPlan> plans, IDictionary<string, string> names)
    {
        var centerIds = plans.SelectMany(x => x.Stock).Select(x => x.FulfillmentCenterId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        if (centerIds.Count == 0)
        {
            return;
        }

        var storesByCenter = await storeCenters.GetStoresByCenterAsync(centerIds);

        foreach (var plan in plans)
        {
            foreach (var centerId in plan.Stock.Select(x => x.FulfillmentCenterId).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var others = storesByCenter.TryGetValue(centerId, out var stores) ? stores.Count(x => !x.Id.EqualsIgnoreCase(store.Id)) : 0;
                var warning = others switch
                {
                    <= 0 => null,
                    1 => $"The stock of fulfillment center '{GetCenterName(centerId, names)}' counts for this store and 1 other store.",
                    _ => $"The stock of fulfillment center '{GetCenterName(centerId, names)}' counts for this store and {others} other stores.",
                };

                if (warning != null && !plan.Warnings.Contains(warning))
                {
                    plan.Warnings.Add(warning);
                }
            }
        }
    }

    // A new stock row, as the stock API creates one: the quantity in stock, the platform's defaults for the rest.
    protected virtual InventoryInfo CreateStock(ProductSetupRow row, string centerId, long quantity)
    {
        var stock = AbstractTypeFactory<InventoryInfo>.TryCreateInstance();
        stock.ProductId = row.Product.Id;
        stock.FulfillmentCenterId = centerId;
        stock.InStockQuantity = quantity;

        return stock;
    }

    // "the main center 'Chicago Branch'", or "center 'New York Branch'".
    protected virtual string DescribeCenter(Store store, string centerId, IDictionary<string, string> names)
    {
        return storeCenters.IsMainCenter(store, centerId)
            ? $"the main center '{GetCenterName(centerId, names)}'"
            : $"center '{GetCenterName(centerId, names)}'";
    }

    // "'142b...' (Chicago Branch, main), 'c20d...' (New York Branch)".
    protected virtual string ListCenters(Store store, IList<string> centerIds, IDictionary<string, string> names)
    {
        return string.Join(", ", centerIds.Select(centerId =>
        {
            var name = names.TryGetValue(centerId, out var found) ? found : "not found";

            return storeCenters.IsMainCenter(store, centerId) ? $"'{centerId}' ({name}, main)" : $"'{centerId}' ({name})";
        }));
    }
}
