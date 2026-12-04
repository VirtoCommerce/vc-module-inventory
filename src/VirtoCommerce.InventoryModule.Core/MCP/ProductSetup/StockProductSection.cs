using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace VirtoCommerce.InventoryModule.Core.MCP.ProductSetup;

// The description is the shape the agent is told when it writes the section wrong.
[JsonConverter(typeof(StockProductSectionConverter))]
[Description("The product's stock in the store's fulfillment centers, one entry per center: [ { \"quantity\": 60 }, { \"quantity\": 10, " +
    "\"fulfillment_center_id\": \"dist-a\" } ]. quantity is the quantity in stock, from 0 to 2147483647; an entry without " +
    "fulfillment_center_id sets the store's main center, and centers left out keep their stock.")]
public class StockProductSection
{
    public IList<StockSectionEntry> Centers { get; set; } = [];
}
