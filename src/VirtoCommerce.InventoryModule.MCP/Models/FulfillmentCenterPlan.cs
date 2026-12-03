using System.Collections.Generic;
using VirtoCommerce.InventoryModule.Core.Model;
using VirtoCommerce.MCP.Core.Models;
using VirtoCommerce.StoreModule.Core.Model;

namespace VirtoCommerce.InventoryModule.MCP.Models;

// What set_up_fulfillment_center would change: the center as planned, a copy, and the store to link it to, as read.
public class FulfillmentCenterPlan
{
    public FulfillmentCenter Center { get; set; }

    public bool IsNewCenter { get; set; }

    // The center's fields that change.
    public IList<McpFieldChange> CenterChanges { get; set; } = [];

    // The store the center is linked to, as read, when the link changes it; otherwise null.
    public Store Store { get; set; }

    // "main" or "additional", when a store is named.
    public string Link { get; set; }

    public IList<McpFieldChange> StoreChanges { get; set; } = [];

    public IList<string> Warnings { get; set; } = [];

    // The approved run executes as the approver, and its answer is kept for the requester: it names no store.
    public bool IsApprovedRun { get; set; }

    // The stores that sell from the center before the change, counted, and described: readable ones named, the others counted;
    // in an approved run, all counted.
    public int StoreCount { get; set; }

    public string SoldBy { get; set; }
}
