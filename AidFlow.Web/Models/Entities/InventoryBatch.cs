using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class InventoryBatch
{
    public int BatchId { get; set; }

    public string BatchCode { get; set; } = null!;

    public int WarehouseId { get; set; }

    public int SupplyItemId { get; set; }

    public DateOnly ReceivedDate { get; set; }

    public DateOnly? ExpiryDate { get; set; }

    public int OnHandQty { get; set; }

    public int ReservedQty { get; set; }

    public int DamagedQty { get; set; }

    public int ExpiredQty { get; set; }

    public int SafetyReserveQty { get; set; }

    public int? AvailableQty { get; set; }

    public byte[] RowVer { get; set; } = null!;

    public DateTime UpdatedAt { get; set; }

    public virtual ICollection<AllocationItem> AllocationItems { get; set; } = new List<AllocationItem>();

    public virtual ICollection<DeliveryItem> DeliveryItems { get; set; } = new List<DeliveryItem>();

    public virtual ICollection<InventoryTransaction> InventoryTransactions { get; set; } = new List<InventoryTransaction>();

    public virtual ICollection<StockIssueItem> StockIssueItems { get; set; } = new List<StockIssueItem>();

    public virtual SupplyItem SupplyItem { get; set; } = null!;

    public virtual Warehouse Warehouse { get; set; } = null!;
}
