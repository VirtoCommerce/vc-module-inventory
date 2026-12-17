using VirtoCommerce.MCP.Core.Roles;
using InventoryPermissions = VirtoCommerce.InventoryModule.Core.ModuleConstants.Security.Permissions;

namespace VirtoCommerce.InventoryModule.MCP;

// Inventory's permissions in Catalog's catalog manager role, for the MCP module's Agent setup. The stock part of a product's
// setup adds inventory:read and inventory:update itself; these are the ones it does not name.
public static class InventoryRolePermissions
{
    public static McpRolePermission[] ForCatalogManager()
    {
        return
        [
            new McpRolePermission { Name = InventoryPermissions.Access, Reason = "Opens the Inventory screens in the back office." },
            new McpRolePermission { Name = InventoryPermissions.FulfillmentRead, Reason = "list_fulfillment_centers." },
            new McpRolePermission { Name = InventoryPermissions.FulfillmentEdit, Reason = "set_up_fulfillment_center, which creates or changes a center; linking it to a store also needs store:update, which this role does not hold." },
        ];
    }
}
