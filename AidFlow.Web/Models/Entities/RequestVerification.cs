using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class RequestVerification
{
    public int VerificationId { get; set; }

    public int RequestId { get; set; }

    public int VerifierId { get; set; }

    public string VerificationResult { get; set; } = null!;

    public byte SuggestedPriority { get; set; }

    public string Notes { get; set; } = null!;

    public DateTime VerifiedAt { get; set; }

    public virtual ReliefRequest Request { get; set; } = null!;

    public virtual User Verifier { get; set; } = null!;
}
