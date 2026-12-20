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

[Authorize(Roles = "DELIVERY,REQUESTER,ADMIN")]
public class DeliveriesController : Controller
{
    private readonly AidFlowDbContext _context;
    private readonly IAuditLogService _auditLogService;

    public DeliveriesController(AidFlowDbContext context, IAuditLogService auditLogService)
    {
        _context = context;
        _auditLogService = auditLogService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        var query = _context.DeliveryOrders
            .AsNoTracking()
            .Include(d => d.Request)
                .ThenInclude(r => r.Requester)
            .Include(d => d.Voucher)
                .ThenInclude(v => v.Warehouse)
            .Include(d => d.DeliveryStaff)
            .Include(d => d.DeliveryItems)
                .ThenInclude(i => i.SupplyItem)
            .AsQueryable();

        if (User.IsInRole("REQUESTER") && !User.IsInRole("ADMIN"))
        {
            query = query.Where(d => d.Request.RequesterId == userId);
        }
        else if (User.IsInRole("DELIVERY") && !User.IsInRole("ADMIN"))
        {
            query = query.Where(d => d.DeliveryStaffId == userId);
        }

        var model = new DeliveryIndexViewModel
        {
            Deliveries = await query.OrderByDescending(d => d.AssignedAt).ToListAsync(cancellationToken)
        };

        if (User.IsInRole("DELIVERY") || User.IsInRole("ADMIN"))
        {
            model.AvailableVouchers = await _context.StockIssueVouchers
                .AsNoTracking()
                .Where(v => v.Status == "ISSUED" && !v.DeliveryOrders.Any())
                .Include(v => v.Allocation)
                    .ThenInclude(a => a.Request)
                .Include(v => v.Warehouse)
                .OrderBy(v => v.IssuedAt)
                .ToListAsync(cancellationToken);
        }

        return View(model);
    }

