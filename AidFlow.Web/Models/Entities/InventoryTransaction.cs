using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class InventoryTransaction
{
    public long TransactionId { get; set; }

    public string TransactionCode { get; set; } = null!;

    public int BatchId { get; set; }

    public string TransactionType { get; set; } = null!;

    public int Quantity { get; set; }

    public int BeforeOnHand { get; set; }

    public int AfterOnHand { get; set; }

    public string? ReferenceType { get; set; }

    public int? ReferenceId { get; set; }

    public int PerformedBy { get; set; }

    public DateTime PerformedAt { get; set; }

    public string? Note { get; set; }

    public virtual InventoryBatch Batch { get; set; } = null!;

    public virtual User PerformedByNavigation { get; set; } = null!;
}
