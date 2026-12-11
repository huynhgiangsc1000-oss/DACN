using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class VwRequestStatisticsByArea
{
    public int AreaId { get; set; }

    public string AreaName { get; set; } = null!;

    public string Province { get; set; } = null!;

    public string Status { get; set; } = null!;

    public int? RequestCount { get; set; }

    public int? TotalAffectedPeople { get; set; }
}
