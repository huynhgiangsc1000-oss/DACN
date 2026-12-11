using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class ReliefRequest
{
    public int RequestId { get; set; }

    public string RequestCode { get; set; } = null!;

    public int RequesterId { get; set; }

    public int AreaId { get; set; }

    public string ContactName { get; set; } = null!;

    public string ContactPhone { get; set; } = null!;

    public string AddressDetail { get; set; } = null!;

    public decimal? Latitude { get; set; }

    public decimal? Longitude { get; set; }

    public string DisasterType { get; set; } = null!;

    public string Description { get; set; } = null!;

    public int AffectedPeopleCount { get; set; }

    public byte UrgencyLevel { get; set; }

    public string Status { get; set; } = null!;

    public bool IsPotentialDuplicate { get; set; }

    public int? DuplicateOfRequestId { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public virtual ICollection<AiAdvisoryLog> AiAdvisoryLogs { get; set; } = new List<AiAdvisoryLog>();

    public virtual ICollection<AllocationPlan> AllocationPlans { get; set; } = new List<AllocationPlan>();

    public virtual Area Area { get; set; } = null!;

    public virtual ICollection<DeliveryOrder> DeliveryOrders { get; set; } = new List<DeliveryOrder>();

    public virtual ReliefRequest? DuplicateOfRequest { get; set; }

    public virtual ICollection<ReliefRequest> InverseDuplicateOfRequest { get; set; } = new List<ReliefRequest>();

    public virtual ICollection<ReliefRequestItem> ReliefRequestItems { get; set; } = new List<ReliefRequestItem>();

    public virtual ICollection<RequestApproval> RequestApprovals { get; set; } = new List<RequestApproval>();

    public virtual ICollection<RequestVerification> RequestVerifications { get; set; } = new List<RequestVerification>();

    public virtual User Requester { get; set; } = null!;
}
