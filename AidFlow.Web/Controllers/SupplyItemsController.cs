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
public class SupplyItemsController : Controller
{
    private readonly AidFlowDbContext _context;
    private readonly IAuditLogService _auditLogService;

    public SupplyItemsController(AidFlowDbContext context, IAuditLogService auditLogService)
    {
        _context = context;
        _auditLogService = auditLogService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? keyword, bool includeInactive = true, CancellationToken cancellationToken = default)
    {
        var query = _context.SupplyItems
            .AsNoTracking()
            .Include(i => i.Category)
            .Include(i => i.InventoryBatches)
            .AsQueryable();

        if (!includeInactive)
        {
            query = query.Where(i => i.IsActive);
        }
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var search = keyword.Trim();
            query = query.Where(i => i.ItemCode.Contains(search) || i.ItemName.Contains(search));
        }

        var items = await query
            .OrderBy(i => i.Category.CategoryName)
            .ThenBy(i => i.ItemName)
            .ToListAsync(cancellationToken);

        ViewData["Keyword"] = keyword;
        ViewData["IncludeInactive"] = includeInactive;
        return View(items.Select(item => new SupplyItemListRowViewModel
        {
            SupplyItemId = item.SupplyItemId,
            ItemCode = item.ItemCode,
            ItemName = item.ItemName,
            CategoryName = item.Category.CategoryName,
            Unit = item.Unit,
            MinStockAlert = item.MinStockAlert,
            HasExpiryDate = item.HasExpiryDate,
            IsActive = item.IsActive,
            BatchCount = item.InventoryBatches.Count
        }).ToList());
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        var model = new SupplyItemFormViewModel();
        await PopulateCategoriesAsync(model, cancellationToken);
        return View("Form", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(SupplyItemFormViewModel model, CancellationToken cancellationToken)
    {
        model.ItemCode = model.ItemCode?.Trim().ToUpperInvariant() ?? string.Empty;
        model.ItemName = model.ItemName?.Trim() ?? string.Empty;
        model.Unit = model.Unit?.Trim() ?? string.Empty;

        if (await _context.SupplyItems.AnyAsync(i => i.ItemCode == model.ItemCode, cancellationToken))
        {
            ModelState.AddModelError(nameof(model.ItemCode), "Mã mặt hàng đã tồn tại.");
        }
        if (!await _context.SupplyCategories.AnyAsync(c => c.CategoryId == model.CategoryId, cancellationToken))
        {
            ModelState.AddModelError(nameof(model.CategoryId), "Nhóm hàng không hợp lệ.");
        }
        if (!ModelState.IsValid)
        {
            await PopulateCategoriesAsync(model, cancellationToken);
            return View("Form", model);
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        var item = new SupplyItem
        {
            CategoryId = model.CategoryId,
            ItemCode = model.ItemCode,
            ItemName = model.ItemName,
            Unit = model.Unit,
            MinStockAlert = model.MinStockAlert,
            HasExpiryDate = model.HasExpiryDate,
            IsActive = model.IsActive
        };
        _context.SupplyItems.Add(item);
        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            User.GetUserId(), "CREATE", "SupplyItems", item.SupplyItemId.ToString(),
            newData: new { item.ItemCode, item.ItemName, item.CategoryId },
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TempData["SuccessMessage"] = "Đã tạo mặt hàng cứu trợ.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        var item = await _context.SupplyItems
            .AsNoTracking()
            .SingleOrDefaultAsync(i => i.SupplyItemId == id, cancellationToken);
        if (item is null)
        {
            return NotFound();
        }

        var model = new SupplyItemFormViewModel
        {
            SupplyItemId = item.SupplyItemId,
            CategoryId = item.CategoryId,
            ItemCode = item.ItemCode,
            ItemName = item.ItemName,
            Unit = item.Unit,
            MinStockAlert = item.MinStockAlert,
            HasExpiryDate = item.HasExpiryDate,
            IsActive = item.IsActive
        };
        await PopulateCategoriesAsync(model, cancellationToken);
        return View("Form", model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(SupplyItemFormViewModel model, CancellationToken cancellationToken)
    {
        model.ItemCode = model.ItemCode?.Trim().ToUpperInvariant() ?? string.Empty;
        model.ItemName = model.ItemName?.Trim() ?? string.Empty;
        model.Unit = model.Unit?.Trim() ?? string.Empty;

        if (await _context.SupplyItems.AnyAsync(
            i => i.ItemCode == model.ItemCode && i.SupplyItemId != model.SupplyItemId,
            cancellationToken))
        {
            ModelState.AddModelError(nameof(model.ItemCode), "Mã mặt hàng đã được sử dụng.");
        }
        if (!await _context.SupplyCategories.AnyAsync(c => c.CategoryId == model.CategoryId, cancellationToken))
        {
            ModelState.AddModelError(nameof(model.CategoryId), "Nhóm hàng không hợp lệ.");
        }

        var item = await _context.SupplyItems
            .SingleOrDefaultAsync(i => i.SupplyItemId == model.SupplyItemId, cancellationToken);
        if (item is null)
        {
            return NotFound();
        }
        if (!ModelState.IsValid)
        {
            await PopulateCategoriesAsync(model, cancellationToken);
            return View("Form", model);
        }

        var oldData = new { item.CategoryId, item.ItemCode, item.ItemName, item.Unit, item.IsActive };
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        item.CategoryId = model.CategoryId;
        item.ItemCode = model.ItemCode;
        item.ItemName = model.ItemName;
        item.Unit = model.Unit;
        item.MinStockAlert = model.MinStockAlert;
        item.HasExpiryDate = model.HasExpiryDate;
        item.IsActive = model.IsActive;

        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            User.GetUserId(), "UPDATE", "SupplyItems", item.SupplyItemId.ToString(),
            oldData: oldData,
            newData: new { item.CategoryId, item.ItemCode, item.ItemName, item.Unit, item.IsActive },
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TempData["SuccessMessage"] = "Đã cập nhật danh mục mặt hàng.";
        return RedirectToAction(nameof(Index));
    }

    private async Task PopulateCategoriesAsync(SupplyItemFormViewModel model, CancellationToken cancellationToken)
    {
        model.Categories = await _context.SupplyCategories
            .AsNoTracking()
            .OrderBy(c => c.CategoryName)
            .Select(c => new SelectListItem
            {
                Value = c.CategoryId.ToString(),
                Text = c.CategoryName
            })
            .ToListAsync(cancellationToken);
    }
}
