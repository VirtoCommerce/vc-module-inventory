using System.Collections.Generic;
using VirtoCommerce.InventoryModule.Core.Model;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.StoreModule.Core.Model;

namespace VirtoCommerce.InventoryModule.MCP.Models;

public class FulfillmentCenterPlan
{
    public FulfillmentCenter Center { get; set; }

    public bool IsNewCenter { get; set; }

    public IList<McpFieldChange> CenterChanges { get; set; } = [];

    // Null when the link changes nothing.
    public Store Store { get; set; }

    public string Link { get; set; }

    public IList<McpFieldChange> StoreChanges { get; set; } = [];

    public IList<string> Warnings { get; set; } = [];

    // The approved run executes as the approver, and its answer is kept for the requester: it names no store.
    public bool IsApprovedRun { get; set; }

    public int StoreCount { get; set; }

    public string SoldBy { get; set; }
}
