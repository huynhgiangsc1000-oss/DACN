using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class AllocationItem
{
    public int AllocationItemId { get; set; }

    public int AllocationId { get; set; }

    public int BatchId { get; set; }

    public int SupplyItemId { get; set; }

    public int AllocatedQty { get; set; }

    public int IssuedQty { get; set; }

    public virtual AllocationPlan Allocation { get; set; } = null!;

    public virtual InventoryBatch Batch { get; set; } = null!;

    public virtual SupplyItem SupplyItem { get; set; } = null!;
}
