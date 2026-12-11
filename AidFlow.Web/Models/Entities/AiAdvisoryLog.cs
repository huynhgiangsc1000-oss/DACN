using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class AiAdvisoryLog
{
    public long AiLogId { get; set; }

    public int? RequestId { get; set; }

    public string AdvisoryType { get; set; } = null!;

    public string? InputPromptSummary { get; set; }

    public string SuggestedResultJson { get; set; } = null!;

    public decimal? ConfidenceScore { get; set; }

    public bool? IsAcceptedByHuman { get; set; }

    public int? ReviewedBy { get; set; }

    public DateTime? ReviewedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public virtual ReliefRequest? Request { get; set; }

    public virtual User? ReviewedByNavigation { get; set; }
}
