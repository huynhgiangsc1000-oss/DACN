using AidFlow.Web.Data;
using AidFlow.Web.Helpers;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Models.ViewModels;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers;

[Authorize(Roles = "WAREHOUSE,ADMIN")]
public class WarehousesController : Controller
{
    private readonly AidFlowDbContext _context;
    private readonly IAuditLogService _auditLogService;

    public WarehousesController(AidFlowDbContext context, IAuditLogService auditLogService)
    {
        _context = context;
        _auditLogService = auditLogService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var warehouses = await _context.Warehouses
            .AsNoTracking()
            .Include(w => w.Area)
            .Include(w => w.ManagerUser)
            .Include(w => w.InventoryBatches)
            .OrderBy(w => w.WarehouseName)
            .ToListAsync(cancellationToken);

        var today = DateOnly.FromDateTime(DateTime.Today);
        var rows = warehouses.Select(warehouse =>
        {
            var availableItemIds = warehouse.InventoryBatches
                .Where(batch => (!batch.ExpiryDate.HasValue || batch.ExpiryDate.Value >= today)
                    && (batch.AvailableQty
                        ?? batch.OnHandQty - batch.ReservedQty - batch.DamagedQty - batch.ExpiredQty - batch.SafetyReserveQty) > 0)
                .Select(batch => batch.SupplyItemId)
                .Distinct()
                .Count();
            return new WarehouseListRowViewModel
            {
                WarehouseId = warehouse.WarehouseId,
                WarehouseCode = warehouse.WarehouseCode,
                WarehouseName = warehouse.WarehouseName,
                AreaName = warehouse.Area.AreaName,
                Address = warehouse.Address,
                ManagerName = warehouse.ManagerUser?.FullName,
                BatchCount = warehouse.InventoryBatches.Count,
                ItemCount = warehouse.InventoryBatches.Select(batch => batch.SupplyItemId).Distinct().Count(),
                AvailableItemCount = availableItemIds,
                IsActive = warehouse.IsActive
            };
        }).ToList();

        return View(rows);
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        var model = new WarehouseFormViewModel();
        await PopulateListsAsync(model, cancellationToken);
        return View("Form", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(WarehouseFormViewModel model, CancellationToken cancellationToken)
    {
        model.WarehouseCode = model.WarehouseCode?.Trim().ToUpperInvariant() ?? string.Empty;
        if (await _context.Warehouses.AnyAsync(w => w.WarehouseCode == model.WarehouseCode, cancellationToken))
        {
            ModelState.AddModelError(nameof(model.WarehouseCode), "Mã kho đã tồn tại.");
        }
        await ValidateReferencesAsync(model.AreaId, model.ManagerUserId, cancellationToken);

        if (!ModelState.IsValid)
        {
            await PopulateListsAsync(model, cancellationToken);
            return View("Form", model);
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        var warehouse = new Warehouse
        {
            WarehouseCode = model.WarehouseCode,
            WarehouseName = model.WarehouseName.Trim(),
            AreaId = model.AreaId,
            Address = model.Address.Trim(),
            Latitude = model.Latitude,
            Longitude = model.Longitude,
            ManagerUserId = model.ManagerUserId,
            IsActive = model.IsActive
        };
        _context.Warehouses.Add(warehouse);
        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            User.GetUserId(), "CREATE", "Warehouses", warehouse.WarehouseId.ToString(),
            newData: new { warehouse.WarehouseCode, warehouse.WarehouseName, warehouse.AreaId },
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TempData["SuccessMessage"] = "Đã tạo kho.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var warehouse = await _context.Warehouses
            .AsNoTracking()
            .SingleOrDefaultAsync(w => w.WarehouseId == id, cancellationToken);
        if (warehouse is null)
        {
            return NotFound();
        }

        var model = new WarehouseFormViewModel
        {
            WarehouseId = warehouse.WarehouseId,
            WarehouseCode = warehouse.WarehouseCode,
            WarehouseName = warehouse.WarehouseName,
            AreaId = warehouse.AreaId,
            Address = warehouse.Address,
            Latitude = warehouse.Latitude,
            Longitude = warehouse.Longitude,
            ManagerUserId = warehouse.ManagerUserId,
            IsActive = warehouse.IsActive
        };
        await PopulateListsAsync(model, cancellationToken);
        return View("Form", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(WarehouseFormViewModel model, CancellationToken cancellationToken)
    {
        model.WarehouseCode = model.WarehouseCode?.Trim().ToUpperInvariant() ?? string.Empty;
        if (await _context.Warehouses.AnyAsync(
            w => w.WarehouseCode == model.WarehouseCode && w.WarehouseId != model.WarehouseId,
            cancellationToken))
        {
            ModelState.AddModelError(nameof(model.WarehouseCode), "Mã kho đã được sử dụng.");
        }
        await ValidateReferencesAsync(model.AreaId, model.ManagerUserId, cancellationToken);

        var warehouse = await _context.Warehouses
            .SingleOrDefaultAsync(w => w.WarehouseId == model.WarehouseId, cancellationToken);
        if (warehouse is null)
        {
            return NotFound();
        }
        if (!ModelState.IsValid)
        {
            await PopulateListsAsync(model, cancellationToken);
            return View("Form", model);
        }

        var oldData = new { warehouse.WarehouseCode, warehouse.WarehouseName, warehouse.AreaId, warehouse.IsActive };
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        warehouse.WarehouseCode = model.WarehouseCode;
        warehouse.WarehouseName = model.WarehouseName.Trim();
        warehouse.AreaId = model.AreaId;
        warehouse.Address = model.Address.Trim();
        warehouse.Latitude = model.Latitude;
        warehouse.Longitude = model.Longitude;
        warehouse.ManagerUserId = model.ManagerUserId;
        warehouse.IsActive = model.IsActive;

        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            User.GetUserId(), "UPDATE", "Warehouses", warehouse.WarehouseId.ToString(),
            oldData: oldData,
            newData: new { warehouse.WarehouseCode, warehouse.WarehouseName, warehouse.AreaId, warehouse.IsActive },
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TempData["SuccessMessage"] = "Đã cập nhật thông tin kho.";
        return RedirectToAction(nameof(Index));
    }

    private async Task ValidateReferencesAsync(int areaId, int? managerUserId, CancellationToken cancellationToken)
    {
        if (!await _context.Areas.AnyAsync(a => a.AreaId == areaId && a.IsActive, cancellationToken))
        {
            ModelState.AddModelError(nameof(WarehouseFormViewModel.AreaId), "Khu vực không tồn tại hoặc đã ngừng hoạt động.");
        }
        if (managerUserId.HasValue
            && !await _context.Users.AnyAsync(
                u => u.UserId == managerUserId.Value
                    && u.IsActive
                    && !u.IsLocked
                    && u.UserRoles.Any(ur => ur.Role.RoleCode == "WAREHOUSE" || ur.Role.RoleCode == "ADMIN"),
                cancellationToken))
        {
            ModelState.AddModelError(nameof(WarehouseFormViewModel.ManagerUserId), "Người quản lý phải là tài khoản kho hoặc quản trị viên đang hoạt động.");
        }
    }

    private async Task PopulateListsAsync(WarehouseFormViewModel model, CancellationToken cancellationToken)
    {
        model.Areas = await _context.Areas
            .AsNoTracking()
            .Where(a => a.IsActive)
            .OrderBy(a => a.Province)
            .ThenBy(a => a.AreaName)
            .Select(a => new SelectListItem
            {
                Value = a.AreaId.ToString(),
                Text = a.AreaName
            })
            .ToListAsync(cancellationToken);

        model.Managers = await _context.Users
            .AsNoTracking()
            .Where(u => u.IsActive
                && !u.IsLocked
                && u.UserRoles.Any(ur => ur.Role.RoleCode == "WAREHOUSE" || ur.Role.RoleCode == "ADMIN"))
            .OrderBy(u => u.FullName)
            .Select(u => new SelectListItem
            {
                Value = u.UserId.ToString(),
                Text = u.FullName
            })
            .ToListAsync(cancellationToken);
    }
}
