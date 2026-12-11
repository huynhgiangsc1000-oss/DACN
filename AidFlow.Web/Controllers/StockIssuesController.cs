using System.Data;
using AidFlow.Web.Data;
using AidFlow.Web.Helpers;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Models.ViewModels;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers;

[Authorize(Roles = "WAREHOUSE,ADMIN")]
public class StockIssuesController : Controller
{
    private readonly AidFlowDbContext _context;
    private readonly IAuditLogService _auditLogService;

    public StockIssuesController(AidFlowDbContext context, IAuditLogService auditLogService)
    {
        _context = context;
        _auditLogService = auditLogService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var model = new StockIssueIndexViewModel
        {
            Allocations = await _context.AllocationPlans
                .AsNoTracking()
                .Where(a => a.Status == "CONFIRMED")
                .Include(a => a.Request)
                .Include(a => a.Coordinator)
                .Include(a => a.AllocationItems)
                    .ThenInclude(i => i.Batch)
                        .ThenInclude(b => b.Warehouse)
                .Include(a => a.AllocationItems)
                    .ThenInclude(i => i.SupplyItem)
                .Include(a => a.StockIssueVouchers)
                    .ThenInclude(v => v.Warehouse)
                .OrderBy(a => a.CreatedAt)
                .ToListAsync(cancellationToken)
        };
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateVouchers(int allocationId, CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var allocation = await _context.AllocationPlans
            .FromSqlInterpolated($"SELECT * FROM dbo.AllocationPlans WITH (UPDLOCK, ROWLOCK) WHERE AllocationId = {allocationId}")
            .SingleOrDefaultAsync(cancellationToken);
        if (allocation is null)
        {
            return NotFound();
        }

        if (allocation.Status != "CONFIRMED"
            || await _context.StockIssueVouchers.AnyAsync(v => v.AllocationId == allocationId, cancellationToken))
        {
            TempData["ErrorMessage"] = "Phương án không còn ở trạng thái xác nhận hoặc đã có phiếu xuất.";
            return RedirectToAction(nameof(Index));
        }

        var allocationItems = await _context.AllocationItems
            .Include(i => i.Batch)
            .Where(i => i.AllocationId == allocationId)
            .ToListAsync(cancellationToken);
        if (allocationItems.Count == 0)
        {
            TempData["ErrorMessage"] = "Phương án không có mặt hàng để xuất.";
            return RedirectToAction(nameof(Index));
        }

        foreach (var warehouseGroup in allocationItems.GroupBy(i => i.Batch.WarehouseId))
        {
            var voucher = new StockIssueVoucher
            {
                VoucherCode = $"PX-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..38],
                AllocationId = allocationId,
                WarehouseId = warehouseGroup.Key,
                WarehouseStaffId = User.GetUserId(),
                QrcodeValue = $"AIDFLOW:VOUCHER:{allocationId}:{Guid.NewGuid():N}",
                Status = "CREATED",
                Note = "Phiếu xuất được tạo từ phương án phân bổ đã xác nhận."
            };

            foreach (var item in warehouseGroup)
            {
                voucher.StockIssueItems.Add(new StockIssueItem
                {
                    BatchId = item.BatchId,
                    SupplyItemId = item.SupplyItemId,
                    PlannedQty = item.AllocatedQty - item.IssuedQty,
                    ActualIssuedQty = 0
                });
            }

            _context.StockIssueVouchers.Add(voucher);
        }

        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            User.GetUserId(), "CREATE_ISSUE_VOUCHERS", "AllocationPlans", allocationId.ToString(),
            newData: new { VoucherCount = allocationItems.Select(i => i.Batch.WarehouseId).Distinct().Count() },
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TempData["SuccessMessage"] = "Đã tạo phiếu xuất cho từng kho trong phương án.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Voucher(int id, CancellationToken cancellationToken)
    {
        var model = await BuildVoucherViewModelAsync(id, null, cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmIssued(ConfirmStockIssueViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            var reloaded = await BuildVoucherViewModelAsync(model.VoucherId, model, cancellationToken);
            return reloaded is null ? NotFound() : View("Voucher", reloaded);
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var voucher = await _context.StockIssueVouchers
            .Include(v => v.StockIssueItems)
            .Include(v => v.Allocation)
                .ThenInclude(a => a.AllocationItems)
            .SingleOrDefaultAsync(v => v.VoucherId == model.VoucherId, cancellationToken);

        if (voucher is null)
        {
            return NotFound();
        }
        if (voucher.Status != "CREATED" || voucher.Allocation.Status != "CONFIRMED")
        {
            TempData["ErrorMessage"] = "Phiếu xuất hoặc phương án không còn ở trạng thái có thể xuất kho.";
            return RedirectToAction(nameof(Index));
        }

        var postedGroups = model.Items.GroupBy(i => i.IssueItemId).ToList();
        if (postedGroups.Any(group => group.Count() > 1))
        {
            ModelState.AddModelError(string.Empty, "Không được gửi trùng mặt hàng xuất kho.");
            await transaction.RollbackAsync(cancellationToken);
            var reloaded = await BuildVoucherViewModelAsync(model.VoucherId, model, cancellationToken);
            return reloaded is null ? NotFound() : View("Voucher", reloaded);
        }

        var postedQuantities = postedGroups.ToDictionary(g => g.Key, g => g.First().ActualIssuedQty);
        if (postedQuantities.Count != voucher.StockIssueItems.Count
            || voucher.StockIssueItems.Any(i => !postedQuantities.ContainsKey(i.IssueItemId)))
        {
            ModelState.AddModelError(string.Empty, "Danh sách mặt hàng xuất kho không hợp lệ.");
            await transaction.RollbackAsync(cancellationToken);
            var reloaded = await BuildVoucherViewModelAsync(model.VoucherId, model, cancellationToken);
            return reloaded is null ? NotFound() : View("Voucher", reloaded);
        }

        var index = 0;
        foreach (var issueItem in voucher.StockIssueItems)
        {
            var actualQty = postedQuantities[issueItem.IssueItemId];
            var batch = await _context.InventoryBatches
                .FromSqlInterpolated($"SELECT * FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK) WHERE BatchId = {issueItem.BatchId}")
                .SingleAsync(cancellationToken);

            if (actualQty < 0 || actualQty > issueItem.PlannedQty
                || batch.OnHandQty < actualQty || batch.ReservedQty < issueItem.PlannedQty)
            {
                ModelState.AddModelError(string.Empty, $"Tồn kho hoặc số lượng giữ chỗ của lô {batch.BatchCode} không đủ.");
                await transaction.RollbackAsync(cancellationToken);
                var reloaded = await BuildVoucherViewModelAsync(model.VoucherId, model, cancellationToken);
                return reloaded is null ? NotFound() : View("Voucher", reloaded);
            }

            var previousOnHand = batch.OnHandQty;
            batch.OnHandQty -= actualQty;
            batch.ReservedQty -= issueItem.PlannedQty;
            batch.UpdatedAt = DateTime.UtcNow;
            issueItem.ActualIssuedQty = actualQty;

            if (actualQty > 0)
            {
                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionCode = $"EXP-{voucher.VoucherId}-{issueItem.IssueItemId}",
                    BatchId = batch.BatchId,
                    TransactionType = "EXPORT",
                    Quantity = actualQty,
                    BeforeOnHand = previousOnHand,
                    AfterOnHand = batch.OnHandQty,
                    ReferenceType = "STOCK_ISSUE",
                    ReferenceId = voucher.VoucherId,
                    PerformedBy = User.GetUserId(),
                    PerformedAt = DateTime.UtcNow,
                    Note = $"Xuất theo phiếu {voucher.VoucherCode}"
                });
            }

            var releaseQty = issueItem.PlannedQty - actualQty;
            if (releaseQty > 0)
            {
                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionCode = $"REL-ISS-{voucher.VoucherId}-{issueItem.IssueItemId}",
                    BatchId = batch.BatchId,
                    TransactionType = "RELEASE_RESERVE",
                    Quantity = releaseQty,
                    BeforeOnHand = batch.OnHandQty,
                    AfterOnHand = batch.OnHandQty,
                    ReferenceType = "STOCK_ISSUE",
                    ReferenceId = voucher.VoucherId,
                    PerformedBy = User.GetUserId(),
                    PerformedAt = DateTime.UtcNow,
                    Note = "Giải phóng phần giữ chỗ không xuất thực tế."
                });
            }

            var allocationItem = voucher.Allocation.AllocationItems
                .Single(i => i.BatchId == issueItem.BatchId && i.SupplyItemId == issueItem.SupplyItemId);
            allocationItem.IssuedQty = actualQty;
            index++;
        }

        voucher.Status = "ISSUED";
        voucher.IssuedAt = DateTime.UtcNow;
        var otherUnissuedVouchers = await _context.StockIssueVouchers
            .AnyAsync(v => v.AllocationId == voucher.AllocationId
                && v.VoucherId != voucher.VoucherId && v.Status != "ISSUED",
                cancellationToken);
        if (!otherUnissuedVouchers)
        {
            voucher.Allocation.Status = "ISSUED";
            var request = await _context.ReliefRequests
                .SingleAsync(r => r.RequestId == voucher.Allocation.RequestId, cancellationToken);
            if (request.Status == "ALLOCATED")
            {
                request.Status = "DELIVERING";
            }
            request.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            User.GetUserId(), "EXPORT", "StockIssueVouchers", voucher.VoucherId.ToString(),
            newData: new { voucher.VoucherCode, voucher.Status, ItemCount = index },
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TempData["SuccessMessage"] = "Đã xác nhận xuất kho, cập nhật tồn thực tế và ghi lịch sử giao dịch.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<ConfirmStockIssueViewModel?> BuildVoucherViewModelAsync(
        int voucherId,
        ConfirmStockIssueViewModel? posted,
        CancellationToken cancellationToken)
    {
        var voucher = await _context.StockIssueVouchers
            .AsNoTracking()
            .Include(v => v.Warehouse)
            .Include(v => v.Allocation)
                .ThenInclude(a => a.Request)
            .Include(v => v.StockIssueItems)
                .ThenInclude(i => i.SupplyItem)
            .Include(v => v.StockIssueItems)
                .ThenInclude(i => i.Batch)
            .SingleOrDefaultAsync(v => v.VoucherId == voucherId, cancellationToken);
        if (voucher is null)
        {
            return null;
        }

        return new ConfirmStockIssueViewModel
        {
            VoucherId = voucherId,
            Voucher = voucher,
            Items = voucher.StockIssueItems.Select(item => new StockIssueLineViewModel
            {
                IssueItemId = item.IssueItemId,
                ItemName = item.SupplyItem.ItemName,
                BatchCode = item.Batch.BatchCode,
                Unit = item.SupplyItem.Unit,
                PlannedQty = item.PlannedQty,
                ActualIssuedQty = posted?.Items.FirstOrDefault(i => i.IssueItemId == item.IssueItemId)?.ActualIssuedQty ?? item.PlannedQty
            }).ToList()
        };
    }
}
