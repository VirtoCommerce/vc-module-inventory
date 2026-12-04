using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VirtoCommerce.InventoryModule.Core.Model;
using VirtoCommerce.InventoryModule.Core.Model.Search;
using VirtoCommerce.InventoryModule.Core.Services;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.MCP.StoreSetup;
using VirtoCommerce.StoreModule.Core.Model;
using InventoryPermissions = VirtoCommerce.InventoryModule.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.InventoryModule.Data.MCP.StoreSetup;

public class InventoryStoreSetupPart(
    IFulfillmentCenterService fulfillmentCenterService,
    IFulfillmentCenterSearchService fulfillmentCenterSearchService,
    IStoreSetupFindings setupFindings)
    : IStoreSetupCheck, IStoreSetupChoices
{
    public const string PartName = "inventory";

    public const string MainCenterField = "basics.main_fulfillment_center_id";
    public const string AdditionalCentersField = "basics.additional_fulfillment_center_ids";

    public static class FindingIds
    {
        public const string NoMainCenter = "inventory-no-main-center";
    }

    public virtual string Name => PartName;

    public virtual string Title => "Inventory";

    // Inventory's permissions cannot be limited to stores.
    public virtual McpSetupPermissions Permissions
    {
        get
        {
            var permissions = AbstractTypeFactory<McpSetupPermissions>.TryCreateInstance();
            permissions.Read = InventoryPermissions.FulfillmentRead;

            return permissions;
        }
    }

    public virtual async Task<IList<McpSetupChoice>> GetChoicesAsync()
    {
        var criteria = AbstractTypeFactory<FulfillmentCenterSearchCriteria>.TryCreateInstance();
        criteria.Sort = nameof(FulfillmentCenter.Name);
        var centers = await fulfillmentCenterSearchService.SearchAllNoCloneAsync(criteria);

        return new[] { MainCenterField, AdditionalCentersField }
            .SelectMany(field => centers.Select(center => CreateChoice(field, center)))
            .ToList();
    }

    public virtual async Task<IList<McpFinding>> CheckAsync(StoreSetupContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var store = context.Store;
        var mainCenterId = store.MainFulfillmentCenterId;

        if (string.IsNullOrEmpty(mainCenterId))
        {
            return [CreateNoMainCenterFinding(store, "The store has no main fulfillment center.")];
        }

        if (await fulfillmentCenterService.GetNoCloneAsync(mainCenterId) == null)
        {
            return [CreateNoMainCenterFinding(store, $"The store's main fulfillment center is '{mainCenterId}', which names no center.")];
        }

        return [];
    }

    protected virtual McpFinding CreateNoMainCenterFinding(Store store, string evidence)
    {
        var additional = store.AdditionalFulfillmentCenterIds?.Where(x => !string.IsNullOrEmpty(x)).ToList() ?? [];

        var finding = setupFindings.ForStore(store, PartName, FindingIds.NoMainCenter, McpFindingSeverities.Warning);
        finding.Title = "The store has no main fulfillment center";
        finding.Why = "The storefront sells a product that tracks its stock only from the store's main and additional centers, and stock " +
            "that names no center goes to the main one.";
        finding.Evidence = additional.Count == 0
            ? $"{evidence} It has no additional center either."
            : $"{evidence} Additional centers: {string.Join(", ", additional)}.";
        finding.Fix = "Choose the store's main fulfillment center among the platform's centers, or create a center first.";

        return finding;
    }

    protected virtual McpSetupChoice CreateChoice(string field, FulfillmentCenter center)
    {
        var choice = AbstractTypeFactory<McpSetupChoice>.TryCreateInstance();
        choice.Field = field;
        choice.Value = center.Id;
        choice.Title = center.Name;
        choice.Description = FormatAddress(center.Address);

        return choice;
    }

    protected virtual string FormatAddress(Address address)
    {
        if (address == null)
        {
            return null;
        }

        var parts = new[] { address.Line1, address.Line2, address.City, address.RegionName, address.PostalCode, address.CountryName ?? address.CountryCode }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToList();

        return parts.Count == 0 ? null : string.Join(", ", parts);
    }
}
