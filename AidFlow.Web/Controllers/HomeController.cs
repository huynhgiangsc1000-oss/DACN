using System.Diagnostics;
using AidFlow.Web.Data;
using AidFlow.Web.Models;
using AidFlow.Web.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers;

[Authorize]
public class HomeController : Controller
{
    private readonly AidFlowDbContext _context;

    public HomeController(AidFlowDbContext context)
    {
        _context = context;
    }

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var soonCutoff = today.AddDays(30);

        var inventorySummary = await _context.VwAvailableInventoryByWarehouses
            .AsNoTracking()
            .OrderBy(i => i.WarehouseName)
            .ThenBy(i => i.ItemName)
            .ToListAsync(cancellationToken);

        var minStockMap = await _context.SupplyItems
            .AsNoTracking()
            .ToDictionaryAsync(s => s.SupplyItemId, s => s.MinStockAlert, cancellationToken);

        var lowStockCount = inventorySummary.Count(i =>
            (i.TotalAvailable ?? 0) <= minStockMap.GetValueOrDefault(i.SupplyItemId, 0));

        var expiringBatchCount = await _context.InventoryBatches
            .AsNoTracking()
            .CountAsync(b => b.ExpiryDate != null && b.ExpiryDate <= soonCutoff && (b.AvailableQty ?? 0) > 0, cancellationToken);

        var requestStatusCounts = await _context.ReliefRequests
            .AsNoTracking()
            .GroupBy(r => r.Status)
            .Select(g => new RequestStatusCountViewModel { Status = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ToListAsync(cancellationToken);

        var itemStockChart = inventorySummary
            .GroupBy(i => new { i.SupplyItemId, i.ItemName, i.Unit })
            .Select(g => new ItemStockChartRowViewModel
            {
                ItemName = g.Key.ItemName,
                Unit = g.Key.Unit,
                Available = g.Sum(x => x.TotalAvailable ?? 0),
                SafetyReserve = g.Sum(x => x.TotalSafetyReserve ?? 0),
                Reserved = g.Sum(x => x.TotalReserved ?? 0),
                DamagedOrExpired = g.Sum(x => (x.TotalDamaged ?? 0) + (x.TotalExpired ?? 0)),
                MinStockAlert = minStockMap.GetValueOrDefault(g.Key.SupplyItemId, 0)
            })
            .OrderBy(x => x.ItemName)
            .ToList();

        var model = new DashboardViewModel
        {
            TotalRequests = await _context.ReliefRequests.CountAsync(cancellationToken),
            PendingVerificationCount = await _context.ReliefRequests.CountAsync(r => r.Status == "PENDING_VERIFICATION", cancellationToken),
            VerifiedCount = await _context.ReliefRequests.CountAsync(r => r.Status == "VERIFIED", cancellationToken),
            ApprovedCount = await _context.ReliefRequests.CountAsync(r => r.Status == "APPROVED", cancellationToken),
            DeliveringCount = await _context.ReliefRequests.CountAsync(r => r.Status == "DELIVERING", cancellationToken),
            TotalWarehouses = await _context.Warehouses.CountAsync(w => w.IsActive, cancellationToken),
            TotalSupplyItems = await _context.SupplyItems.CountAsync(s => s.IsActive, cancellationToken),
            TotalAvailableUnits = inventorySummary.Sum(i => i.TotalAvailable ?? 0),
            TotalSafetyReserveUnits = inventorySummary.Sum(i => i.TotalSafetyReserve ?? 0),
            LowStockAlertCount = lowStockCount,
            ExpiringBatchCount = expiringBatchCount,
            InventorySummary = inventorySummary,
            RequestStatusCounts = requestStatusCounts,
            ItemStockChart = itemStockChart
        };

        return View(model);
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
