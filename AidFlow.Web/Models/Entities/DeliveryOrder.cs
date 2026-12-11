using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class DeliveryOrder
{
    public int DeliveryOrderId { get; set; }

    public string DeliveryCode { get; set; } = null!;

    public int RequestId { get; set; }

    public int VoucherId { get; set; }

    public int DeliveryStaffId { get; set; }

    public string? QrcodeValue { get; set; }

    public string Status { get; set; } = null!;

    public DateTime AssignedAt { get; set; }

    public DateTime? StartedAt { get; set; }

    public DateTime? CompletedAt { get; set; }

    public string? FailureOrPartialReason { get; set; }

    public bool ConfirmedByRequester { get; set; }

    public DateTime? RequesterConfirmedAt { get; set; }

    public virtual ICollection<DeliveryItem> DeliveryItems { get; set; } = new List<DeliveryItem>();

    public virtual User DeliveryStaff { get; set; } = null!;

    public virtual ICollection<DiscrepancyReport> DiscrepancyReports { get; set; } = new List<DiscrepancyReport>();

    public virtual ReliefRequest Request { get; set; } = null!;

    public virtual StockIssueVoucher Voucher { get; set; } = null!;
}
