using System.Collections.Generic;

namespace VirtoCommerce.InventoryModule.MCP.Models;

// A center as list_fulfillment_centers shows it: its fields in set_up_fulfillment_center's shape, and the stores that sell
// from it. No stock figure: it would total products of every catalog.
public class FulfillmentCenterRow
{
    public string Id { get; set; }

    public string Name { get; set; }

    public string Description { get; set; }

    public FulfillmentCenterAddress Address { get; set; }

    // The stores the user may read that sell from the center, as their main or an additional center.
    public IList<FulfillmentCenterStore> Stores { get; set; } = [];

    // How many other stores sell from it.
    public int OtherStores { get; set; }
}
