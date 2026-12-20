using AidFlow.Web.Data;
using AidFlow.Web.Helpers;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Models.ViewModels;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers;

[Authorize(Roles = "COORDINATOR,WAREHOUSE,ADMIN")]
public class DiscrepanciesController : Controller
{
    private readonly AidFlowDbContext _context;
    private readonly IAuditLogService _auditLogService;

    public DiscrepanciesController(AidFlowDbContext context, IAuditLogService auditLogService)
    {
        _context = context;
        _auditLogService = auditLogService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var model = new ResolveDiscrepancyViewModel
        {
            Reports = await _context.DiscrepancyReports
                .AsNoTracking()
                .Include(r => r.DeliveryOrder)
                    .ThenInclude(d => d.Request)
                .Include(r => r.DeliveryOrder)
                    .ThenInclude(d => d.DeliveryItems)
                .Include(r => r.SupplyItem)
                .Include(r => r.ReportedByNavigation)
                .Include(r => r.ResolvedByNavigation)
                .OrderBy(r => r.ResolutionStatus)
                .ThenByDescending(r => r.CreatedAt)
                .ToListAsync(cancellationToken)
        };
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Resolve(ResolveDiscrepancyViewModel model, CancellationToken cancellationToken)
    {
        if (model.ResolutionAction is not ("NOTE_ONLY" or "RETURN_TO_STOCK" or "CREATE_MAKEUP_ALLOCATION"))
        {
            TempData["ErrorMessage"] = "Hành động xử lý đối soát không hợp lệ.";
            return RedirectToAction(nameof(Index));
        }

        if (model.ResolutionAction == "RETURN_TO_STOCK"
            && !User.IsInRole("WAREHOUSE") && !User.IsInRole("ADMIN"))
        {
            return Forbid();
        }

        if (model.ResolutionAction == "CREATE_MAKEUP_ALLOCATION"
            && !User.IsInRole("COORDINATOR") && !User.IsInRole("ADMIN"))
        {
            return Forbid();
        }

        if (!ModelState.IsValid)
        {
            return await Index(cancellationToken);
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(
            System.Data.IsolationLevel.Serializable, cancellationToken);

        var report = await _context.DiscrepancyReports
            .FromSqlInterpolated($"SELECT * FROM dbo.DiscrepancyReports WITH (UPDLOCK, ROWLOCK) WHERE DiscrepancyId = {model.DiscrepancyId}")
            .Include(r => r.DeliveryOrder)
                .ThenInclude(d => d.DeliveryItems)
            .Include(r => r.SupplyItem)
            .SingleOrDefaultAsync(r => r.DiscrepancyId == model.DiscrepancyId, cancellationToken);

        if (report is null)
        {
            return NotFound();
        }
        if (report.ResolutionStatus != "OPEN")
        {
            await transaction.RollbackAsync(cancellationToken);
            TempData["ErrorMessage"] = "Biên bản này đã được xử lý trước đó.";
            return RedirectToAction(nameof(Index));
        }

        var actionQty = model.ActionQty ?? 0;
        if (model.ResolutionAction != "NOTE_ONLY" && (actionQty <= 0 || actionQty > report.IssuedQty))
        {
            await transaction.RollbackAsync(cancellationToken);
            TempData["ErrorMessage"] = $"Số lượng xử lý phải lớn hơn 0 và không vượt quá số đã xuất ({report.IssuedQty}).";
            return RedirectToAction(nameof(Index));
        }

        var currentUserId = User.GetUserId();
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        var actionSummaryPrefix = string.Empty;
        var successMessage = "Đã xử lý biên bản đối soát.";

        if (model.ResolutionAction == "RETURN_TO_STOCK")
        {
            var deliveryItem = report.DeliveryOrder.DeliveryItems
                .OrderBy(i => i.DeliveryItemId)
                .FirstOrDefault(i => i.SupplyItemId == report.SupplyItemId);

            if (deliveryItem is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                TempData["ErrorMessage"] = "Không tìm thấy lô xuất kho gốc của mặt hàng này để hoàn nhập.";
                return RedirectToAction(nameof(Index));
            }

            var batch = await _context.InventoryBatches
                .FromSqlInterpolated($"SELECT * FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK) WHERE BatchId = {deliveryItem.BatchId}")
                .SingleOrDefaultAsync(cancellationToken);

            if (batch is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                TempData["ErrorMessage"] = "Không tìm thấy lô hàng gốc trong kho.";
                return RedirectToAction(nameof(Index));
            }

            var beforeOnHand = batch.OnHandQty;
            var beforeDamaged = batch.DamagedQty;
            batch.OnHandQty += actionQty;
            batch.UpdatedAt = DateTime.UtcNow;

            _context.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionCode = $"RET-DC-{report.DiscrepancyId}-{Guid.NewGuid():N}"[..36],
                BatchId = batch.BatchId,
                TransactionType = "IMPORT",
                Quantity = actionQty,
                BeforeOnHand = beforeOnHand,
                AfterOnHand = batch.OnHandQty,
                ReferenceType = "DISCREPANCY",
                ReferenceId = report.DiscrepancyId,
                PerformedBy = currentUserId,
                PerformedAt = DateTime.UtcNow,
                Note = $"Hoàn nhập kho từ đối soát {report.ReportCode}: {model.ResolutionNote.Trim()}".Length > 500
                    ? $"Hoàn nhập kho từ đối soát {report.ReportCode}: {model.ResolutionNote.Trim()}"[..500]
                    : $"Hoàn nhập kho từ đối soát {report.ReportCode}: {model.ResolutionNote.Trim()}"
            });

            if (report.DiscrepancyType == "DAMAGED")
            {
                batch.DamagedQty += actionQty;
                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionCode = $"DMG-DC-{report.DiscrepancyId}-{Guid.NewGuid():N}"[..36],
                    BatchId = batch.BatchId,
                    TransactionType = "MARK_DAMAGED",
                    Quantity = actionQty,
                    BeforeOnHand = batch.OnHandQty,
                    AfterOnHand = batch.OnHandQty,
                    ReferenceType = "DISCREPANCY",
                    ReferenceId = report.DiscrepancyId,
                    PerformedBy = currentUserId,
                    PerformedAt = DateTime.UtcNow,
                    Note = $"Ghi nhận hàng hư hỏng hoàn về từ {report.ReportCode} (QĐ08)"
                });
                actionSummaryPrefix = $"[Hoàn kho hàng hỏng +{actionQty} vào lô {batch.BatchCode}] ";
                successMessage = $"Đã hoàn nhập {actionQty} {report.SupplyItem.Unit} hàng hỏng về lô {batch.BatchCode} (tách khỏi tồn khả dụng theo QĐ08) và chốt biên bản.";
            }
            else
            {
                actionSummaryPrefix = $"[Hoàn nhập kho +{actionQty} vào lô {batch.BatchCode}] ";
                successMessage = $"Đã hoàn nhập {actionQty} {report.SupplyItem.Unit} về lô {batch.BatchCode} và chốt biên bản đối soát.";
            }

