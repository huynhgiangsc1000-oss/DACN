using AidFlow.Web.Models.Entities;

namespace AidFlow.Web.Models.ViewModels;

public class ReportsDashboardViewModel
{
    public List<VwAvailableInventoryByWarehouse> AvailableInventory { get; set; } = new();
    public List<VwRequestStatisticsByArea> RequestsByArea { get; set; } = new();
    public List<VwInventoryTransactionReport> InventoryTransactions { get; set; } = new();
    public List<RequestStatusCountViewModel> RequestStatuses { get; set; } = new();
    public List<DiscrepancyTypeCountViewModel> Discrepancies { get; set; } = new();
    public List<SupplyFulfillmentViewModel> FulfillmentByItem { get; set; } = new();
    public List<ItemStockChartRowViewModel> ItemStockSummary { get; set; } = new();
    public int TotalRequests { get; set; }
    public int OpenDiscrepancyCount { get; set; }
    public int TotalSafetyReserveUnits { get; set; }
    public decimal FulfillmentRate => FulfillmentByItem.Count == 0
        ? 0
        : Math.Round(FulfillmentByItem.Average(i => i.FulfillmentRate), 1);
}

public class SupplyFulfillmentViewModel
{
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public int IssuedQty { get; set; }
    public int ReceivedQty { get; set; }
    public decimal FulfillmentRate => IssuedQty == 0 ? 0 : Math.Round(100m * ReceivedQty / IssuedQty, 1);
}

public class RequestStatusCountViewModel
{
    public string Status { get; set; } = string.Empty;
    public int Count { get; set; }
}

public class DiscrepancyTypeCountViewModel
{
    public string Type { get; set; } = string.Empty;
    public int OpenCount { get; set; }
    public int ResolvedCount { get; set; }
}

public class AidMapViewModel
{
    public List<MapMarkerViewModel> Requests { get; set; } = new();
    public List<MapMarkerViewModel> Warehouses { get; set; } = new();
    public int? FocusRequestId { get; set; }
    public int UnreachableCount { get; set; }
}

public class MapMarkerViewModel
{
    public int Id { get; set; }
    public string MarkerType { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public decimal Latitude { get; set; }
    public decimal Longitude { get; set; }
    public byte UrgencyLevel { get; set; }
    public string? Status { get; set; }
    public int AffectedPeopleCount { get; set; }
    public int AvailableQty { get; set; }
    public int SafetyReserveQty { get; set; }
    public string? NearestWarehouseName { get; set; }
    public decimal? NearestWarehouseLat { get; set; }
    public decimal? NearestWarehouseLng { get; set; }
    public double? DistanceKm { get; set; }
    public bool IsUnreachable { get; set; }
    public bool HasExactGps { get; set; }
    public string? AddressDetail { get; set; }
    public string? ContactName { get; set; }
    public string? ContactPhone { get; set; }
    public string? LastGpsAtText { get; set; }
    public int SearchRadiusMeters { get; set; }
    public int NearbyCasesCount { get; set; }
    public string? NearbyContextSummary { get; set; }
}
