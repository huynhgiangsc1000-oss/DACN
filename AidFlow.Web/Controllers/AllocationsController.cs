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

[Authorize(Roles = "COORDINATOR,ADMIN")]
public class AllocationsController : Controller
{
    private readonly AidFlowDbContext _context;
    private readonly IAuditLogService _auditLogService;
    private readonly IAllocationAutomationService _allocationAutomationService;

    public AllocationsController(
        AidFlowDbContext context,
        IAuditLogService auditLogService,
        IAllocationAutomationService allocationAutomationService)
    {
        _context = context;
        _auditLogService = auditLogService;
        _allocationAutomationService = allocationAutomationService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var requests = await _context.ReliefRequests
            .AsNoTracking()
            .AsSplitQuery()
            .Where(r => r.Status == "APPROVED" || r.Status == "ALLOCATED")
            .Include(r => r.Area)
            .Include(r => r.ReliefRequestItems)
                .ThenInclude(i => i.SupplyItem)
            .Include(r => r.AllocationPlans)
                .ThenInclude(a => a.StockIssueVouchers)
            .Include(r => r.AllocationPlans)
                .ThenInclude(a => a.AllocationItems)
                    .ThenInclude(ai => ai.Batch)
                        .ThenInclude(b => b.Warehouse)
            .Include(r => r.AllocationPlans)
                .ThenInclude(a => a.AllocationItems)
                    .ThenInclude(ai => ai.SupplyItem)
            .OrderByDescending(r => r.UrgencyLevel)
            .ThenBy(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        return View(requests);
    }

    [HttpGet]
    public async Task<IActionResult> Create(int requestId, CancellationToken cancellationToken)
    {
        var model = await BuildViewModelAsync(requestId, null, cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateAllocationViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            var reloaded = await BuildViewModelAsync(model.RequestId, model, cancellationToken);
            return reloaded is null ? NotFound() : View(reloaded);
        }

        var selectedLines = model.Items.Where(i => i.Quantity > 0).ToList();
        if (selectedLines.Count == 0
            || selectedLines.Any(i => !i.BatchId.HasValue)
            || selectedLines.GroupBy(i => i.RequestItemId).Any(g => g.Count() > 1))
        {
            ModelState.AddModelError(string.Empty, "Chọn ít nhất một lô hàng, nhập số lượng và không gửi trùng mặt hàng.");
            var reloaded = await BuildViewModelAsync(model.RequestId, model, cancellationToken);
            return reloaded is null ? NotFound() : View(reloaded);
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        try
        {
            var request = await _context.ReliefRequests
                .FromSqlInterpolated($"SELECT * FROM dbo.ReliefRequests WITH (UPDLOCK, ROWLOCK) WHERE RequestId = {model.RequestId}")
                .SingleOrDefaultAsync(cancellationToken);

            if (request is null)
            {
                return NotFound();
            }

            if (request.Status is not ("APPROVED" or "ALLOCATED"))
            {
                ModelState.AddModelError(string.Empty, "Chỉ yêu cầu đã được phê duyệt mới được phân bổ (QĐ03).");
                await transaction.RollbackAsync(cancellationToken);
                var reloaded = await BuildViewModelAsync(model.RequestId, model, cancellationToken);
                return reloaded is null ? NotFound() : View(reloaded);
            }

            var requestItems = await _context.ReliefRequestItems
                .Where(i => i.RequestId == request.RequestId)
                .ToDictionaryAsync(i => i.RequestItemId, cancellationToken);

            var allocation = new AllocationPlan
            {
                AllocationCode = $"AL-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..38],
                RequestId = request.RequestId,
                CoordinatorId = User.GetUserId(),
                Status = "CONFIRMED",
                CreatedAt = DateTime.UtcNow,
                Note = model.Note?.Trim()
            };
            _context.AllocationPlans.Add(allocation);

            var lockedBatches = new Dictionary<int, InventoryBatch>();
            foreach (var line in selectedLines)
            {
                if (!requestItems.TryGetValue(line.RequestItemId, out var demand)
                    || demand.SupplyItemId <= 0
                    || !line.BatchId.HasValue)
                {
                    ModelState.AddModelError(string.Empty, "Dữ liệu mặt hàng phân bổ không hợp lệ.");
                    await transaction.RollbackAsync(cancellationToken);
                    var reloaded = await BuildViewModelAsync(model.RequestId, model, cancellationToken);
                    return reloaded is null ? NotFound() : View(reloaded);
                }

                if (!demand.VerifiedQty.HasValue || demand.VerifiedQty.Value <= 0)
                {
                    ModelState.AddModelError(string.Empty, "Mặt hàng chưa có số lượng xác minh hợp lệ.");
                    await transaction.RollbackAsync(cancellationToken);
                    var reloaded = await BuildViewModelAsync(model.RequestId, model, cancellationToken);
                    return reloaded is null ? NotFound() : View(reloaded);
                }

                var previouslyAllocated = await _context.AllocationItems
                    .Where(i => i.SupplyItemId == demand.SupplyItemId
                        && i.Allocation.RequestId == request.RequestId
                        && i.Allocation.Status != "CANCELLED")
                    .SumAsync(i => (int?)i.AllocatedQty, cancellationToken) ?? 0;

                var requestedForItem = selectedLines
                    .Where(i => i.RequestItemId == line.RequestItemId)
                    .Sum(i => i.Quantity);
                if (previouslyAllocated + requestedForItem > demand.VerifiedQty.Value)
                {
                    ModelState.AddModelError(string.Empty,
                        $"Số lượng phân bổ cho {demand.SupplyItemId} vượt nhu cầu đã xác minh.");
                    await transaction.RollbackAsync(cancellationToken);
                    var reloaded = await BuildViewModelAsync(model.RequestId, model, cancellationToken);
                    return reloaded is null ? NotFound() : View(reloaded);
                }

                var batch = await _context.InventoryBatches
                    .FromSqlInterpolated($"SELECT * FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK) WHERE BatchId = {line.BatchId.Value}")
                    .SingleOrDefaultAsync(cancellationToken);
                if (batch is null
                    || batch.SupplyItemId != demand.SupplyItemId
                    || (batch.ExpiryDate.HasValue && batch.ExpiryDate.Value < DateOnly.FromDateTime(DateTime.Today)))
                {
                    ModelState.AddModelError(string.Empty, "Lô hàng không phù hợp hoặc đã hết hạn.");
                    await transaction.RollbackAsync(cancellationToken);
                    var reloaded = await BuildViewModelAsync(model.RequestId, model, cancellationToken);
                    return reloaded is null ? NotFound() : View(reloaded);
                }

                var available = batch.OnHandQty - batch.ReservedQty - batch.DamagedQty - batch.ExpiredQty - batch.SafetyReserveQty;
                var reservedInThisSubmission = selectedLines
                    .Where(i => i.BatchId == batch.BatchId)
                    .Sum(i => i.Quantity);
                if (line.Quantity <= 0 || reservedInThisSubmission > available)
                {
                    ModelState.AddModelError(string.Empty, $"Lô {batch.BatchCode} không còn đủ hàng khả dụng (QĐ05, QĐ06, QĐ08).");
                    await transaction.RollbackAsync(cancellationToken);
                    var reloaded = await BuildViewModelAsync(model.RequestId, model, cancellationToken);
                    return reloaded is null ? NotFound() : View(reloaded);
                }

                lockedBatches[batch.BatchId] = batch;
                batch.ReservedQty += line.Quantity;
                batch.UpdatedAt = DateTime.UtcNow;
                allocation.AllocationItems.Add(new AllocationItem
                {
                    BatchId = batch.BatchId,
                    SupplyItemId = demand.SupplyItemId,
                    AllocatedQty = line.Quantity,
                    IssuedQty = 0
                });
            }

            request.Status = "ALLOCATED";
            request.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);

            var transactionIndex = 0;
            foreach (var item in allocation.AllocationItems)
            {
                var batch = lockedBatches[item.BatchId];
                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionCode = $"RES-{allocation.AllocationId}-{++transactionIndex}",
                    BatchId = batch.BatchId,
                    TransactionType = "RESERVE",
                    Quantity = item.AllocatedQty,
                    BeforeOnHand = batch.OnHandQty,
                    AfterOnHand = batch.OnHandQty,
                    ReferenceType = "ALLOCATION",
                    ReferenceId = allocation.AllocationId,
                    PerformedBy = User.GetUserId(),
                    PerformedAt = DateTime.UtcNow,
                    Note = $"Giữ chỗ theo {allocation.AllocationCode}"
                });
            }

            await _context.SaveChangesAsync(cancellationToken);
            var vouchersCreated = await _allocationAutomationService.EnsureIssueVouchersCreatedAsync(
                allocation.AllocationId, User.GetUserId(), cancellationToken);

            await _auditLogService.LogAsync(
                User.GetUserId(), "ALLOCATE", "AllocationPlans", allocation.AllocationId.ToString(),
                newData: new { allocation.AllocationCode, allocation.RequestId, ItemCount = allocation.AllocationItems.Count, VouchersCreated = vouchersCreated },
                reason: model.Note, ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken: cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            TempData["SuccessMessage"] = $"Đã xác nhận phương án phân bổ, giữ chỗ tồn kho và lập sẵn {vouchersCreated} phiếu xuất kho.";
            return RedirectToAction(nameof(Index));
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            ModelState.AddModelError(string.Empty, "Tồn kho vừa được cập nhật bởi người khác. Tải lại trang và thử lại.");
            var reloaded = await BuildViewModelAsync(model.RequestId, model, cancellationToken);
            return reloaded is null ? NotFound() : View(reloaded);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(int id, string reason, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
        {
            TempData["ErrorMessage"] = "Nhập lý do hủy hoặc điều chỉnh phương án (tối đa 500 ký tự).";
            return RedirectToAction(nameof(Index));
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var allocation = await _context.AllocationPlans
            .Include(a => a.AllocationItems)
            .Include(a => a.StockIssueVouchers)
                .ThenInclude(v => v.StockIssueItems)
            .SingleOrDefaultAsync(a => a.AllocationId == id, cancellationToken);
        if (allocation is null)
        {
            return NotFound();
        }

        if (allocation.Status != "CONFIRMED"
            || allocation.StockIssueVouchers.Any(v => v.Status == "ISSUED"))
        {
            TempData["ErrorMessage"] = "Chỉ có thể hủy phương án khi chưa xuất kho thực tế.";
            return RedirectToAction(nameof(Index));
        }

        foreach (var voucher in allocation.StockIssueVouchers.Where(v => v.Status != "ISSUED").ToList())
        {
            if (voucher.StockIssueItems.Count > 0)
            {
                _context.StockIssueItems.RemoveRange(voucher.StockIssueItems);
            }
            _context.StockIssueVouchers.Remove(voucher);
        }

        foreach (var item in allocation.AllocationItems)
        {
            var batch = await _context.InventoryBatches
                .FromSqlInterpolated($"SELECT * FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK) WHERE BatchId = {item.BatchId}")
                .SingleAsync(cancellationToken);
            var releaseQty = item.AllocatedQty - item.IssuedQty;
            if (releaseQty <= 0 || batch.ReservedQty < releaseQty)
            {
                TempData["ErrorMessage"] = "Không thể giải phóng giữ chỗ do số dư tồn kho không hợp lệ.";
                await transaction.RollbackAsync(cancellationToken);
                return RedirectToAction(nameof(Index));
            }

            batch.ReservedQty -= releaseQty;
            batch.UpdatedAt = DateTime.UtcNow;
            _context.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionCode = $"REL-{allocation.AllocationId}-{item.AllocationItemId}",
                BatchId = batch.BatchId,
                TransactionType = "RELEASE_RESERVE",
                Quantity = releaseQty,
                BeforeOnHand = batch.OnHandQty,
                AfterOnHand = batch.OnHandQty,
                ReferenceType = "ALLOCATION",
                ReferenceId = allocation.AllocationId,
                PerformedBy = User.GetUserId(),
                PerformedAt = DateTime.UtcNow,
                Note = reason.Trim()
            });
        }

        allocation.Status = "CANCELLED";
        allocation.UpdatedAt = DateTime.UtcNow;
        var request = await _context.ReliefRequests.SingleAsync(r => r.RequestId == allocation.RequestId, cancellationToken);
        var hasOtherPlan = await _context.AllocationPlans.AnyAsync(
            a => a.RequestId == request.RequestId && a.AllocationId != id
                && (a.Status == "CONFIRMED" || a.Status == "ISSUED"),
            cancellationToken);
        if (!hasOtherPlan)
        {
            request.Status = "APPROVED";
            request.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            User.GetUserId(), "RELEASE_RESERVE", "AllocationPlans", allocation.AllocationId.ToString(),
            newData: new { allocation.Status }, reason: reason.Trim(),
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TempData["SuccessMessage"] = "Đã hủy phương án và giải phóng số lượng giữ chỗ.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AutoAllocate(int requestId, bool autoConfirm = false, CancellationToken cancellationToken = default)
    {
        var result = await _allocationAutomationService.AutoAllocateRequestAsync(
            requestId,
            User.GetUserId(),
            autoConfirm,
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        TempData[result.Success ? "SuccessMessage" : "ErrorMessage"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmDraft(int id, CancellationToken cancellationToken = default)
    {
        var result = await _allocationAutomationService.ConfirmDraftAsync(
            id,
            User.GetUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        TempData[result.Success ? "SuccessMessage" : "ErrorMessage"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelDraft(int id, CancellationToken cancellationToken = default)
    {
        var result = await _allocationAutomationService.CancelDraftAsync(
            id,
            User.GetUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        TempData[result.Success ? "SuccessMessage" : "ErrorMessage"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> BatchFairShare(CancellationToken cancellationToken = default)
    {
        var result = await _allocationAutomationService.BatchPriorityFairShareAllocateAsync(
            User.GetUserId(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        TempData[result.Success ? "SuccessMessage" : "ErrorMessage"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    private async Task<CreateAllocationViewModel?> BuildViewModelAsync(
        int requestId,
        CreateAllocationViewModel? posted,
        CancellationToken cancellationToken)
    {
        var request = await _context.ReliefRequests
            .AsNoTracking()
            .Include(r => r.Area)
            .Include(r => r.ReliefRequestItems)
                .ThenInclude(i => i.SupplyItem)
            .SingleOrDefaultAsync(r => r.RequestId == requestId, cancellationToken);

        if (request is null || request.Status is not ("APPROVED" or "ALLOCATED"))
        {
            return null;
        }

        var existingAllocationByItem = await _context.AllocationItems
            .Where(i => i.Allocation.RequestId == requestId && i.Allocation.Status != "CANCELLED")
            .GroupBy(i => i.SupplyItemId)
            .Select(g => new { SupplyItemId = g.Key, Quantity = g.Sum(i => i.AllocatedQty) })
            .ToDictionaryAsync(g => g.SupplyItemId, g => g.Quantity, cancellationToken);

        var model = posted ?? new CreateAllocationViewModel { RequestId = requestId };
        model.RequestId = request.RequestId;
        model.RequestCode = request.RequestCode;
        model.AreaName = request.Area.AreaName;
        model.RequestStatus = request.Status;
        var demandLines = new List<AllocationDemandLineViewModel>();
        foreach (var item in request.ReliefRequestItems)
        {
            var line = posted?.Items.FirstOrDefault(i => i.RequestItemId == item.RequestItemId);
            demandLines.Add(new AllocationDemandLineViewModel
            {
                RequestItemId = item.RequestItemId,
                SupplyItemId = item.SupplyItemId,
                ItemName = item.SupplyItem.ItemName,
                Unit = item.SupplyItem.Unit,
                VerifiedQty = item.VerifiedQty ?? 0,
                PreviouslyAllocatedQty = existingAllocationByItem.GetValueOrDefault(item.SupplyItemId),
                BatchId = line?.BatchId,
                Quantity = line?.Quantity ?? 0,
                AvailableBatches = await GetAvailableBatchesAsync(item.SupplyItemId, cancellationToken)
            });
        }
        model.Items = demandLines;

        return model;
    }

    private async Task<List<Microsoft.AspNetCore.Mvc.Rendering.SelectListItem>> GetAvailableBatchesAsync(
        int supplyItemId,
        CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var batches = await _context.InventoryBatches
            .AsNoTracking()
            .Include(b => b.Warehouse)
            .Where(b => b.SupplyItemId == supplyItemId
                && b.AvailableQty > 0
                && (b.ExpiryDate == null || b.ExpiryDate >= today))
            .OrderBy(b => b.ExpiryDate == null)
            .ThenBy(b => b.ExpiryDate)
            .ThenBy(b => b.BatchCode)
            .ToListAsync(cancellationToken);

        return batches.Select(b => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem
        {
            Value = b.BatchId.ToString(),
            Text = $"{b.BatchCode} - {b.Warehouse.WarehouseName}: {b.AvailableQty} còn khả dụng"
        }).ToList();
    }
}
