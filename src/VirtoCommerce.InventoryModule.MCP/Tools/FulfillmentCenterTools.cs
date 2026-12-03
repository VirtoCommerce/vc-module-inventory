using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using VirtoCommerce.InventoryModule.Core.Model;
using VirtoCommerce.InventoryModule.Core.Model.Search;
using VirtoCommerce.InventoryModule.Core.Services;
using VirtoCommerce.InventoryModule.Data.MCP;
using VirtoCommerce.InventoryModule.Data.MCP.StoreSetup;
using VirtoCommerce.InventoryModule.MCP.Models;
using VirtoCommerce.InventoryModule.MCP.Services;
using VirtoCommerce.MCP.Core;
using VirtoCommerce.MCP.Core.Attributes;
using VirtoCommerce.MCP.Core.Extensions;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.MCP.Core.Services;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.Model;
using InventoryPermissions = VirtoCommerce.InventoryModule.Core.ModuleConstants.Security.Permissions;
using StorePermissions = VirtoCommerce.StoreModule.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.InventoryModule.MCP.Tools;

// The fulfillment centers, the warehouses that hold stock: listed, set up and linked to a store. A store's customers buy
// only what its main and additional centers hold, so a center serves a store once it is linked to it; the stock itself is
// set with the products' rows (save_products).
[McpServerToolType]
[McpScope(McpScopes.Admin)]
public class FulfillmentCenterTools(
    InventoryAccess access,
    StoreCenters storeCenters,
    FulfillmentCenterPlanner planner,
    IFulfillmentCenterSearchService fulfillmentCenterSearchService,
    IMcpPageSizeResolver pageSizeResolver)
{
    public const string ListToolName = "list_fulfillment_centers";
    public const string SetUpToolName = "set_up_fulfillment_center";

    // Inputs are read with the names the agent sees. A field the center does not have is refused, not ignored, so a
    // misspelled field never changes nothing silently.
    private static readonly JsonSerializerOptions _inputOptions = new(McpSerialization.Options)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    [McpServerTool(Name = ListToolName, ReadOnly = true, Destructive = false, Idempotent = true)]
    [McpPermission(InventoryPermissions.FulfillmentRead)]
    [Description("The platform's fulfillment centers, the warehouses that hold stock: each center's id, name, description and address, " +
        "and the stores that sell from it as their main or an additional center. A store's customers buy only what its own centers " +
        "hold. With store_id, that store's main center comes first, then its additional ones, then the others by name. No stock " +
        "figures: get_product shows a product's stock in a store. set_up_fulfillment_center creates a center or links it to a store.")]
    public async Task<McpPage<FulfillmentCenterRow>> ListFulfillmentCenters(
        RequestContext<CallToolRequestParams> context,
        [Description("Id of a store whose centers come first. Left out, every center by name.")] string store_id = null,
        [Description("Part of a center's name.")] string keyword = null,
        [Description("Number of centers to skip.")] int? skip = null,
        [Description("Number of centers to return. Omit it for the default page size; larger values are capped.")] int? take = null)
    {
        var user = context.User;
        var paging = await pageSizeResolver.GetPagingAsync(skip, take);
        var store = string.IsNullOrWhiteSpace(store_id) ? null : await access.GetReadableStoreAsync(user, store_id.Trim());

        var criteria = AbstractTypeFactory<FulfillmentCenterSearchCriteria>.TryCreateInstance();
        criteria.Keyword = keyword.WhiteSpaceToNull()?.Trim();
        criteria.Sort = nameof(FulfillmentCenter.Name);

        // A platform has few centers: every one that matches is read, so the store's own can come first.
        var centers = await fulfillmentCenterSearchService.SearchAllNoCloneAsync(criteria);
        var ordered = store == null ? centers : OrderForStore(store, centers);
        var page = ordered.Skip(paging.Skip).Take(paging.Take).ToList();
        var storesByCenter = await storeCenters.GetStoresByCenterAsync(page.Select(x => x.Id).ToList());

        return McpPage<FulfillmentCenterRow>.Create(page.Select(x => CreateRow(user, x, storesByCenter)), ordered.Count, paging);
    }

    [McpServerTool(Name = SetUpToolName, ReadOnly = false, Destructive = true, Idempotent = false)]
    [McpPermission(InventoryPermissions.FulfillmentEdit)]
    [McpRequiresApproval]
    [Description("Create a fulfillment center or change one, and optionally link it to a store in the same call. center is { id?, name, " +
        "description?, address: { line1, line2?, city, region?, postal_code, country_code, phone?, email? } }: with the id of an existing " +
        "center it changes the fields the call names and keeps the others; otherwise it creates a center, with the id given, if any. A new " +
        "center needs name, line1, city, postal_code and country_code (ISO 3166-1 alpha-3, such as USA). \"\" clears an optional field. " +
        "A country_code of another country clears region, unless the call sends one. " +
        "With store_id and link the center serves that store: main makes it the store's main center, where a product row's stock goes " +
        "when it names no center; additional adds it to the store's other centers. Linking changes the store, so it needs store:update " +
        "for it. Call it with dryRun first. The change is submitted for approval: tell the user an approver must approve it.")]
    public async Task<FulfillmentCenterPreview> SetUpFulfillmentCenter(
        RequestContext<CallToolRequestParams> context,
        [Description("The center: { id?, name, description?, address: { line1, line2?, city, region?, postal_code, country_code, phone?, " +
            "email? } }.")] JsonElement center,
        [Description("Id of a store to link the center to; needs link.")] string store_id = null,
        [Description("How the center serves the store: main or additional; needs store_id.")] string link = null,
        bool dryRun = false)
    {
        var user = context.User;
        var input = ReadCenter(center);
        var (store, storeLink) = await GetStoreLinkAsync(user, store_id, link);
        // The approved run executes as the approver, and its answer is kept for the requester.
        var plan = await planner.PlanAsync(user, input, store, storeLink, isApprovedRun: !dryRun);

        if (!dryRun)
        {
            await planner.ApplyAsync(plan);
        }

        return CreatePreview(plan, dryRun);
    }

    // The store's main center first, then its additional ones in the store's order, then the other centers.
    protected virtual IList<FulfillmentCenter> OrderForStore(Store store, IList<FulfillmentCenter> centers)
    {
        var centerIds = storeCenters.GetCenterIds(store);
        var own = centerIds.Select(id => centers.FirstOrDefault(x => x.Id.EqualsIgnoreCase(id))).Where(x => x != null);
        var others = centers.Where(x => !centerIds.ContainsIgnoreCase(x.Id));

        return own.Concat(others).ToList();
    }

    // A center and the stores that sell from it: the ones the user may read are named, the others counted.
    protected virtual FulfillmentCenterRow CreateRow(ClaimsPrincipal user, FulfillmentCenter center, IDictionary<string, IList<Store>> storesByCenter)
    {
        var row = AbstractTypeFactory<FulfillmentCenterRow>.TryCreateInstance();
        row.Id = center.Id;
        row.Name = center.Name;
        row.Description = center.Description;
        row.Address = CreateAddress(center.Address);

        var stores = storesByCenter.TryGetValue(center.Id, out var found) ? found : [];

        foreach (var store in stores.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (access.CanReadStore(user, store.Id))
            {
                var link = AbstractTypeFactory<FulfillmentCenterStore>.TryCreateInstance();
                link.StoreId = store.Id;
                link.Name = store.Name;
                link.Link = storeCenters.IsMainCenter(store, center.Id) ? FulfillmentCenterPlanner.MainLink : FulfillmentCenterPlanner.AdditionalLink;
                row.Stores.Add(link);
            }
            else
            {
                row.OtherStores++;
            }
        }

        return row;
    }

    // The address in set_up_fulfillment_center's shape, or null for a center without one.
    protected virtual FulfillmentCenterAddress CreateAddress(Address address)
    {
        if (address == null || new[] { address.Line1, address.Line2, address.City, address.RegionName, address.PostalCode, address.CountryCode,
            address.Phone, address.Email }.All(string.IsNullOrWhiteSpace))
        {
            return null;
        }

        var result = AbstractTypeFactory<FulfillmentCenterAddress>.TryCreateInstance();
        result.Line1 = address.Line1;
        result.Line2 = address.Line2;
        result.City = address.City;
        result.Region = address.RegionName ?? address.RegionId;
        result.PostalCode = address.PostalCode;
        result.CountryCode = address.CountryCode;
        result.Phone = address.Phone;
        result.Email = address.Email;

        return result;
    }

    // The center of the call; a field it does not have, or a value of the wrong kind, refuses the call with the field's path.
    protected virtual FulfillmentCenterInput ReadCenter(JsonElement center)
    {
        if (center.ValueKind != JsonValueKind.Object)
        {
            throw new McpException("center is an object: { id?, name, description?, address: { line1, city, postal_code, country_code, ... } }.");
        }

        try
        {
            return center.Deserialize<FulfillmentCenterInput>(_inputOptions);
        }
        catch (JsonException ex)
        {
            var at = string.IsNullOrEmpty(ex.Path) || ex.Path == "$" ? "center" : $"center{ex.Path.TrimStart('$')}";

            throw new McpException(ex.Message.Contains("could not be mapped", StringComparison.Ordinal)
                ? $"{at}: not a field it takes. The tool's description lists the fields."
                : $"{at}: a value of the wrong kind. The tool's description lists the fields.");
        }
    }

    // The store and the link, both or neither. Linking changes the store: store:update for it, as a store administrator has.
    protected virtual async Task<(Store Store, string Link)> GetStoreLinkAsync(ClaimsPrincipal user, string storeId, string link)
    {
        var id = storeId.WhiteSpaceToNull()?.Trim();
        var kind = link.WhiteSpaceToNull()?.Trim().ToLowerInvariant();

        if (id == null && kind == null)
        {
            return (null, null);
        }

        if (id == null)
        {
            throw new McpException("link needs store_id: the store the center serves.");
        }

        if (kind is not (FulfillmentCenterPlanner.MainLink or FulfillmentCenterPlanner.AdditionalLink))
        {
            throw new McpException("store_id needs link: main or additional, how the center serves the store.");
        }

        var store = await access.GetReadableStoreAsync(user, id);

        if (!access.CanUpdateStore(user, store.Id))
        {
            var field = kind == FulfillmentCenterPlanner.MainLink ? InventoryStoreSetupPart.MainCenterField : InventoryStoreSetupPart.AdditionalCentersField;

            throw new McpForbiddenException($"Linking a center changes the store: it needs {StorePermissions.Update} for store '{store.Id}'. " +
                $"A store administrator links it with apply_store_setup, {field}.");
        }

        return (store, kind);
    }

    protected virtual FulfillmentCenterPreview CreatePreview(FulfillmentCenterPlan plan, bool dryRun)
    {
        var preview = AbstractTypeFactory<FulfillmentCenterPreview>.TryCreateInstance();
        preview.Action = plan.IsNewCenter ? "create" : "update";
        preview.ObjectType = nameof(FulfillmentCenter);
        preview.ObjectId = plan.Center.Id;
        preview.ObjectName = plan.Center.Name;
        preview.DryRun = dryRun;
        preview.Changes = plan.CenterChanges.Concat(plan.StoreChanges).ToList();
        preview.Warnings = plan.Warnings.ToList();
        preview.SoldBy = plan.SoldBy;
        preview.NextStep = plan.Store != null || plan.StoreCount > 0
            ? "save_products sets the products' stock in this center: a row's stock names it in fulfillment_center_id, or names no center " +
                "when it is the store's main one."
            : "Only a store's own centers count for its customers: link this center to a store with store_id and link, or a store " +
                "administrator links it in the store's setup.";

        return preview;
    }
}
