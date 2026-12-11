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
    public int TotalRequests { get; set; }
    public int OpenDiscrepancyCount { get; set; }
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
}

public class MapMarkerViewModel
{
    public string Label { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public decimal Latitude { get; set; }
    public decimal Longitude { get; set; }
}
