using VirtoCommerce.MCP.Core.Models;

namespace VirtoCommerce.InventoryModule.MCP.Models;

// One McpChangePreview, so Agent approvals shows it; the same shape answers the dry run and the applied change.
public class FulfillmentCenterPreview : McpChangePreview
{
    public string SoldBy { get; set; }

    public string NextStep { get; set; }
}
