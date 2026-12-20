using AidFlow.Web.Data;
using AidFlow.Web.Helpers;
using AidFlow.Web.Models.ViewModels;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers;

[Authorize(Roles = "WAREHOUSE,ADMIN")]
public class InventoryController : Controller
{
    private readonly IInventoryService _inventoryService;
    private readonly AidFlowDbContext _context;

    public InventoryController(IInventoryService inventoryService, AidFlowDbContext context)
    {
        _inventoryService = inventoryService;
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? warehouseId, int? supplyItemId, string? alertFilter, CancellationToken cancellationToken = default)
    {
        var model = await _inventoryService.GetInventoryDashboardAsync(warehouseId, supplyItemId, alertFilter, cancellationToken);
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Import(int? batchId = null, CancellationToken cancellationToken = default)
    {
        var model = new ImportInventoryViewModel
        {
            ExistingBatchId = batchId
        };
        await PopulateImportDropdownsAsync(model, cancellationToken);
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Import(ImportInventoryViewModel model, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            await PopulateImportDropdownsAsync(model, cancellationToken);
            return View(model);
        }

        var result = await _inventoryService.ImportAsync(
            model,
            User.GetUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.ErrorMessage ?? "Không thể nhập kho.");
            await PopulateImportDropdownsAsync(model, cancellationToken);
            return View(model);
        }

        TempData["SuccessMessage"] = "Đã nhập kho và ghi nhận giao dịch tồn kho (QĐ07).";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Adjust(int id, CancellationToken cancellationToken = default)
    {
        var model = await _inventoryService.BuildAdjustViewModelAsync(id, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Adjust(AdjustInventoryViewModel model, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            var reloaded = await _inventoryService.BuildAdjustViewModelAsync(model.BatchId, cancellationToken);
            if (reloaded is not null)
            {
                model.BatchCode = reloaded.BatchCode;
                model.WarehouseName = reloaded.WarehouseName;
                model.ItemName = reloaded.ItemName;
                model.Unit = reloaded.Unit;
                model.CurrentOnHandQty = reloaded.CurrentOnHandQty;
                model.ReservedQty = reloaded.ReservedQty;
                model.DamagedQty = reloaded.DamagedQty;
                model.ExpiredQty = reloaded.ExpiredQty;
                model.CurrentSafetyReserveQty = reloaded.CurrentSafetyReserveQty;
            }
            return View(model);
        }

        var result = await _inventoryService.AdjustAsync(
            model,
            User.GetUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.ErrorMessage ?? "Không thể điều chỉnh kiểm kê.");
            var reloaded = await _inventoryService.BuildAdjustViewModelAsync(model.BatchId, cancellationToken);
            if (reloaded is not null)
            {
                model.BatchCode = reloaded.BatchCode;
                model.WarehouseName = reloaded.WarehouseName;
                model.ItemName = reloaded.ItemName;
                model.Unit = reloaded.Unit;
                model.CurrentOnHandQty = reloaded.CurrentOnHandQty;
                model.ReservedQty = reloaded.ReservedQty;
                model.DamagedQty = reloaded.DamagedQty;
                model.ExpiredQty = reloaded.ExpiredQty;
                model.CurrentSafetyReserveQty = reloaded.CurrentSafetyReserveQty;
            }
            return View(model);
        }

        TempData["SuccessMessage"] = "Đã điều chỉnh kiểm kê và ghi lịch sử giao dịch kho.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> MarkStatus(int id, string? type = null, CancellationToken cancellationToken = default)
    {
        var model = await _inventoryService.BuildMarkStatusViewModelAsync(id, type, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkStatus(MarkBatchStatusViewModel model, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid)
        {
            var reloaded = await _inventoryService.BuildMarkStatusViewModelAsync(model.BatchId, model.ActionType, cancellationToken);
            if (reloaded is not null)
            {
                model.BatchCode = reloaded.BatchCode;
                model.WarehouseName = reloaded.WarehouseName;
                model.ItemName = reloaded.ItemName;
                model.Unit = reloaded.Unit;
                model.AvailableQty = reloaded.AvailableQty;
            }
            return View(model);
        }

        var result = await _inventoryService.MarkDamagedOrExpiredAsync(
            model,
            User.GetUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        if (!result.Succeeded)
        {
            ModelState.AddModelError(string.Empty, result.ErrorMessage ?? "Không thể ghi nhận hàng hỏng / hết hạn.");
            var reloaded = await _inventoryService.BuildMarkStatusViewModelAsync(model.BatchId, model.ActionType, cancellationToken);
            if (reloaded is not null)
            {
                model.BatchCode = reloaded.BatchCode;
                model.WarehouseName = reloaded.WarehouseName;
                model.ItemName = reloaded.ItemName;
                model.Unit = reloaded.Unit;
                model.AvailableQty = reloaded.AvailableQty;
            }
            return View(model);
        }

        TempData["SuccessMessage"] = "Đã ghi nhận hàng hư hỏng / hết hạn và tách khỏi tồn khả dụng (QĐ08).";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Transactions(int? warehouseId, int? supplyItemId, string? transactionType, CancellationToken cancellationToken = default)
    {
        var model = await _inventoryService.GetTransactionsAsync(warehouseId, supplyItemId, transactionType, cancellationToken);
        return View(model);
    }

    private async Task PopulateImportDropdownsAsync(ImportInventoryViewModel model, CancellationToken cancellationToken)
    {
        model.Warehouses = await _context.Warehouses
            .AsNoTracking()
            .Where(w => w.IsActive)
            .OrderBy(w => w.WarehouseName)
            .Select(w => new SelectListItem
            {
                Value = w.WarehouseId.ToString(),
                Text = $"{w.WarehouseCode} - {w.WarehouseName}"
            })
            .ToListAsync(cancellationToken);

        model.SupplyItems = await _context.SupplyItems
            .AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.ItemName)
            .Select(s => new SelectListItem
            {
                Value = s.SupplyItemId.ToString(),
                Text = $"{s.ItemCode} - {s.ItemName} ({s.Unit})"
            })
            .ToListAsync(cancellationToken);

        model.ExistingBatches = await _context.InventoryBatches
            .AsNoTracking()
            .Include(b => b.Warehouse)
            .Include(b => b.SupplyItem)
            .OrderBy(b => b.BatchCode)
            .Select(b => new SelectListItem
            {
                Value = b.BatchId.ToString(),
                Text = $"{b.BatchCode} | {b.Warehouse.WarehouseCode} - {b.SupplyItem.ItemName} (Tồn: {b.OnHandQty})"
            })
            .ToListAsync(cancellationToken);
    }
}
