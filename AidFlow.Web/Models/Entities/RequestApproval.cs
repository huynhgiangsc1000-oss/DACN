using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class RequestApproval
{
    public int ApprovalId { get; set; }

    public int RequestId { get; set; }

    public int ApproverId { get; set; }

    public string Decision { get; set; } = null!;

    public string Reason { get; set; } = null!;

    public DateTime ApprovedAt { get; set; }

    public virtual User Approver { get; set; } = null!;

    public virtual ReliefRequest Request { get; set; } = null!;
}
