using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class ReliefRequestItem
{
    public int RequestItemId { get; set; }

    public int RequestId { get; set; }

    public int SupplyItemId { get; set; }

    public int RequestedQty { get; set; }

    public int? VerifiedQty { get; set; }

    public string? Note { get; set; }

    public virtual ReliefRequest Request { get; set; } = null!;

    public virtual SupplyItem SupplyItem { get; set; } = null!;
}
