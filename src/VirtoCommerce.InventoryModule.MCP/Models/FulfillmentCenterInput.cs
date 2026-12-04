namespace VirtoCommerce.InventoryModule.MCP.Models;

public class FulfillmentCenterInput
{
    public string Id { get; set; }

    public string Name { get; set; }

    public string Description { get; set; }

    public FulfillmentCenterAddress Address { get; set; }
}
