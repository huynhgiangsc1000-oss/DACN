using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class SupplyItem
{
    public int SupplyItemId { get; set; }

    public int CategoryId { get; set; }

    public string ItemCode { get; set; } = null!;

    public string ItemName { get; set; } = null!;

    public string Unit { get; set; } = null!;

    public int MinStockAlert { get; set; }

    public bool HasExpiryDate { get; set; }

    public bool IsActive { get; set; }

    public virtual ICollection<AllocationItem> AllocationItems { get; set; } = new List<AllocationItem>();

    public virtual SupplyCategory Category { get; set; } = null!;

    public virtual ICollection<DeliveryItem> DeliveryItems { get; set; } = new List<DeliveryItem>();

    public virtual ICollection<DiscrepancyReport> DiscrepancyReports { get; set; } = new List<DiscrepancyReport>();

    public virtual ICollection<InventoryBatch> InventoryBatches { get; set; } = new List<InventoryBatch>();

    public virtual ICollection<ReliefRequestItem> ReliefRequestItems { get; set; } = new List<ReliefRequestItem>();

    public virtual ICollection<StockIssueItem> StockIssueItems { get; set; } = new List<StockIssueItem>();
}
