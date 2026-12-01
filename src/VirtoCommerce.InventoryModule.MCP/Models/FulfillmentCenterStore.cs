namespace VirtoCommerce.InventoryModule.MCP.Models;

// A store that sells from a center, and how: "main" or "additional".
public class FulfillmentCenterStore
{
    public string StoreId { get; set; }

    public string Name { get; set; }

    public string Link { get; set; }
}
