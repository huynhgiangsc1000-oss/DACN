using AidFlow.Web.Models.Entities;

namespace AidFlow.Web.Models.ViewModels;

public class DashboardViewModel
{
    public int TotalRequests { get; set; }
    public int PendingVerificationCount { get; set; }
    public int VerifiedCount { get; set; }
    public int ApprovedCount { get; set; }
    public int DeliveringCount { get; set; }
    public int TotalWarehouses { get; set; }
    public int TotalSupplyItems { get; set; }
    public int TotalAvailableUnits { get; set; }
    public int TotalSafetyReserveUnits { get; set; }
    public int LowStockAlertCount { get; set; }
    public int ExpiringBatchCount { get; set; }
    public List<VwAvailableInventoryByWarehouse> InventorySummary { get; set; } = new();
    public List<RequestStatusCountViewModel> RequestStatusCounts { get; set; } = new();
    public List<ItemStockChartRowViewModel> ItemStockChart { get; set; } = new();
}

public class ItemStockChartRowViewModel
{
    public string ItemName { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public int Available { get; set; }
    public int SafetyReserve { get; set; }
    public int Reserved { get; set; }
    public int DamagedOrExpired { get; set; }
    public int MinStockAlert { get; set; }
}
