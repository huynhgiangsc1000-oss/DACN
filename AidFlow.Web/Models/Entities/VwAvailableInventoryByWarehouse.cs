using System;
using System.Collections.Generic;

namespace AidFlow.Web.Models.Entities;

public partial class VwAvailableInventoryByWarehouse
{
    public int WarehouseId { get; set; }

    public string WarehouseCode { get; set; } = null!;

    public string WarehouseName { get; set; } = null!;

    public int SupplyItemId { get; set; }

    public string ItemCode { get; set; } = null!;

    public string ItemName { get; set; } = null!;

    public string Unit { get; set; } = null!;

    public int? TotalOnHand { get; set; }

    public int? TotalReserved { get; set; }

    public int? TotalDamaged { get; set; }

    public int? TotalExpired { get; set; }

    public int? TotalSafetyReserve { get; set; }

    public int? TotalAvailable { get; set; }

    public DateOnly? NearestExpiryDate { get; set; }
}
