using System.Collections.Generic;

namespace VirtoCommerce.InventoryModule.MCP.Models;

// No stock figure: it would total products of every catalog.
public class FulfillmentCenterRow
{
    public string Id { get; set; }

    public string Name { get; set; }

    public string Description { get; set; }

    public FulfillmentCenterAddress Address { get; set; }

    // Only the stores the user may read; OtherStores counts the rest.
    public IList<FulfillmentCenterStore> Stores { get; set; } = [];

    public int OtherStores { get; set; }
}
