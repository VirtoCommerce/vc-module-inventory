namespace VirtoCommerce.InventoryModule.Core.MCP.ProductSetup;

// The product's stock in one fulfillment center of the store: the quantity in stock, not a difference; stock reserved by
// orders stays as it is.
public class StockSectionEntry
{
    public long? Quantity { get; set; }

    // One of the store's centers; left out, the store's main center.
    public string FulfillmentCenterId { get; set; }
}
