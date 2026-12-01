namespace VirtoCommerce.InventoryModule.MCP.Models;

// A center's address as the tools take it and show it. line1, city, postal_code and country_code are required.
public class FulfillmentCenterAddress
{
    public string Line1 { get; set; }

    public string Line2 { get; set; }

    public string City { get; set; }

    // The region or state: one of the platform's regions of the country, by its code or name, when the platform has them.
    public string Region { get; set; }

    public string PostalCode { get; set; }

    // ISO 3166-1 alpha-3, such as USA or DEU.
    public string CountryCode { get; set; }

    public string Phone { get; set; }

    public string Email { get; set; }
}
