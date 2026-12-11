using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class DiscrepancyReport
{
    public int DiscrepancyId { get; set; }

    public string ReportCode { get; set; } = null!;

    public int DeliveryOrderId { get; set; }

    public int SupplyItemId { get; set; }

    public int IssuedQty { get; set; }

    public int ActualReceivedQty { get; set; }

    public int? DiscrepancyQty { get; set; }

    public string DiscrepancyType { get; set; } = null!;

    public string Reason { get; set; } = null!;

    public string ResolutionStatus { get; set; } = null!;

    public int ReportedBy { get; set; }

    public int? ResolvedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? ResolvedAt { get; set; }

    public virtual DeliveryOrder DeliveryOrder { get; set; } = null!;

    public virtual User ReportedByNavigation { get; set; } = null!;

    public virtual User? ResolvedByNavigation { get; set; }

    public virtual SupplyItem SupplyItem { get; set; } = null!;
}
