using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class AllocationPlan
{
    public int AllocationId { get; set; }

    public string AllocationCode { get; set; } = null!;

    public int RequestId { get; set; }

    public int CoordinatorId { get; set; }

    public string Status { get; set; } = null!;

    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public string? Note { get; set; }

    public virtual ICollection<AllocationItem> AllocationItems { get; set; } = new List<AllocationItem>();

    public virtual User Coordinator { get; set; } = null!;

    public virtual ReliefRequest Request { get; set; } = null!;

    public virtual ICollection<StockIssueVoucher> StockIssueVouchers { get; set; } = new List<StockIssueVoucher>();
}
