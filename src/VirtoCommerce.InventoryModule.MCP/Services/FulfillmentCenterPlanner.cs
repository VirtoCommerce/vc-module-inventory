using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using VirtoCommerce.InventoryModule.Core.Model;
using VirtoCommerce.InventoryModule.Core.Model.Search;
using VirtoCommerce.InventoryModule.Core.Services;
using VirtoCommerce.InventoryModule.Data.MCP;
using VirtoCommerce.InventoryModule.MCP.Models;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Services;

namespace VirtoCommerce.InventoryModule.MCP.Services;

// set_up_fulfillment_center's rules: the center's fields a call names, checked as the save would check them, and the
// center's link to a store. PlanAsync works on copies and changes nothing; ApplyAsync saves the center, then the store.
public class FulfillmentCenterPlanner(
    InventoryAccess access,
    StoreCenters storeCenters,
    IFulfillmentCenterService fulfillmentCenterService,
    IFulfillmentCenterSearchService fulfillmentCenterSearchService,
    IStoreService storeService,
    ICountriesService countriesService,
    ILogger<FulfillmentCenterPlanner> logger)
{
    public const string MainLink = "main";
    public const string AdditionalLink = "additional";

    // How a change names a new center's id before the save gives it one.
    public const string NewCenterId = "(the new center)";

    // The lengths of the columns a center is saved in: a longer value is refused, as the save would refuse it.
    public const int MaxIdLength = 128;
    public const int MaxNameLength = 128;
    public const int MaxLineLength = 1024;
    public const int MaxCityLength = 128;
    public const int MaxRegionLength = 128;
    public const int MaxPostalCodeLength = 32;
    public const int MaxPhoneLength = 64;
    public const int MaxEmailLength = 256;

    // The center as the call would leave it, and the store's link. Every error of the center is named at once.
    // isApprovedRun: the answer is kept for the requester, so it names no store the requester may not read.
    public virtual async Task<FulfillmentCenterPlan> PlanAsync(ClaimsPrincipal user, FulfillmentCenterInput input, Store store, string link,
        bool isApprovedRun)
    {
        ArgumentNullException.ThrowIfNull(input);

        var errors = new List<string>();
        var plan = AbstractTypeFactory<FulfillmentCenterPlan>.TryCreateInstance();
        plan.IsApprovedRun = isApprovedRun;
        var id = Clean(input.Id);

        if (id?.Length > MaxIdLength)
        {
            throw new McpException($"A center's id takes at most {MaxIdLength} characters.");
        }

        // A copy: the plan changes it in place.
        var existing = id == null ? null : await fulfillmentCenterService.GetByIdAsync(id);
        plan.IsNewCenter = existing == null;
        plan.Center = existing ?? CreateCenter(id);

        PlanFields(plan, input, errors);
        await PlanAddressAsync(plan, input.Address, errors);

        if (errors.Count > 0)
        {
            throw new McpException(string.Join(" ", errors));
        }

        if (store != null)
        {
            await PlanLinkAsync(plan, store, link);
        }

        if (plan.CenterChanges.Count == 0 && plan.StoreChanges.Count == 0)
        {
            throw new McpException(store == null
                ? $"Nothing to change: fulfillment center '{plan.Center.Name}' already has these values."
                : $"Nothing to change: fulfillment center '{plan.Center.Name}' already has these values, and store '{store.Id}' sells from it already.");
        }

        await AddStoresAsync(user, plan);
        await AddNameWarningAsync(plan);

        return plan;
    }

    // The center first, as the store's link names its id: a new center gets it when it is saved. The store is read again
    // before its save, so a change made to it since the plan is kept.
    public virtual async Task ApplyAsync(FulfillmentCenterPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var centerSaved = plan.IsNewCenter || plan.CenterChanges.Count > 0;

        if (centerSaved)
        {
            await fulfillmentCenterService.SaveChangesAsync([plan.Center]);
            NameNewCenter(plan);
        }

        if (plan.Store == null || plan.StoreChanges.Count == 0)
        {
            return;
        }

        try
        {
            var store = await storeService.GetByIdAsync(plan.Store.Id)
                ?? throw new InvalidOperationException($"Store '{plan.Store.Id}' was not found.");

            Link(store, plan.Link, plan.Center.Id);
            await storeService.SaveChangesAsync([store]);
        }
        catch (Exception ex) when (centerSaved)
        {
            // The answer never carries an exception's text: it may hold a trace or a secret.
            logger.LogError(ex, "Fulfillment center {CenterId} was saved, but linking it to store {StoreId} failed", plan.Center.Id, plan.Store.Id);

            throw new McpException($"Fulfillment center '{plan.Center.Name}' was saved with id '{plan.Center.Id}', but linking it to store " +
                $"'{plan.Store.Id}' failed. Repeat the call with that id to link it: the center's fields are saved already.");
        }
    }

    // A saved new center has its id: the changes that named it as "(the new center)" name the id now.
    protected virtual void NameNewCenter(FulfillmentCenterPlan plan)
    {
        foreach (var change in plan.CenterChanges.Concat(plan.StoreChanges))
        {
            if (Equals(change.To, NewCenterId))
            {
                change.To = plan.Center.Id;
            }
            else if (change.To is IList<string> ids && ids.Contains(NewCenterId))
            {
                change.To = ids.Select(x => x == NewCenterId ? plan.Center.Id : x).ToList();
            }
        }
    }

    protected virtual FulfillmentCenter CreateCenter(string id)
    {
        var center = AbstractTypeFactory<FulfillmentCenter>.TryCreateInstance();
        center.Id = id;
        center.Address = AbstractTypeFactory<Address>.TryCreateInstance();

        return center;
    }

    // The center's own fields: a new center needs a name and an address.
    protected virtual void PlanFields(FulfillmentCenterPlan plan, FulfillmentCenterInput input, IList<string> errors)
    {
        var center = plan.Center;

        if (plan.IsNewCenter)
        {
            plan.CenterChanges.Add(CreateChange("id", null, center.Id ?? NewCenterId));
        }

        PlanText(plan, errors, "name", center.Name, input.Name, required: true, MaxNameLength, x => center.Name = x);
        PlanText(plan, errors, "description", center.Description, input.Description, required: false, int.MaxValue, x => center.Description = x);

        if (plan.IsNewCenter && string.IsNullOrEmpty(center.Name) && input.Name == null)
        {
            errors.Add("A new center needs a name.");
        }

        if (plan.IsNewCenter && input.Address == null)
        {
            errors.Add("A new center needs an address: { line1, city, postal_code, country_code }.");
        }
    }

    // The address fields the call names; an address it names must have line1, city, postal_code and country_code after the
    // change.
    protected virtual async Task PlanAddressAsync(FulfillmentCenterPlan plan, FulfillmentCenterAddress requested, IList<string> errors)
    {
        if (requested == null)
        {
            return;
        }

        var address = plan.Center.Address ??= AbstractTypeFactory<Address>.TryCreateInstance();

        PlanText(plan, errors, "address.line1", address.Line1, requested.Line1, required: true, MaxLineLength, x => address.Line1 = x);
        PlanText(plan, errors, "address.line2", address.Line2, requested.Line2, required: false, MaxLineLength, x => address.Line2 = x);
        PlanText(plan, errors, "address.city", address.City, requested.City, required: true, MaxCityLength, x => address.City = x);
        PlanText(plan, errors, "address.postal_code", address.PostalCode, requested.PostalCode, required: true, MaxPostalCodeLength, x => address.PostalCode = x);
        PlanText(plan, errors, "address.phone", address.Phone, requested.Phone, required: false, MaxPhoneLength, x => address.Phone = x);
        PlanText(plan, errors, "address.email", address.Email, requested.Email, required: false, MaxEmailLength, x => address.Email = x);
        var countryCode = address.CountryCode;
        await PlanCountryAsync(plan, errors, address, requested.CountryCode);
        await PlanRegionAsync(plan, errors, address, GetPlannedRegion(requested, countryCode, address));

        // A required field the call names has its own error when it is wrong.
        var missing = new[]
            {
                ("line1", address.Line1, requested.Line1),
                ("city", address.City, requested.City),
                ("postal_code", address.PostalCode, requested.PostalCode),
                ("country_code", address.CountryCode, requested.CountryCode),
            }
            .Where(x => string.IsNullOrWhiteSpace(x.Item2) && x.Item3 == null)
            .Select(x => x.Item1)
            .ToList();

        if (missing.Count > 0)
        {
            errors.Add($"The center's address needs {string.Join(", ", missing)}.");
        }
    }

    // One of the platform's countries, by its ISO 3166-1 alpha-3 code; its name comes from the platform.
    protected virtual async Task PlanCountryAsync(FulfillmentCenterPlan plan, IList<string> errors, Address address, string requested)
    {
        if (requested == null)
        {
            return;
        }

        var code = requested.Trim();

        if (code.Length == 0)
        {
            errors.Add("address.country_code cannot be empty.");
            return;
        }

        var country = (await countriesService.GetCountriesAsync() ?? []).FirstOrDefault(x => x.Id.EqualsIgnoreCase(code));

        if (country == null)
        {
            errors.Add($"Country '{code}' is not one of the platform's countries: send its ISO 3166-1 alpha-3 code, such as USA or DEU.");
            return;
        }

        if (!string.Equals(address.CountryCode, country.Id, StringComparison.Ordinal))
        {
            plan.CenterChanges.Add(CreateChange("address.country_code", Clean(address.CountryCode), country.Id));
            address.CountryCode = country.Id;
            address.CountryName = country.Name;
        }
    }

    // The region to plan: the one the call names. A region belongs to its country, so a call that moves the center to
    // another country and names none clears the old country's region: "".
    protected virtual string GetPlannedRegion(FulfillmentCenterAddress requested, string previousCountryCode, Address address)
    {
        if (requested.Region != null || address.CountryCode.EqualsIgnoreCase(previousCountryCode))
        {
            return requested.Region;
        }

        return string.Empty;
    }

    // One of the platform's regions of the country, by its code or name, when the platform has regions for it; any text
    // otherwise. "" clears it.
    protected virtual async Task PlanRegionAsync(FulfillmentCenterPlan plan, IList<string> errors, Address address, string requested)
    {
        if (requested == null)
        {
            return;
        }

        var text = requested.Trim();
        var (regionId, regionName, error) = text.Length > 0 ? await ResolveRegionAsync(address, text) : (null, null, null);

        if (error != null)
        {
            errors.Add(error);
            return;
        }

        if (!string.Equals(Clean(address.RegionName), regionName, StringComparison.Ordinal) || !string.Equals(Clean(address.RegionId), regionId, StringComparison.Ordinal))
        {
            plan.CenterChanges.Add(CreateChange("address.region", Clean(address.RegionName), regionName));
            address.RegionId = regionId;
            address.RegionName = regionName;
        }
    }

    // The region a text names: one of the platform's regions of the country, by its code or name, when the platform has
    // regions for it, else the text itself. The error says why the text names no region.
    protected virtual async Task<(string Id, string Name, string Error)> ResolveRegionAsync(Address address, string text)
    {
        var regions = string.IsNullOrEmpty(address.CountryCode) ? [] : await countriesService.GetCountryRegionsAsync(address.CountryCode) ?? [];

        if (regions.Count == 0)
        {
            return text.Length > MaxRegionLength ? (null, null, $"address.region takes at most {MaxRegionLength} characters.") : (null, text, null);
        }

        var region = regions.FirstOrDefault(x => x.Id.EqualsIgnoreCase(text) || x.Name.EqualsIgnoreCase(text));

        return region != null
            ? (region.Id, region.Name, null)
            : (null, null, $"Region '{text}' is not one of the platform's regions of {address.CountryName ?? address.CountryCode}: send its code or " +
                $"its name, such as {regions[0].Id} or {regions[0].Name}.");
    }

    // A text field: left out keeps it, "" clears an optional one, and a required one cannot be cleared.
    protected virtual void PlanText(FulfillmentCenterPlan plan, IList<string> errors, string field, string current, string requested, bool required,
        int maxLength, Action<string> set)
    {
        if (requested == null)
        {
            return;
        }

        var value = Clean(requested);

        if (value == null && required)
        {
            errors.Add($"{field} cannot be empty.");
            return;
        }

        if (value?.Length > maxLength)
        {
            errors.Add($"{field} takes at most {maxLength} characters.");
            return;
        }

        if (!string.Equals(Clean(current), value, StringComparison.Ordinal))
        {
            plan.CenterChanges.Add(CreateChange(field, Clean(current), value));
            set(value);
        }
    }

    // The store's link: "main" makes the center the store's main one, "additional" adds it to the store's other centers.
    // A link the store has already changes nothing.
    protected virtual async Task PlanLinkAsync(FulfillmentCenterPlan plan, Store store, string link)
    {
        plan.Link = link;

        if (link == MainLink ? await PlanMainLinkAsync(plan, store) : PlanAdditionalLink(plan, store))
        {
            plan.Store = store;
        }
    }

    // The center becomes the store's main one; false when it is already. The center that was the main one stops counting
    // for the store, unless it is one of its additional centers.
    protected virtual async Task<bool> PlanMainLinkAsync(FulfillmentCenterPlan plan, Store store)
    {
        var centerId = plan.Center.Id;

        if (storeCenters.IsMainCenter(store, centerId))
        {
            return false;
        }

        var additional = store.AdditionalFulfillmentCenterIds?.ToList() ?? [];
        var previous = Clean(store.MainFulfillmentCenterId);
        plan.StoreChanges.Add(CreateChange($"store.{store.Id}.main_fulfillment_center_id", previous, centerId ?? NewCenterId));

        if (previous != null && !additional.ContainsIgnoreCase(previous))
        {
            var previousName = (await fulfillmentCenterService.GetNoCloneAsync(previous))?.Name ?? previous;
            plan.Warnings.Add($"Store '{store.Id}' sold from '{previousName}' as its main center: its stock stops counting for the store's customers, " +
                "unless the center is linked to the store again as an additional one.");
        }

        return true;
    }

    // The center joins the store's additional centers; false when the store has it already.
    protected virtual bool PlanAdditionalLink(FulfillmentCenterPlan plan, Store store)
    {
        var centerId = plan.Center.Id;

        if (storeCenters.FindCenterId(store, centerId) != null)
        {
            return false;
        }

        var additional = store.AdditionalFulfillmentCenterIds?.ToList() ?? [];
        plan.StoreChanges.Add(CreateChange($"store.{store.Id}.additional_fulfillment_center_ids", additional, additional.Append(centerId ?? NewCenterId).ToList()));

        return true;
    }

    protected virtual void Link(Store store, string link, string centerId)
    {
        if (link == MainLink)
        {
            store.MainFulfillmentCenterId = centerId;
            return;
        }

        var additional = store.AdditionalFulfillmentCenterIds?.ToList() ?? [];

        if (storeCenters.FindCenterId(store, centerId) == null)
        {
            additional.Add(centerId);
        }

        store.AdditionalFulfillmentCenterIds = additional;
    }

    // The stores that sell from an existing center: a change of its fields reaches them all. The user's readable stores are
    // named, the others counted; the approved run's answer is kept for the requester, so it counts them all.
    protected virtual async Task AddStoresAsync(ClaimsPrincipal user, FulfillmentCenterPlan plan)
    {
        var stores = plan.IsNewCenter ? [] : await GetStoresAsync(plan.Center.Id);

        plan.StoreCount = stores.Count;
        plan.SoldBy = plan.IsApprovedRun ? CountStores(stores.Count) : DescribeStores(user, plan.Center.Id, stores);

        if (stores.Count > 0 && plan.CenterChanges.Count > 0)
        {
            plan.Warnings.Add($"The change reaches every store that sells from the center: {plan.SoldBy}.");
        }
    }

    // The stores that sell from an existing center.
    protected virtual async Task<IList<Store>> GetStoresAsync(string centerId)
    {
        var stores = await storeCenters.GetStoresByCenterAsync([centerId]);

        return stores.TryGetValue(centerId, out var found) ? found : [];
    }

    // Two centers of one name are easy to confuse in the back office and in answers. A platform has few centers: every one
    // is read, as a keyword search pages and matches in the database's case.
    protected virtual async Task AddNameWarningAsync(FulfillmentCenterPlan plan)
    {
        if (!plan.IsNewCenter && !plan.CenterChanges.Any(x => x.Field == "name"))
        {
            return;
        }

        var criteria = AbstractTypeFactory<FulfillmentCenterSearchCriteria>.TryCreateInstance();
        criteria.Sort = nameof(FulfillmentCenter.Name);
        var centers = await fulfillmentCenterSearchService.SearchAllNoCloneAsync(criteria);
        var other = centers.FirstOrDefault(x => x.Name.EqualsIgnoreCase(plan.Center.Name) && !x.Id.EqualsIgnoreCase(plan.Center.Id));

        if (other != null)
        {
            plan.Warnings.Add($"Another fulfillment center is named '{other.Name}': '{other.Id}'.");
        }
    }

    // "B2B-store (main), Foo (additional) and 2 other stores", "2 stores" or "no store".
    protected virtual string DescribeStores(ClaimsPrincipal user, string centerId, IList<Store> stores)
    {
        var named = stores
            .Where(x => access.CanReadStore(user, x.Id))
            .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => $"{x.Name} ({(storeCenters.IsMainCenter(x, centerId) ? MainLink : AdditionalLink)})")
            .ToList();
        var others = stores.Count - named.Count;

        if (named.Count == 0)
        {
            return CountStores(others);
        }

        return others switch
        {
            0 => string.Join(", ", named),
            1 => $"{string.Join(", ", named)} and 1 other store",
            _ => $"{string.Join(", ", named)} and {others} other stores",
        };
    }

    // "2 stores", "1 store" or "no store".
    protected virtual string CountStores(int count)
    {
        return count switch
        {
            0 => "no store",
            1 => "1 store",
            _ => $"{count} stores",
        };
    }

    protected virtual McpFieldChange CreateChange(string field, object from, object to)
    {
        var change = AbstractTypeFactory<McpFieldChange>.TryCreateInstance();
        change.Field = field;
        change.From = from;
        change.To = to;

        return change;
    }

    // A trimmed text, or null for an empty one.
    protected static string Clean(string value)
    {
        return value.WhiteSpaceToNull()?.Trim();
    }
}
