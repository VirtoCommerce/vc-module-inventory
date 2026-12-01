using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VirtoCommerce.CatalogModule.Core.MCP.ProductSetup;
using VirtoCommerce.CatalogModule.Core.Model;
using VirtoCommerce.InventoryModule.Core.MCP.ProductSetup;
using VirtoCommerce.InventoryModule.Core.Model;
using VirtoCommerce.InventoryModule.Core.Model.Search;
using VirtoCommerce.InventoryModule.Core.Services;
using VirtoCommerce.InventoryModule.Data.MCP;
using VirtoCommerce.InventoryModule.Data.MCP.ProductSetup;
using VirtoCommerce.InventoryModule.Data.MCP.StoreSetup;
using VirtoCommerce.InventoryModule.MCP;
using VirtoCommerce.MCP.Core;
using VirtoCommerce.MCP.Core.Services;
using VirtoCommerce.MCP.Testing;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.MCP.StoreSetup;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Model.Search;
using VirtoCommerce.StoreModule.Core.Services;
using static VirtoCommerce.InventoryModule.Tests.MCP.InventorySetupTestData;

namespace VirtoCommerce.InventoryModule.Tests.MCP;

// Inventory's setup parts and tools over the test data: the search services filter and page as the platform's do and
// return copies, the saves write into the data and are logged, and the stock save finds an existing row by its product and
// center, as InventoryServiceImpl does.
public static class InventorySetupTestContext
{
    // The permissions of the catalog manager's role that the fulfillment center tools need (design section 9).
    public static readonly string[] CenterManagerPermissions = ["inventory:fulfillment:read", "inventory:fulfillment:edit", "store:read"];

    // A section is read as Catalog's row reader reads it: the names the agent writes, an unknown field refused.
    public static readonly JsonSerializerOptions ReadOptions = new(McpSerialization.Options)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static StockProductSetupPart CreatePart(InventorySetupTestData data)
    {
        return new StockProductSetupPart(new StoreCenters(CreateStoreSearchService(data)), CreateInventorySearchService(data), CreateInventoryService(data),
            CreateCenterService(data), new ProductSetupFindings());
    }

    public static InventoryStoreSetupPart CreateStorePart(InventorySetupTestData data)
    {
        return new InventoryStoreSetupPart(CreateCenterService(data), CreateCenterSearchService(data), new StoreSetupFindings());
    }

    public static StockProductSection Read(string json)
    {
        return JsonSerializer.Deserialize<StockProductSection>(json, ReadOptions);
    }

    public static ProductSetupRow CreateRow(int number, CatalogProduct product, string stockJson, bool isNew = false)
    {
        var row = new ProductSetupRow { Number = number, Sku = product.Code, Product = product, IsNewProduct = isNew };

        if (stockJson != null)
        {
            row.Sections[StockProductSetupPart.PartName] = Read(stockJson);
        }

        return row;
    }

    public static ProductSetupContext CreateContext(InventorySetupTestData data, string storeId = StoreX, params CatalogProduct[] products)
    {
        return new ProductSetupContext { Store = data.GetStore(storeId), Products = products.ToList() };
    }

    // Plans the rows as the setup service does, and keeps each plan on its row for ApplyAsync.
    public static async Task<IList<StockPartPlan>> PlanAsync(StockProductSetupPart part, ProductSetupContext context, params ProductSetupRow[] rows)
    {
        var plans = await part.PlanAsync(context, rows);

        for (var i = 0; i < rows.Length; i++)
        {
            rows[i].Plans[part.Name] = plans[i];
        }

        return plans.Cast<StockPartPlan>().ToList();
    }

    public static McpToolHarness CreateHarness(InventorySetupTestData data)
    {
        return McpToolHarness.Create<McpAssemblyMarker>(services =>
        {
            services.AddSingleton(CreateStoreSearchService(data));
            services.AddSingleton(CreateStoreService(data));
            services.AddSingleton(CreateCenterService(data));
            services.AddSingleton(CreateCenterSearchService(data));
            services.AddSingleton(CreateCountriesService());
            services.AddSingleton<IMcpPageSizeResolver, FixedPageSizeResolver>();
            services.AddTransient<StoreCenters>();
            services.AddInventoryMcpServices();
        });
    }

