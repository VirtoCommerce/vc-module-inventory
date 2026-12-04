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

// A store: Store's rule, store:read (store:update to change it) granted globally or for the store (StoreSelectedScope).
// Inventory's permissions cannot be limited, so the tools' attributes check them.
public class InventoryAccess(IStoreService storeService)
{
    public const string StoreScopeType = nameof(StoreSelectedScope);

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

    public virtual bool CanUpdateStore(ClaimsPrincipal user, string storeId)
    {
        return IsGranted(user, StorePermissions.Update, StoreScopeType, storeId);
    }

    public virtual bool IsGranted(ClaimsPrincipal user, string permission, string scopeType, string value)
    {
        return user.IsGranted(permission, scopeType, value);
    }
}
