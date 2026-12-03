using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Model.Search;
using VirtoCommerce.StoreModule.Core.Services;

namespace VirtoCommerce.InventoryModule.Data.MCP;

// The fulfillment centers a store sells from, as the storefront counts stock: the store's main center and its additional
// ones (X-Catalog's ExpProduct.ApplyStoreInventories, X-Cart's CartProduct.ApplyInventories). Its returns centers do not
// count. The stock of a product's row, the product check and the fulfillment center tools all use it.
public class StoreCenters(IStoreSearchService storeSearchService)
{
    // The store's main center first, then its additional ones, each once, as the store spells them.
    public virtual IList<string> GetCenterIds(Store store)
    {
        ArgumentNullException.ThrowIfNull(store);

        return new[] { store.MainFulfillmentCenterId }
            .Concat(store.AdditionalFulfillmentCenterIds ?? [])
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // The store's spelling of the center, when the store sells from it; otherwise null.
    public virtual string FindCenterId(Store store, string centerId)
    {
        return GetCenterIds(store).FirstOrDefault(x => x.EqualsIgnoreCase(centerId?.Trim()));
    }

    public virtual bool IsMainCenter(Store store, string centerId)
    {
        ArgumentNullException.ThrowIfNull(store);

        return !string.IsNullOrEmpty(centerId) && centerId.EqualsIgnoreCase(store.MainFulfillmentCenterId);
    }

    // The stores that sell from each of the centers, as their main or an additional center, by center id. Every store
    // counts, whoever reads the answer: a center's stock reaches them all. The stores are cached instances: read them, never
    // change them.
    public virtual async Task<IDictionary<string, IList<Store>>> GetStoresByCenterAsync(IList<string> centerIds)
    {
        ArgumentNullException.ThrowIfNull(centerIds);

        var result = new Dictionary<string, IList<Store>>(StringComparer.OrdinalIgnoreCase);
        var ids = centerIds.Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        if (ids.Count == 0)
        {
            return result;
        }

        // The search also finds a store whose returns center is one of them: only the main and additional ones count.
        var criteria = AbstractTypeFactory<StoreSearchCriteria>.TryCreateInstance();
        criteria.FulfillmentCenterIds = ids.ToArray();
        var stores = await storeSearchService.SearchAllNoCloneAsync(criteria);

        foreach (var id in ids)
        {
            result[id] = stores.Where(x => GetCenterIds(x).ContainsIgnoreCase(id)).ToList();
        }

        return result;
    }
}
