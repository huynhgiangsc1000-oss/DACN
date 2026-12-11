using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class StockIssueVoucher
{
    public int VoucherId { get; set; }

    public string VoucherCode { get; set; } = null!;

    public int AllocationId { get; set; }

    public int WarehouseId { get; set; }

    public int WarehouseStaffId { get; set; }

    public string? QrcodeValue { get; set; }

    public string Status { get; set; } = null!;

    public DateTime? IssuedAt { get; set; }

    public string? Note { get; set; }

    public virtual AllocationPlan Allocation { get; set; } = null!;

    public virtual ICollection<DeliveryOrder> DeliveryOrders { get; set; } = new List<DeliveryOrder>();

    public virtual ICollection<StockIssueItem> StockIssueItems { get; set; } = new List<StockIssueItem>();

    public virtual Warehouse Warehouse { get; set; } = null!;

    public virtual User WarehouseStaff { get; set; } = null!;
}
