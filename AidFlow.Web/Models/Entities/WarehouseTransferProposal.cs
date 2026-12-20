using System;

namespace AidFlow.Web.Models.Entities;

public partial class WarehouseTransferProposal
{
    public int TransferId { get; set; }

    public string TransferCode { get; set; } = null!;

    public int FromWarehouseId { get; set; }

    public int ToWarehouseId { get; set; }

    public int SupplyItemId { get; set; }

    public int Quantity { get; set; }

    public string Reason { get; set; } = null!;

    public decimal DistanceKm { get; set; }

    public string Status { get; set; } = "PROPOSED";

    public DateTime CreatedAt { get; set; }

    public DateTime? ExecutedAt { get; set; }

    public int? ExecutedByUserId { get; set; }

    public virtual Warehouse FromWarehouse { get; set; } = null!;

    public virtual Warehouse ToWarehouse { get; set; } = null!;

    public virtual SupplyItem SupplyItem { get; set; } = null!;

    public virtual User? ExecutedByUser { get; set; }
}
