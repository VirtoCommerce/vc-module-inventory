namespace VirtoCommerce.InventoryModule.Core.MCP.ProductSetup;

// Quantity is the quantity in stock, not a difference; stock reserved by orders stays as it is.
public class StockSectionEntry
{
    public long? Quantity { get; set; }

    public string FulfillmentCenterId { get; set; }
}