    [HttpPost]
    [Authorize(Roles = "DELIVERY,ADMIN")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(int voucherId, CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var voucher = await _context.StockIssueVouchers
            .Include(v => v.Allocation)
            .Include(v => v.StockIssueItems)
            .SingleOrDefaultAsync(v => v.VoucherId == voucherId, cancellationToken);
        if (voucher is null)
        {
            return NotFound();
        }
        if (voucher.Status != "ISSUED"
            || await _context.DeliveryOrders.AnyAsync(d => d.VoucherId == voucherId, cancellationToken))
        {
            TempData["ErrorMessage"] = "Chỉ phiếu đã xuất kho và chưa giao mới có thể tạo đơn giao hàng.";
            return RedirectToAction(nameof(Index));
        }

        var delivery = new DeliveryOrder
        {
            DeliveryCode = $"GH-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..38],
            RequestId = voucher.Allocation.RequestId,
            VoucherId = voucher.VoucherId,
            DeliveryStaffId = User.GetUserId(),
            QrcodeValue = $"AIDFLOW:DELIVERY:{Guid.NewGuid():N}",
            Status = "ASSIGNED",
            AssignedAt = DateTime.UtcNow
        };

        foreach (var issueItem in voucher.StockIssueItems.Where(i => i.ActualIssuedQty > 0))
        {
            delivery.DeliveryItems.Add(new DeliveryItem
            {
                BatchId = issueItem.BatchId,
                SupplyItemId = issueItem.SupplyItemId,
                IssuedQty = issueItem.ActualIssuedQty,
                DeliveredQty = 0,
                DamagedQty = 0
            });
        }
        if (delivery.DeliveryItems.Count == 0)
        {
            TempData["ErrorMessage"] = "Phiếu xuất không có số lượng thực xuất để giao.";
            return RedirectToAction(nameof(Index));
        }

        _context.DeliveryOrders.Add(delivery);
        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            User.GetUserId(), "CREATE_DELIVERY", "DeliveryOrders", delivery.DeliveryOrderId.ToString(),
            newData: new { delivery.DeliveryCode, delivery.RequestId, delivery.VoucherId, delivery.DeliveryStaffId },
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TempData["SuccessMessage"] = "Đã tạo đơn giao hàng gắn với yêu cầu và phiếu xuất (QĐ09).";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = "DELIVERY,ADMIN")]
    public async Task<IActionResult> Update(int id, CancellationToken cancellationToken)
    {
        var model = await BuildUpdateViewModelAsync(id, null, cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost]
    [Authorize(Roles = "DELIVERY,ADMIN")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(UpdateDeliveryViewModel model, CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var delivery = await _context.DeliveryOrders
            .FromSqlInterpolated($"SELECT * FROM dbo.DeliveryOrders WITH (UPDLOCK, ROWLOCK) WHERE DeliveryOrderId = {model.DeliveryOrderId}")
            .Include(d => d.DeliveryItems)
            .SingleOrDefaultAsync(d => d.DeliveryOrderId == model.DeliveryOrderId, cancellationToken);
        if (delivery is null)
        {
            return NotFound();
        }
        if (!User.IsInRole("ADMIN") && delivery.DeliveryStaffId != User.GetUserId())
        {
            return Forbid();
        }

        var validTransition = (delivery.Status == "ASSIGNED" && model.Status == "IN_TRANSIT")
            || (delivery.Status == "IN_TRANSIT"
                && model.Status is "DELIVERED" or "PARTIAL" or "FAILED");
        if (!validTransition)
        {
            ModelState.AddModelError(nameof(model.Status), "Trạng thái giao hàng không thể chuyển theo luồng này.");
        }

        var postedGroups = model.Items.GroupBy(i => i.DeliveryItemId).ToList();
        if (postedGroups.Any(group => group.Count() > 1))
        {
            ModelState.AddModelError(string.Empty, "Không được gửi trùng mặt hàng giao.");
        }
        var posted = postedGroups.ToDictionary(g => g.Key, g => g.First());
        if (posted.Count != delivery.DeliveryItems.Count
            || delivery.DeliveryItems.Any(i => !posted.ContainsKey(i.DeliveryItemId)))
        {
            ModelState.AddModelError(string.Empty, "Danh sách mặt hàng giao không hợp lệ.");
        }

        if (model.Status is "PARTIAL" or "FAILED"
            && string.IsNullOrWhiteSpace(model.FailureOrPartialReason))
        {
            ModelState.AddModelError(nameof(model.FailureOrPartialReason), "Bắt buộc nêu nguyên nhân giao thiếu hoặc thất bại (QĐ10).");
        }

        if (model.Status is "DELIVERED" or "PARTIAL" or "FAILED")
        {
            foreach (var item in delivery.DeliveryItems)
            {
                if (!posted.TryGetValue(item.DeliveryItemId, out var input)
                    || input.DeliveredQty < 0 || input.DeliveredQty > item.IssuedQty
                    || input.DamagedQty < 0 || input.DamagedQty > input.DeliveredQty)
                {
                    ModelState.AddModelError(string.Empty, "Số lượng giao/hỏng phải nằm trong giới hạn số lượng đã xuất.");
                    continue;
                }

                if (model.Status == "DELIVERED" && input.DeliveredQty != item.IssuedQty)
                {
                    ModelState.AddModelError(string.Empty, "Đơn giao đủ phải có số lượng giao bằng số lượng đã xuất.");
                }
                if (model.Status == "FAILED" && input.DeliveredQty != 0)
                {
                    ModelState.AddModelError(string.Empty, "Đơn giao thất bại phải có số lượng giao bằng 0.");
                }
            }
            if (model.Status == "PARTIAL"
                && delivery.DeliveryItems.All(item =>
                    posted.TryGetValue(item.DeliveryItemId, out var input) && input.DeliveredQty >= item.IssuedQty))
            {
                ModelState.AddModelError(string.Empty, "Đơn giao một phần phải có ít nhất một mặt hàng giao thiếu.");
            }
            if (model.Status == "PARTIAL" && posted.Values.All(i => i.DeliveredQty == 0))
            {
                ModelState.AddModelError(string.Empty, "Đơn giao một phần phải có ít nhất một mặt hàng đã giao.");
            }
        }

        if (!ModelState.IsValid)
        {
            await transaction.RollbackAsync(cancellationToken);
            var reloaded = await BuildUpdateViewModelAsync(model.DeliveryOrderId, model, cancellationToken);
            return reloaded is null ? NotFound() : View(reloaded);
        }

        if (model.Status == "IN_TRANSIT")
        {
            delivery.StartedAt = DateTime.UtcNow;
        }
        else
        {
            delivery.CompletedAt = DateTime.UtcNow;
            delivery.FailureOrPartialReason = model.FailureOrPartialReason?.Trim();
            foreach (var item in delivery.DeliveryItems)
            {
                item.DeliveredQty = posted[item.DeliveryItemId].DeliveredQty;
                item.DamagedQty = posted[item.DeliveryItemId].DamagedQty;
            }
        }

        var oldStatus = delivery.Status;
        delivery.Status = model.Status;
        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            User.GetUserId(), "UPDATE_DELIVERY", "DeliveryOrders", delivery.DeliveryOrderId.ToString(),
            oldData: new { Status = oldStatus },
            newData: new { delivery.Status, delivery.FailureOrPartialReason },
            reason: delivery.FailureOrPartialReason,
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TempData["SuccessMessage"] = "Đã cập nhật tiến độ và số lượng giao thực tế.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    [Authorize(Roles = "REQUESTER,ADMIN")]
    public async Task<IActionResult> Handover(int id, CancellationToken cancellationToken)
    {
        var model = await BuildHandoverViewModelAsync(id, null, cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost]
    [Authorize(Roles = "REQUESTER,ADMIN")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Handover(ConfirmHandoverViewModel model, CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var delivery = await _context.DeliveryOrders
            .FromSqlInterpolated($"SELECT * FROM dbo.DeliveryOrders WITH (UPDLOCK, ROWLOCK) WHERE DeliveryOrderId = {model.DeliveryOrderId}")
            .Include(d => d.Request)
            .Include(d => d.DeliveryItems)
                .ThenInclude(i => i.SupplyItem)
            .SingleOrDefaultAsync(d => d.DeliveryOrderId == model.DeliveryOrderId, cancellationToken);
        if (delivery is null)
        {
            return NotFound();
        }
        if (!User.IsInRole("ADMIN") && delivery.Request.RequesterId != User.GetUserId())
        {
            return Forbid();
        }
        if (delivery.ConfirmedByRequester || delivery.Status is not ("DELIVERED" or "PARTIAL" or "FAILED"))
        {
            TempData["ErrorMessage"] = "Đơn chưa thể xác nhận bàn giao hoặc đã được xác nhận.";
            return RedirectToAction(nameof(Index));
        }

        var postedGroups = model.Items.GroupBy(i => i.DeliveryItemId).ToList();
        if (postedGroups.Any(group => group.Count() > 1))
        {
            ModelState.AddModelError(string.Empty, "Không được gửi trùng mặt hàng bàn giao.");
        }
        var posted = postedGroups.ToDictionary(g => g.Key, g => g.First());
        if (posted.Count != delivery.DeliveryItems.Count
            || delivery.DeliveryItems.Any(i => !posted.ContainsKey(i.DeliveryItemId)))
        {
            ModelState.AddModelError(string.Empty, "Danh sách mặt hàng bàn giao không hợp lệ.");
        }

        var hasDiscrepancy = delivery.DeliveryItems.Any(item =>
            !posted.TryGetValue(item.DeliveryItemId, out var input)
            || input.ReceivedQty != item.IssuedQty
            || item.DamagedQty > 0);
        if (hasDiscrepancy && string.IsNullOrWhiteSpace(model.Reason))
        {
            ModelState.AddModelError(nameof(model.Reason), "Nhập nguyên nhân chênh lệch để lập biên bản đối soát (QĐ11).");
        }

        if (delivery.DeliveryItems.Any(item =>
            !posted.TryGetValue(item.DeliveryItemId, out var input) || input.ReceivedQty < 0))
        {
            ModelState.AddModelError(string.Empty, "Số lượng thực nhận không hợp lệ.");
        }
        if (!ModelState.IsValid)
        {
            await transaction.RollbackAsync(cancellationToken);
            var reloaded = await BuildHandoverViewModelAsync(model.DeliveryOrderId, model, cancellationToken);
            return reloaded is null ? NotFound() : View(reloaded);
        }

        foreach (var item in delivery.DeliveryItems)
        {
            var input = posted[item.DeliveryItemId];
            item.ReceivedQty = input.ReceivedQty;

            var reason = string.IsNullOrWhiteSpace(model.Reason)
                ? "Ghi nhận chênh lệch khi bàn giao."
                : model.Reason.Trim();
            var shortageTotal = item.IssuedQty - input.ReceivedQty;

            if (input.ReceivedQty > item.IssuedQty)
            {
                AddDiscrepancy(delivery, item, "SURPLUS", item.IssuedQty, input.ReceivedQty, reason);
                if (item.DamagedQty > 0)
                {
                    var damagedEffective = Math.Min(item.DamagedQty, item.IssuedQty);
                    AddDiscrepancy(delivery, item, "DAMAGED", item.IssuedQty, item.IssuedQty - damagedEffective,
                        $"[Hư hỏng: {damagedEffective}] {reason}");
                }
            }
            else if (item.DamagedQty > 0)
            {
                var damagedEffective = Math.Min(item.DamagedQty, item.IssuedQty);
                if (shortageTotal <= damagedEffective)
                {
                    // Toàn bộ phần thiếu đã nằm trong số hàng hỏng -> chỉ sinh 1 biên bản DAMAGED
                    var effectiveReceived = Math.Min(input.ReceivedQty, item.IssuedQty - damagedEffective);
                    AddDiscrepancy(delivery, item, "DAMAGED", item.IssuedQty, effectiveReceived,
                        $"[Hư hỏng: {damagedEffective}] {reason}");
                }
                else
                {
                    // Phần thiếu lớn hơn hàng hỏng -> tách 2 biên bản không chồng lấn
                    var extraShortage = shortageTotal - damagedEffective;
                    var afterDamageQty = item.IssuedQty - damagedEffective;
                    AddDiscrepancy(delivery, item, "DAMAGED", item.IssuedQty, afterDamageQty,
                        $"[Hư hỏng: {damagedEffective}] {reason}");
                    AddDiscrepancy(delivery, item, "SHORTAGE", afterDamageQty, input.ReceivedQty,
                        $"[Thiếu thêm ngoài hàng hỏng: {extraShortage}] {reason}");
                }
            }
            else if (shortageTotal > 0)
            {
                AddDiscrepancy(delivery, item, "SHORTAGE", item.IssuedQty, input.ReceivedQty, reason);
            }
        }

        delivery.ConfirmedByRequester = true;
        delivery.RequesterConfirmedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        var relatedDeliveries = await _context.DeliveryOrders
            .Where(d => d.RequestId == delivery.RequestId)
            .ToListAsync(cancellationToken);
        var hasIncompleteAllocations = await _context.AllocationPlans.AnyAsync(
            a => a.RequestId == delivery.RequestId
                && a.Status != "ISSUED"
                && a.Status != "CANCELLED",
            cancellationToken);
        var hasUnconfirmedIssuedVouchers = await _context.StockIssueVouchers
            .AnyAsync(v => v.Allocation.RequestId == delivery.RequestId
                && v.Status == "ISSUED"
                && !v.DeliveryOrders.Any(d => d.ConfirmedByRequester),
                cancellationToken);
        if (!hasIncompleteAllocations && !hasUnconfirmedIssuedVouchers
            && relatedDeliveries.All(d => d.ConfirmedByRequester || d.DeliveryOrderId == delivery.DeliveryOrderId))
        {
            delivery.Request.Status = relatedDeliveries.Any(d => d.Status is "PARTIAL" or "FAILED")
                ? "PARTIAL_DELIVERED"
                : "COMPLETED";
            delivery.Request.UpdatedAt = DateTime.UtcNow;
        }
        else if (delivery.Status is "PARTIAL" or "FAILED")
        {
            delivery.Request.Status = "PARTIAL_DELIVERED";
            delivery.Request.UpdatedAt = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            User.GetUserId(), "CONFIRM_HANDOVER", "DeliveryOrders", delivery.DeliveryOrderId.ToString(),
            newData: new { delivery.ConfirmedByRequester, delivery.RequesterConfirmedAt },
            reason: model.Reason, ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TempData["SuccessMessage"] = "Đã xác nhận bàn giao và ghi nhận các chênh lệch cần đối soát.";
        return RedirectToAction(nameof(Index));
    }

    private void AddDiscrepancy(
        DeliveryOrder delivery,
        DeliveryItem item,
        string type,
        int issuedQty,
        int actualReceivedQty,
        string reason)
    {
        var trimmed = reason.Trim();
        if (trimmed.Length > 500)
        {
            trimmed = trimmed[..500];
        }

        _context.DiscrepancyReports.Add(new DiscrepancyReport
        {
            ReportCode = $"DC-{delivery.DeliveryOrderId}-{item.DeliveryItemId}-{type}",
            DeliveryOrderId = delivery.DeliveryOrderId,
            SupplyItemId = item.SupplyItemId,
            IssuedQty = issuedQty,
            ActualReceivedQty = actualReceivedQty,
            DiscrepancyType = type,
            Reason = trimmed,
            ResolutionStatus = "OPEN",
            ReportedBy = User.GetUserId(),
            CreatedAt = DateTime.UtcNow
        });
    }

    private async Task<UpdateDeliveryViewModel?> BuildUpdateViewModelAsync(
        int deliveryId,
        UpdateDeliveryViewModel? posted,
        CancellationToken cancellationToken)
    {
        var delivery = await _context.DeliveryOrders
            .AsNoTracking()
            .Include(d => d.DeliveryItems)
                .ThenInclude(i => i.SupplyItem)
            .Include(d => d.DeliveryItems)
                .ThenInclude(i => i.Batch)
            .SingleOrDefaultAsync(d => d.DeliveryOrderId == deliveryId, cancellationToken);
        if (delivery is null
            || (!User.IsInRole("ADMIN") && delivery.DeliveryStaffId != User.GetUserId()))
        {
            return null;
        }

        return new UpdateDeliveryViewModel
        {
            DeliveryOrderId = deliveryId,
            Delivery = delivery,
            Status = posted?.Status ?? (delivery.Status == "ASSIGNED" ? "IN_TRANSIT" : "DELIVERED"),
            FailureOrPartialReason = posted?.FailureOrPartialReason,
            Items = delivery.DeliveryItems.Select(item => new DeliveryQuantityLineViewModel
            {
                DeliveryItemId = item.DeliveryItemId,
                ItemName = item.SupplyItem.ItemName,
                Unit = item.SupplyItem.Unit,
                IssuedQty = item.IssuedQty,
                DeliveredQty = posted?.Items.FirstOrDefault(i => i.DeliveryItemId == item.DeliveryItemId)?.DeliveredQty ?? item.IssuedQty,
                DamagedQty = posted?.Items.FirstOrDefault(i => i.DeliveryItemId == item.DeliveryItemId)?.DamagedQty ?? item.DamagedQty
            }).ToList()
        };
    }

    private async Task<ConfirmHandoverViewModel?> BuildHandoverViewModelAsync(
        int deliveryId,
        ConfirmHandoverViewModel? posted,
        CancellationToken cancellationToken)
    {
        var delivery = await _context.DeliveryOrders
            .AsNoTracking()
            .Include(d => d.Request)
            .Include(d => d.Voucher)
            .Include(d => d.DeliveryItems)
                .ThenInclude(i => i.SupplyItem)
            .SingleOrDefaultAsync(d => d.DeliveryOrderId == deliveryId, cancellationToken);
        if (delivery is null
            || (!User.IsInRole("ADMIN") && delivery.Request.RequesterId != User.GetUserId())
            || delivery.ConfirmedByRequester
            || delivery.Status is not ("DELIVERED" or "PARTIAL" or "FAILED"))
        {
            return null;
        }

        return new ConfirmHandoverViewModel
        {
            DeliveryOrderId = deliveryId,
            Delivery = delivery,
            Reason = posted?.Reason,
            Items = delivery.DeliveryItems.Select(item => new DeliveryQuantityLineViewModel
            {
                DeliveryItemId = item.DeliveryItemId,
                ItemName = item.SupplyItem.ItemName,
                Unit = item.SupplyItem.Unit,
                IssuedQty = item.IssuedQty,
                DeliveredQty = item.DeliveredQty,
                ReceivedQty = posted?.Items.FirstOrDefault(i => i.DeliveryItemId == item.DeliveryItemId)?.ReceivedQty ?? item.DeliveredQty,
                DamagedQty = item.DamagedQty
            }).ToList()
        };
    }
}
