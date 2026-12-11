using AidFlow.Web.Data;
using AidFlow.Web.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers;

[Authorize(Roles = "COORDINATOR,WAREHOUSE,ADMIN")]
public class ReportsController : Controller
{
    private readonly AidFlowDbContext _context;

    public ReportsController(AidFlowDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var fulfillment = await _context.DeliveryItems
            .AsNoTracking()
            .Where(i => i.ReceivedQty.HasValue)
            .GroupBy(i => new { i.SupplyItem.ItemName, i.SupplyItem.Unit })
            .Select(g => new SupplyFulfillmentViewModel
            {
                ItemName = g.Key.ItemName,
                Unit = g.Key.Unit,
                IssuedQty = g.Sum(i => i.IssuedQty),
                ReceivedQty = g.Sum(i => i.ReceivedQty ?? 0)
            })
            .ToListAsync(cancellationToken);

        var model = new ReportsDashboardViewModel
        {
            AvailableInventory = await _context.VwAvailableInventoryByWarehouses
                .AsNoTracking()
                .OrderBy(v => v.WarehouseName)
                .ThenBy(v => v.ItemName)
                .ToListAsync(cancellationToken),
            RequestsByArea = await _context.VwRequestStatisticsByAreas
                .AsNoTracking()
                .OrderBy(v => v.Province)
                .ThenBy(v => v.AreaName)
                .ToListAsync(cancellationToken),
            InventoryTransactions = await _context.VwInventoryTransactionReports
                .AsNoTracking()
                .OrderBy(v => v.WarehouseName)
                .ThenBy(v => v.ItemName)
                .ToListAsync(cancellationToken),
            RequestStatuses = await _context.ReliefRequests
                .AsNoTracking()
                .GroupBy(r => r.Status)
                .Select(g => new RequestStatusCountViewModel { Status = g.Key, Count = g.Count() })
                .OrderBy(s => s.Status)
                .ToListAsync(cancellationToken),
            Discrepancies = await _context.DiscrepancyReports
                .AsNoTracking()
                .GroupBy(r => r.DiscrepancyType)
                .Select(g => new DiscrepancyTypeCountViewModel
                {
                    Type = g.Key,
                    OpenCount = g.Count(r => r.ResolutionStatus == "OPEN"),
                    ResolvedCount = g.Count(r => r.ResolutionStatus == "RESOLVED")
                })
                .OrderBy(d => d.Type)
                .ToListAsync(cancellationToken),
            FulfillmentByItem = fulfillment,
            TotalRequests = await _context.ReliefRequests.CountAsync(cancellationToken),
            OpenDiscrepancyCount = await _context.DiscrepancyReports
                .CountAsync(r => r.ResolutionStatus == "OPEN", cancellationToken)
        };

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Map(CancellationToken cancellationToken)
    {
        var requests = await _context.ReliefRequests
            .AsNoTracking()
            .Where(r => r.Latitude.HasValue && r.Longitude.HasValue
                && r.Status != "CANCELLED")
            .Select(r => new MapMarkerViewModel
            {
                Label = r.RequestCode,
                Details = $"{r.DisasterType} · {r.Status} · {r.Area.AreaName}",
                Latitude = r.Latitude!.Value,
                Longitude = r.Longitude!.Value
            })
            .ToListAsync(cancellationToken);

        var warehouses = await _context.Warehouses
            .AsNoTracking()
            .Where(w => w.IsActive && w.Latitude.HasValue && w.Longitude.HasValue)
            .Select(w => new MapMarkerViewModel
            {
                Label = w.WarehouseName,
                Details = w.Address,
                Latitude = w.Latitude!.Value,
                Longitude = w.Longitude!.Value
            })
            .ToListAsync(cancellationToken);

        return View(new AidMapViewModel { Requests = requests, Warehouses = warehouses });
    }
}
