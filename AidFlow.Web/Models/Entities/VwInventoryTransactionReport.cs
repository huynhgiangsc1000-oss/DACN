using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class VwInventoryTransactionReport
{
    public string WarehouseName { get; set; } = null!;

    public string ItemCode { get; set; } = null!;

    public string ItemName { get; set; } = null!;

    public string Unit { get; set; } = null!;

    public int? TotalImported { get; set; }

    public int? TotalExported { get; set; }

    public int? TotalDamaged { get; set; }

    public int? TotalExpired { get; set; }
}
