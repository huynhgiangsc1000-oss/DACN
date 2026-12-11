using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class Area
{
    public int AreaId { get; set; }

    public string AreaCode { get; set; } = null!;

    public string AreaName { get; set; } = null!;

    public string Province { get; set; } = null!;

    public string? District { get; set; }

    public string? Ward { get; set; }

    public decimal? Latitude { get; set; }

    public decimal? Longitude { get; set; }

    public bool IsActive { get; set; }

    public virtual ICollection<ReliefRequest> ReliefRequests { get; set; } = new List<ReliefRequest>();

    public virtual ICollection<Warehouse> Warehouses { get; set; } = new List<Warehouse>();
}