            await _auditLogService.LogAsync(
                currentUserId, "RETURN_DISCREPANCY_TO_STOCK", "InventoryBatches", batch.BatchId.ToString(),
                oldData: new { OnHandQty = beforeOnHand, DamagedQty = beforeDamaged },
                newData: new { batch.OnHandQty, batch.DamagedQty, ReturnedQty = actionQty, report.ReportCode },
                reason: model.ResolutionNote.Trim(),
                ipAddress: ipAddress,
                cancellationToken: cancellationToken);
        }
        else if (model.ResolutionAction == "CREATE_MAKEUP_ALLOCATION")
        {
            var request = await _context.ReliefRequests
                .FromSqlInterpolated($"SELECT * FROM dbo.ReliefRequests WITH (UPDLOCK, ROWLOCK) WHERE RequestId = {report.DeliveryOrder.RequestId}")
                .SingleOrDefaultAsync(cancellationToken);

            if (request is null || request.Status is "CANCELLED" or "REJECTED")
            {
                await transaction.RollbackAsync(cancellationToken);
                TempData["ErrorMessage"] = "Yêu cầu gốc không còn hợp lệ để tạo phân bổ bù.";
                return RedirectToAction(nameof(Index));
            }

            var today = DateOnly.FromDateTime(DateTime.Today);
            var candidateIds = await _context.InventoryBatches
                .AsNoTracking()
                .Where(b => b.SupplyItemId == report.SupplyItemId
                    && (b.ExpiryDate == null || b.ExpiryDate >= today))
                .OrderBy(b => b.ExpiryDate == null)
                .ThenBy(b => b.ExpiryDate)
                .ThenBy(b => b.BatchId)
                .Select(b => b.BatchId)
                .ToListAsync(cancellationToken);

            var lockedBatches = new List<InventoryBatch>(candidateIds.Count);
            foreach (var batchId in candidateIds)
            {
                var b = await _context.InventoryBatches
                    .FromSqlInterpolated($"SELECT * FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK) WHERE BatchId = {batchId}")
                    .SingleAsync(cancellationToken);
                lockedBatches.Add(b);
            }

            var totalAvail = lockedBatches.Sum(b => Math.Max(0, b.OnHandQty - b.ReservedQty - b.DamagedQty - b.ExpiredQty - b.SafetyReserveQty));
            var totalSafety = lockedBatches.Sum(b => Math.Max(0, b.SafetyReserveQty));

            var remaining = actionQty;
            var allocatedPerBatch = new Dictionary<int, (InventoryBatch Batch, int Qty, int FromSafety)>();

            // Pass 1: ưu tiên dùng tồn khả dụng theo FEFO
            foreach (var b in lockedBatches)
            {
                if (remaining == 0) break;
                var avail = Math.Max(0, b.OnHandQty - b.ReservedQty - b.DamagedQty - b.ExpiredQty - b.SafetyReserveQty);
                if (avail <= 0) continue;
                var take = Math.Min(remaining, avail);
                allocatedPerBatch[b.BatchId] = (b, take, 0);
                remaining -= take;
            }

            // Pass 2: huy động từ dự trữ phòng thiếu nếu được cho phép
            if (remaining > 0 && model.UseSafetyReserve)
            {
                foreach (var b in lockedBatches)
                {
                    if (remaining == 0) break;
                    if (b.SafetyReserveQty <= 0) continue;
                    var takeSafety = Math.Min(remaining, b.SafetyReserveQty);
                    if (allocatedPerBatch.TryGetValue(b.BatchId, out var existing))
                    {
                        allocatedPerBatch[b.BatchId] = (b, existing.Qty + takeSafety, existing.FromSafety + takeSafety);
                    }
                    else
                    {
                        allocatedPerBatch[b.BatchId] = (b, takeSafety, takeSafety);
                    }
                    remaining -= takeSafety;
                }
            }

            if (remaining > 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                if (!model.UseSafetyReserve && totalAvail + totalSafety >= actionQty)
                {
                    TempData["ErrorMessage"] = $"Tồn khả dụng chỉ còn {totalAvail} {report.SupplyItem.Unit} (chưa đủ {actionQty}), nhưng kho đang có {totalSafety} đơn vị dự trữ phòng thiếu. Hãy tick chọn 'Huy động dự trữ phòng thiếu' để tạo phân bổ bù.";
                }
                else
                {
                    TempData["ErrorMessage"] = $"Kho không đủ hàng để phân bổ bù {actionQty} {report.SupplyItem.Unit} (Khả dụng: {totalAvail}, Dự trữ phòng thiếu: {totalSafety}). Cần nhập kho bổ sung.";
                }
                return RedirectToAction(nameof(Index));
            }

            var planNote = $"Phân bổ bù từ đối soát {report.ReportCode}: {model.ResolutionNote.Trim()}";
            var allocation = new AllocationPlan
            {
                AllocationCode = $"AL-BU-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..38],
                RequestId = request.RequestId,
                CoordinatorId = currentUserId,
                Status = "CONFIRMED",
                CreatedAt = DateTime.UtcNow,
                Note = planNote.Length > 500 ? planNote[..500] : planNote
            };

            foreach (var entry in allocatedPerBatch.Values)
            {
                var b = entry.Batch;
                var beforeSafety = b.SafetyReserveQty;
                if (entry.FromSafety > 0)
                {
                    b.SafetyReserveQty -= entry.FromSafety;
                    _context.InventoryTransactions.Add(new InventoryTransaction
                    {
                        TransactionCode = $"SAF-DC-{report.DiscrepancyId}-{Guid.NewGuid():N}"[..36],
                        BatchId = b.BatchId,
                        TransactionType = "SAFETY_RESERVE",
                        Quantity = entry.FromSafety,
                        BeforeOnHand = b.OnHandQty,
                        AfterOnHand = b.OnHandQty,
                        ReferenceType = "DISCREPANCY",
                        ReferenceId = report.DiscrepancyId,
                        PerformedBy = currentUserId,
                        PerformedAt = DateTime.UtcNow,
                        Note = $"Huy động dự trữ phòng thiếu ({beforeSafety} → {b.SafetyReserveQty}) để phân bổ bù từ {report.ReportCode}"
                    });
                }

                b.ReservedQty += entry.Qty;
                b.UpdatedAt = DateTime.UtcNow;

                allocation.AllocationItems.Add(new AllocationItem
                {
                    BatchId = b.BatchId,
                    SupplyItemId = report.SupplyItemId,
                    AllocatedQty = entry.Qty,
                    IssuedQty = 0
                });
            }

            _context.AllocationPlans.Add(allocation);
            request.Status = "ALLOCATED";
            request.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);

            var idx = 0;
            foreach (var entry in allocatedPerBatch.Values)
            {
                idx++;
                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionCode = $"RES-BU-{allocation.AllocationId}-{idx}-{Guid.NewGuid():N}"[..40],
                    BatchId = entry.Batch.BatchId,
                    TransactionType = "RESERVE",
                    Quantity = entry.Qty,
                    BeforeOnHand = entry.Batch.OnHandQty,
                    AfterOnHand = entry.Batch.OnHandQty,
                    ReferenceType = "ALLOCATION",
                    ReferenceId = allocation.AllocationId,
                    PerformedBy = currentUserId,
                    PerformedAt = DateTime.UtcNow,
                    Note = $"Giữ chỗ phân bổ bù {allocation.AllocationCode} từ {report.ReportCode}"
                });
            }

            await _auditLogService.LogAsync(
                currentUserId, "CREATE_MAKEUP_ALLOCATION", "AllocationPlans", allocation.AllocationId.ToString(),
                newData: new { allocation.AllocationCode, allocation.RequestId, AllocatedQty = actionQty, report.ReportCode },
                reason: model.ResolutionNote.Trim(),
                ipAddress: ipAddress,
                cancellationToken: cancellationToken);

            actionSummaryPrefix = $"[Phân bổ bù {allocation.AllocationCode} · SL: {actionQty}] ";
            successMessage = $"Đã tạo phương án phân bổ bù {allocation.AllocationCode} ({actionQty} {report.SupplyItem.Unit}) và chốt biên bản. Vào mục Xuất kho để xuất hàng giao bù.";
        }

        var oldStatus = report.ResolutionStatus;
        report.ResolutionStatus = "RESOLVED";
        report.ResolvedBy = currentUserId;
        report.ResolvedAt = DateTime.UtcNow;
        report.Reason = $"{report.Reason}{Environment.NewLine}Kết quả xử lý: {actionSummaryPrefix}{model.ResolutionNote.Trim()}";
        if (report.Reason.Length > 500)
        {
            report.Reason = report.Reason[..500];
        }

        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            currentUserId, "RESOLVE_DISCREPANCY", "DiscrepancyReports", report.DiscrepancyId.ToString(),
            oldData: new { ResolutionStatus = oldStatus },
            newData: new { report.ResolutionStatus, report.ResolvedBy, report.ResolvedAt, model.ResolutionAction, ActionQty = actionQty },
            reason: model.ResolutionNote.Trim(),
            ipAddress: ipAddress,
            cancellationToken: cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        TempData["SuccessMessage"] = successMessage;
        return RedirectToAction(nameof(Index));
    }
}
