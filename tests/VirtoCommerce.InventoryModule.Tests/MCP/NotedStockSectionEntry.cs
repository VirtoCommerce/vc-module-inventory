using VirtoCommerce.InventoryModule.Core.MCP.ProductSetup;

namespace VirtoCommerce.InventoryModule.Tests.MCP;

// A solution's own stock section entry, with a field the base entry does not have, as a test installs it over
// StockSectionEntry (AbstractTypeFactory.OverrideType).
public class NotedStockSectionEntry : StockSectionEntry
{
    public string Note { get; set; }
}
