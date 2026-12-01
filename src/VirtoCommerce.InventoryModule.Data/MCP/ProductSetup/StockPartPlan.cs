using System.Collections.Generic;
using VirtoCommerce.InventoryModule.Core.Model;
using VirtoCommerce.MCP.Core.Models;

namespace VirtoCommerce.InventoryModule.Data.MCP.ProductSetup;

// The stock part's plan of a product row: the changes the preview shows, and the quantities the apply saves, one per
// center, each with its product and center.
public class StockPartPlan : McpSetupPartPlan
{
    public IList<InventoryInfo> Stock { get; set; } = [];
}
