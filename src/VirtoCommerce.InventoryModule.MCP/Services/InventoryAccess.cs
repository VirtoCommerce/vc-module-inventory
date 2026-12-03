using System.Security.Claims;
using System.Threading.Tasks;
using ModelContextProtocol;
using VirtoCommerce.MCP.Core;
using VirtoCommerce.MCP.Core.Extensions;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.StoreModule.Core.Model;
using VirtoCommerce.StoreModule.Core.Security;
using VirtoCommerce.StoreModule.Core.Services;
using StorePermissions = VirtoCommerce.StoreModule.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.InventoryModule.MCP.Services;

// Who may work on what, by the platform's own rules, with the user of the call: the requester in a dry run, the approver
// in an approved run. Fulfillment centers: Inventory's permissions, which cannot be limited, so the tools' attributes check
// them. A store: Store's rule, store:read (store:update to change it) granted globally or for the store (StoreSelectedScope).
public class InventoryAccess(IStoreService storeService)
{
    public const string StoreScopeType = nameof(StoreSelectedScope);

    // The store, with McpForbiddenException when the user may not read it.
    public virtual async Task<Store> GetReadableStoreAsync(ClaimsPrincipal user, string storeId)
    {
        if (!CanReadStore(user, storeId))
        {
            throw new McpForbiddenException($"Your {StorePermissions.Read} permission does not cover store '{storeId}'.");
        }

        return await storeService.GetByIdAsync(storeId)
            ?? throw new McpException($"Store '{storeId}' was not found. list_stores lists the stores you manage.");
    }

    public virtual bool CanReadStore(ClaimsPrincipal user, string storeId)
    {
        return IsGranted(user, StorePermissions.Read, StoreScopeType, storeId);
    }

    // Linking a center to a store changes the store.
    public virtual bool CanUpdateStore(ClaimsPrincipal user, string storeId)
    {
        return IsGranted(user, StorePermissions.Update, StoreScopeType, storeId);
    }

    // A permission whose module cannot limit it (no scope type) counts only when it is granted globally.
    public virtual bool IsGranted(ClaimsPrincipal user, string permission, string scopeType, string value)
    {
        var grant = user.GetMcpPermissionGrant(permission);

        return grant != null && (string.IsNullOrEmpty(scopeType) ? grant.IsGlobal : grant.Allows(scopeType, value));
    }
}