    // A manager of the centers who reads only the store X.
    public static McpTestUser CenterManagerOfStoreX()
    {
        return McpTestUser.Create("center-manager-x")
            .WithPermissions("inventory:fulfillment:read", "inventory:fulfillment:edit")
            .WithScopedPermission("store:read", "StoreSelectedScope", StoreX);
    }

    private static IStoreSearchService CreateStoreSearchService(InventorySetupTestData data)
    {
        var service = new Mock<IStoreSearchService>();
        service
            .Setup(x => x.SearchAsync(It.IsAny<StoreSearchCriteria>(), It.IsAny<bool>()))
            .ReturnsAsync((StoreSearchCriteria criteria, bool _) =>
            {
                // As the store search's SQL: the main center, or any center the store links, returns centers included.
                var found = data.Stores
                    .Where(x => criteria.FulfillmentCenterIds.IsNullOrEmpty() ||
                        criteria.FulfillmentCenterIds.Contains(x.MainFulfillmentCenterId) ||
                        (x.AdditionalFulfillmentCenterIds ?? []).Concat(x.ReturnsFulfillmentCenterIds ?? []).Any(criteria.FulfillmentCenterIds.Contains))
                    .ToList();

                return new StoreSearchResult
                {
                    TotalCount = found.Count,
                    Results = found.Skip(criteria.Skip).Take(criteria.Take).Select(x => (Store)x.Clone()).ToList(),
                };
            });

        return service.Object;
    }

    private static IStoreService CreateStoreService(InventorySetupTestData data)
    {
        var service = new Mock<IStoreService>();
        service
            .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync((IList<string> ids, string _, bool _) => data.Stores.Where(x => ids.Contains(x.Id)).Select(x => (Store)x.Clone()).ToList());
        service
            .Setup(x => x.SaveChangesAsync(It.IsAny<IList<Store>>()))
            .Returns((IList<Store> stores) =>
            {
                if (data.FailStoreSaves)
                {
                    throw new InvalidOperationException("The store could not be saved.");
                }

                foreach (var store in stores)
                {
                    var index = data.Stores.FindIndex(x => x.Id == store.Id);
                    data.Stores[index] = (Store)store.Clone();
                    data.Writes.Add($"save store {store.Id} main {store.MainFulfillmentCenterId} additional {string.Join(", ", store.AdditionalFulfillmentCenterIds ?? [])}");
                }

                return Task.CompletedTask;
            });

        return service.Object;
    }

    private static IInventorySearchService CreateInventorySearchService(InventorySetupTestData data)
    {
        var service = new Mock<IInventorySearchService>();
        service
            .Setup(x => x.SearchAsync(It.IsAny<InventorySearchCriteria>(), It.IsAny<bool>()))
            .ReturnsAsync((InventorySearchCriteria criteria, bool clone) =>
            {
                if (criteria.Skip == 0)
                {
                    data.StockSearches.Add(criteria);
                }

                var found = data.Inventories
                    .Where(x => criteria.ProductIds.IsNullOrEmpty() || criteria.ProductIds.Contains(x.ProductId))
                    .Where(x => criteria.FulfillmentCenterIds.IsNullOrEmpty() || criteria.FulfillmentCenterIds.Contains(x.FulfillmentCenterId))
                    .ToList();

                return new InventoryInfoSearchResult
                {
                    TotalCount = found.Count,
                    Results = found.Skip(criteria.Skip).Take(criteria.Take).Select(x => clone ? (InventoryInfo)x.Clone() : x).ToList(),
                };
            });

        return service.Object;
    }

