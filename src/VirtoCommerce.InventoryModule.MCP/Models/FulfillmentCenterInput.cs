namespace VirtoCommerce.InventoryModule.MCP.Models;

// The center of set_up_fulfillment_center. A field left out (or null) keeps its value; "" clears an optional one.
public class FulfillmentCenterInput
{
    // An existing center's id changes that center; a new id creates the center with it; left out, a new center gets an id.
    public string Id { get; set; }

    public string Name { get; set; }

    public string Description { get; set; }

    public FulfillmentCenterAddress Address { get; set; }
}
