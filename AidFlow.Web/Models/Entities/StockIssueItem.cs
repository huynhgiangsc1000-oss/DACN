using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class StockIssueItem
{
    public int IssueItemId { get; set; }

    public int VoucherId { get; set; }

    public int BatchId { get; set; }

    public int SupplyItemId { get; set; }

    public int PlannedQty { get; set; }

    public int ActualIssuedQty { get; set; }

    public virtual InventoryBatch Batch { get; set; } = null!;

    public virtual SupplyItem SupplyItem { get; set; } = null!;

    public virtual StockIssueVoucher Voucher { get; set; } = null!;
}