    private static IInventoryService CreateInventoryService(InventorySetupTestData data)
    {
        var service = new Mock<IInventoryService>();
        service
            .Setup(x => x.SaveChangesAsync(It.IsAny<IList<InventoryInfo>>()))
            .Returns((IList<InventoryInfo> stocks) =>
            {
                foreach (var stock in stocks)
                {
                    var stored = (InventoryInfo)stock.Clone();
                    // InventoryServiceImpl finds an existing row by its id, else by its product and center.
                    var index = stored.Id != null
                        ? data.Inventories.FindIndex(x => x.Id == stored.Id)
                        : data.Inventories.FindIndex(x => x.ProductId == stored.ProductId && x.FulfillmentCenterId == stored.FulfillmentCenterId);

                    if (index >= 0)
                    {
                        stored.Id = data.Inventories[index].Id;
                        data.Inventories[index] = stored;
                    }
                    else
                    {
                        stored.Id = $"stock-{data.Inventories.Count + 1}";
                        data.Inventories.Add(stored);
                    }
                }

                data.Writes.Add($"save stock {string.Join(", ", stocks.Select(x => $"{x.ProductId} {x.FulfillmentCenterId} {x.InStockQuantity}"))}");
                return Task.CompletedTask;
            });

        return service.Object;
    }

    private static IFulfillmentCenterService CreateCenterService(InventorySetupTestData data)
    {
        var service = new Mock<IFulfillmentCenterService>();
        service
            .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync((IList<string> ids, string _, bool clone) =>
            {
                data.CenterReads++;
                return data.Centers.Where(x => ids.Contains(x.Id)).Select(x => clone ? (FulfillmentCenter)x.Clone() : x).ToList();
            });
        service
            .Setup(x => x.SaveChangesAsync(It.IsAny<IList<FulfillmentCenter>>()))
            .Returns((IList<FulfillmentCenter> centers) =>
            {
                foreach (var center in centers)
                {
                    // The platform gives a new center an id when it is saved.
                    center.Id ??= $"fc-new-{data.Centers.Count + 1}";
                    var index = data.Centers.FindIndex(x => x.Id == center.Id);
                    var stored = (FulfillmentCenter)center.Clone();

                    if (index >= 0)
                    {
                        data.Centers[index] = stored;
                    }
                    else
                    {
                        data.Centers.Add(stored);
                    }

                    data.Writes.Add($"save center {center.Id} {center.Name}");
                }

                return Task.CompletedTask;
            });

        return service.Object;
    }

    private static IFulfillmentCenterSearchService CreateCenterSearchService(InventorySetupTestData data)
    {
        var service = new Mock<IFulfillmentCenterSearchService>();
        service
            .Setup(x => x.SearchAsync(It.IsAny<FulfillmentCenterSearchCriteria>(), It.IsAny<bool>()))
            .ReturnsAsync((FulfillmentCenterSearchCriteria criteria, bool clone) =>
            {
                // As the center search's SQL: the name contains the keyword, in its case; ordered by name.
                var found = data.Centers
                    .Where(x => string.IsNullOrEmpty(criteria.Keyword) || x.Name.Contains(criteria.Keyword, StringComparison.Ordinal))
                    .OrderBy(x => x.Name, StringComparer.Ordinal)
                    .ToList();

                return new FulfillmentCenterSearchResult
                {
                    TotalCount = found.Count,
                    Results = found.Skip(criteria.Skip).Take(criteria.Take).Select(x => clone ? (FulfillmentCenter)x.Clone() : x).ToList(),
                };
            });

        return service.Object;
    }

    // The platform's countries, with regions for the United States only.
    private static ICountriesService CreateCountriesService()
    {
        var service = new Mock<ICountriesService>();
        service
            .Setup(x => x.GetCountriesAsync())
            .ReturnsAsync(new List<Country>
            {
                new() { Id = "USA", Name = "United States" },
                new() { Id = "DEU", Name = "Germany" },
            });
        service
            .Setup(x => x.GetCountryRegionsAsync(It.IsAny<string>()))
            .ReturnsAsync((string countryId) => countryId == "USA"
                ? new List<CountryRegion> { new() { Id = "CA", Name = "California" }, new() { Id = "TX", Name = "Texas" } }
                : new List<CountryRegion>());

        return service.Object;
    }
}
