using System.Collections.Generic;
using VirtoCommerce.InventoryModule.Core.Model;
using VirtoCommerce.MCP.Core.Models;

namespace VirtoCommerce.InventoryModule.Data.MCP.ProductSetup;

public class StockPartPlan : McpSetupPartPlan
{
    public IList<InventoryInfo> Stock { get; set; } = [];
}
