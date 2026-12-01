using VirtoCommerce.MCP.Core.Models;

namespace VirtoCommerce.InventoryModule.MCP.Models;

// The preview of set_up_fulfillment_center, in one McpChangePreview: Agent approvals shows the center, its changes and the
// store's link, and the warnings. The same shape answers the dry run and the applied change.
public class FulfillmentCenterPreview : McpChangePreview
{
    // The stores that sell from the center, which a change of it reaches.
    public string SoldBy { get; set; }

    public string NextStep { get; set; }
}
