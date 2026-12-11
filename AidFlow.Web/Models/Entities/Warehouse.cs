using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class Warehouse
{
    public int WarehouseId { get; set; }

    public string WarehouseCode { get; set; } = null!;

    public string WarehouseName { get; set; } = null!;

    public int AreaId { get; set; }

    public string Address { get; set; } = null!;

    public decimal? Latitude { get; set; }

    public decimal? Longitude { get; set; }

    public int? ManagerUserId { get; set; }

    public bool IsActive { get; set; }

    public virtual Area Area { get; set; } = null!;

    public virtual ICollection<InventoryBatch> InventoryBatches { get; set; } = new List<InventoryBatch>();

    public virtual User? ManagerUser { get; set; }

    public virtual ICollection<StockIssueVoucher> StockIssueVouchers { get; set; } = new List<StockIssueVoucher>();
}
