using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace VirtoCommerce.InventoryModule.Core.MCP.ProductSetup;

// Inventory's section of a product row, "stock": the product's stock in the store's fulfillment centers, one entry per
// center: [ { "quantity": 60 }, { "quantity": 10, "fulfillment_center_id": "dist-a" } ]. An entry without a center is the
// store's main center. Centers the section does not name keep their stock. The description is the shape the agent is told
// when it writes the section wrong.
[JsonConverter(typeof(StockProductSectionConverter))]
[Description("The product's stock in the store's fulfillment centers, one entry per center: [ { \"quantity\": 60 }, { \"quantity\": 10, " +
    "\"fulfillment_center_id\": \"dist-a\" } ]. quantity is the quantity in stock, from 0 to 9999999999999999; an entry without " +
    "fulfillment_center_id sets the store's main center, and centers left out keep their stock.")]
public class StockProductSection
{
    public IList<StockSectionEntry> Centers { get; set; } = [];
}
