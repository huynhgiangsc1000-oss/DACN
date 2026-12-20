using System.Data;
using System.Globalization;
using AidFlow.Web.Data;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers.Api;

public record ConfirmIssueItemDto(int IssueItemId, int ActualIssuedQty);
public record ConfirmIssueApiRequest(List<ConfirmIssueItemDto>? Items);

public record CompleteDeliveryItemDto(int DeliveryItemId, int DeliveredQty, int DamagedQty);
public record CompleteDeliveryApiRequest(string Status, string? Reason, List<CompleteDeliveryItemDto> Items);

public record HandoverItemDto(int DeliveryItemId, int ReceivedQty);
public record ConfirmHandoverApiRequest(string? Reason, List<HandoverItemDto> Items);

[ApiController]
[Route("api/ops")]
[AllowAnonymous]
public class OperationsApiController : ControllerBase
{
    private readonly AidFlowDbContext _context;
    private readonly IAuditLogService _auditLogService;

    public OperationsApiController(AidFlowDbContext context, IAuditLogService auditLogService)
    {
        _context = context;
        _auditLogService = auditLogService;
    }

    [HttpGet("warehouse/queue")]
    public async Task<IActionResult> WarehouseQueue(CancellationToken cancellationToken)
    {
        var pendingAllocations = await _context.AllocationPlans
            .AsNoTracking()
            .Where(a => a.Status == "CONFIRMED" && !a.StockIssueVouchers.Any())
            .Include(a => a.Request)
                .ThenInclude(r => r.Area)
            .Include(a => a.AllocationItems)
                .ThenInclude(i => i.Batch)
                    .ThenInclude(b => b.Warehouse)
            .Include(a => a.AllocationItems)
                .ThenInclude(i => i.SupplyItem)
            .OrderByDescending(a => a.CreatedAt)
            .Take(30)
            .Select(a => new
            {
                a.AllocationId,
                a.AllocationCode,
                a.RequestId,
                RequestCode = a.Request.RequestCode,
                AreaName = a.Request.Area.AreaName,
                DisasterType = a.Request.DisasterType,
                UrgencyLevel = a.Request.UrgencyLevel,
                a.CreatedAt,
                a.Note,
                Items = a.AllocationItems.Select(i => new
                {
                    i.AllocationItemId,
                    i.SupplyItemId,
                    ItemName = i.SupplyItem.ItemName,
                    Unit = i.SupplyItem.Unit,
                    BatchCode = i.Batch.BatchCode,
                    WarehouseId = i.Batch.WarehouseId,
                    WarehouseName = i.Batch.Warehouse.WarehouseName,
                    i.AllocatedQty,
                    i.IssuedQty
                }).ToList()
            })
            .ToListAsync(cancellationToken);

        var openVouchers = await _context.StockIssueVouchers
            .AsNoTracking()
            .Where(v => v.Status == "CREATED" || v.Status == "ISSUED")
            .Include(v => v.Warehouse)
            .Include(v => v.Allocation)
                .ThenInclude(a => a.Request)
                    .ThenInclude(r => r.Area)
            .Include(v => v.StockIssueItems)
                .ThenInclude(i => i.Batch)
            .Include(v => v.StockIssueItems)
                .ThenInclude(i => i.SupplyItem)
            .OrderBy(v => v.Status == "CREATED" ? 0 : 1)
            .ThenByDescending(v => v.VoucherId)
            .Take(25)
            .Select(v => new
            {
                v.VoucherId,
                v.VoucherCode,
                v.AllocationId,
                AllocationCode = v.Allocation.AllocationCode,
                RequestCode = v.Allocation.Request.RequestCode,
                AreaName = v.Allocation.Request.Area.AreaName,
                v.WarehouseId,
                WarehouseName = v.Warehouse.WarehouseName,
                v.Status,
                v.IssuedAt,
                Items = v.StockIssueItems.Select(i => new
                {
                    i.IssueItemId,
                    i.SupplyItemId,
                    ItemName = i.SupplyItem.ItemName,
                    Unit = i.SupplyItem.Unit,
                    BatchCode = i.Batch.BatchCode,
                    i.PlannedQty,
                    i.ActualIssuedQty
                }).ToList()
            })
            .ToListAsync(cancellationToken);

        return Ok(new { pendingAllocations, openVouchers });
    }

    [HttpPost("warehouse/allocations/{allocationId:int}/create-vouchers")]
    public async Task<IActionResult> CreateVouchers(int allocationId, CancellationToken cancellationToken)
    {
        var (warehouseUserId, _, _) = await ResolveStaffIdsAsync(cancellationToken);

        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var allocation = await _context.AllocationPlans
            .FromSqlInterpolated($"SELECT * FROM dbo.AllocationPlans WITH (UPDLOCK, ROWLOCK) WHERE AllocationId = {allocationId}")
            .SingleOrDefaultAsync(cancellationToken);

        if (allocation is null)
        {
            return NotFound(new { message = "Không tìm thấy phương án phân bổ." });
        }

        if (allocation.Status != "CONFIRMED"
            || await _context.StockIssueVouchers.AnyAsync(v => v.AllocationId == allocationId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return BadRequest(new { message = "Phương án không còn ở trạng thái xác nhận hoặc đã có phiếu xuất." });
        }

        var allocationItems = await _context.AllocationItems
            .Include(i => i.Batch)
            .Where(i => i.AllocationId == allocationId)
            .ToListAsync(cancellationToken);

        if (allocationItems.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return BadRequest(new { message = "Phương án không có mặt hàng để xuất." });
        }

        var voucherCount = 0;
        foreach (var warehouseGroup in allocationItems.GroupBy(i => i.Batch.WarehouseId))
        {
            voucherCount++;
            var voucher = new StockIssueVoucher
            {
                VoucherCode = $"PX-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..38],
                AllocationId = allocationId,
                WarehouseId = warehouseGroup.Key,
                WarehouseStaffId = warehouseUserId,
                QrcodeValue = $"AIDFLOW:VOUCHER:{allocationId}:{Guid.NewGuid():N}",
                Status = "CREATED",
                Note = "Phiếu xuất tạo từ App Thủ kho."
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
            warehouseUserId, "CREATE_ISSUE_VOUCHERS", "AllocationPlans", allocationId.ToString(),
            newData: new { VoucherCount = voucherCount, Source = "MOBILE_APP" },
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Ok(new { message = $"Đã tạo {voucherCount} phiếu xuất kho.", voucherCount });
    }

    [HttpPost("warehouse/vouchers/{voucherId:int}/confirm-issue")]
    public async Task<IActionResult> ConfirmIssue(
        int voucherId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ConfirmIssueApiRequest? body,
        CancellationToken cancellationToken)
    {
        var (warehouseUserId, _, _) = await ResolveStaffIdsAsync(cancellationToken);

        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var voucher = await _context.StockIssueVouchers
            .Include(v => v.StockIssueItems)
            .Include(v => v.Allocation)
                .ThenInclude(a => a.AllocationItems)
            .SingleOrDefaultAsync(v => v.VoucherId == voucherId, cancellationToken);

        if (voucher is null)
        {
            return NotFound(new { message = "Không tìm thấy phiếu xuất." });
        }

        if (voucher.Status != "CREATED" || voucher.Allocation.Status != "CONFIRMED")
        {
            await transaction.RollbackAsync(cancellationToken);
            return BadRequest(new { message = "Phiếu xuất hoặc phương án không còn ở trạng thái có thể xuất kho." });
        }

        var postedMap = body?.Items?
            .GroupBy(i => i.IssueItemId)
            .ToDictionary(g => g.Key, g => g.First().ActualIssuedQty);

        foreach (var issueItem in voucher.StockIssueItems)
        {
            var actualQty = postedMap is not null && postedMap.TryGetValue(issueItem.IssueItemId, out var q)
                ? q
                : issueItem.PlannedQty;

            var batch = await _context.InventoryBatches
                .FromSqlInterpolated($"SELECT * FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK) WHERE BatchId = {issueItem.BatchId}")
                .SingleAsync(cancellationToken);

            if (actualQty < 0 || actualQty > issueItem.PlannedQty
                || batch.OnHandQty < actualQty || batch.ReservedQty < issueItem.PlannedQty)
            {
                await transaction.RollbackAsync(cancellationToken);
                return BadRequest(new { message = $"Tồn kho hoặc số lượng giữ chỗ của lô {batch.BatchCode} không đủ." });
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
                    TransactionCode = $"EXP-{voucher.VoucherId}-{issueItem.IssueItemId}-{Guid.NewGuid():N}"[..40],
                    BatchId = batch.BatchId,
                    TransactionType = "EXPORT",
                    Quantity = actualQty,
                    BeforeOnHand = previousOnHand,
                    AfterOnHand = batch.OnHandQty,
                    ReferenceType = "STOCK_ISSUE",
                    ReferenceId = voucher.VoucherId,
                    PerformedBy = warehouseUserId,
                    PerformedAt = DateTime.UtcNow,
                    Note = $"Xuất từ App theo phiếu {voucher.VoucherCode}"
                });
            }

            var releaseQty = issueItem.PlannedQty - actualQty;
            if (releaseQty > 0)
            {
                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionCode = $"REL-ISS-{voucher.VoucherId}-{issueItem.IssueItemId}-{Guid.NewGuid():N}"[..40],
                    BatchId = batch.BatchId,
                    TransactionType = "RELEASE_RESERVE",
                    Quantity = releaseQty,
                    BeforeOnHand = batch.OnHandQty,
                    AfterOnHand = batch.OnHandQty,
                    ReferenceType = "STOCK_ISSUE",
                    ReferenceId = voucher.VoucherId,
                    PerformedBy = warehouseUserId,
                    PerformedAt = DateTime.UtcNow,
                    Note = "Giải phóng phần giữ chỗ không xuất thực tế."
                });
            }

            var allocationItem = voucher.Allocation.AllocationItems
                .Single(i => i.BatchId == issueItem.BatchId && i.SupplyItemId == issueItem.SupplyItemId);
            allocationItem.IssuedQty = actualQty;
        }

        voucher.Status = "ISSUED";
        voucher.IssuedAt = DateTime.UtcNow;

        var otherUnissued = await _context.StockIssueVouchers
            .AnyAsync(v => v.AllocationId == voucher.AllocationId
                && v.VoucherId != voucher.VoucherId
                && v.Status != "ISSUED", cancellationToken);

        string requestStatus = "ALLOCATED";
        if (!otherUnissued)
        {
            voucher.Allocation.Status = "ISSUED";
            var request = await _context.ReliefRequests
                .SingleAsync(r => r.RequestId == voucher.Allocation.RequestId, cancellationToken);
            if (request.Status == "ALLOCATED")
            {
                request.Status = "DELIVERING";
            }
            request.UpdatedAt = DateTime.UtcNow;
            requestStatus = request.Status;
        }

        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            warehouseUserId, "EXPORT", "StockIssueVouchers", voucher.VoucherId.ToString(),
            newData: new { voucher.VoucherCode, voucher.Status, Source = "MOBILE_APP" },
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Ok(new
        {
            message = $"Đã xác nhận xuất kho phiếu {voucher.VoucherCode}.",
            voucher.VoucherCode,
            allocationStatus = voucher.Allocation.Status,
            requestStatus
        });
    }

    [HttpGet("delivery/board")]
    public async Task<IActionResult> DeliveryBoard(CancellationToken cancellationToken)
    {
        var readyVoucherEntities = await _context.StockIssueVouchers
            .AsNoTracking()
            .Where(v => v.Status == "ISSUED" && !v.DeliveryOrders.Any())
            .Include(v => v.Warehouse)
                .ThenInclude(w => w.Area)
            .Include(v => v.Allocation)
                .ThenInclude(a => a.Request)
                    .ThenInclude(r => r.Area)
            .Include(v => v.StockIssueItems)
                .ThenInclude(i => i.SupplyItem)
            .OrderByDescending(v => v.IssuedAt)
            .Take(20)
            .ToListAsync(cancellationToken);

        var readyVouchers = readyVoucherEntities.Select(v =>
        {
            var req = v.Allocation.Request;
            var whLat = v.Warehouse.Latitude ?? v.Warehouse.Area.Latitude ?? 16.054400m;
            var whLng = v.Warehouse.Longitude ?? v.Warehouse.Area.Longitude ?? 108.202200m;
            var rLat = req.Latitude ?? req.Area.Latitude ?? whLat;
            var rLng = req.Longitude ?? req.Area.Longitude ?? whLng;
            return new
            {
                v.VoucherId,
                v.VoucherCode,
                WarehouseName = v.Warehouse.WarehouseName,
                req.RequestId,
                req.RequestCode,
                AreaName = req.Area.AreaName,
                req.AddressDetail,
                req.ContactName,
                req.ContactPhone,
                req.DisasterType,
                req.UrgencyLevel,
                v.IssuedAt,
                GoogleMapsDirUrl = BuildDirUrl(whLat, whLng, rLat, rLng),
                Items = v.StockIssueItems.Select(i => new
                {
                    i.SupplyItemId,
                    ItemName = i.SupplyItem.ItemName,
                    Unit = i.SupplyItem.Unit,
                    i.ActualIssuedQty
                }).ToList()
            };
        }).ToList();

        var deliveryEntities = await _context.DeliveryOrders
            .AsNoTracking()
            .Include(d => d.Request)
                .ThenInclude(r => r.Area)
            .Include(d => d.Voucher)
                .ThenInclude(v => v.Warehouse)
                    .ThenInclude(w => w.Area)
            .Include(d => d.DeliveryItems)
                .ThenInclude(i => i.SupplyItem)
            .Include(d => d.DeliveryItems)
                .ThenInclude(i => i.Batch)
            .OrderBy(d => d.ConfirmedByRequester ? 1 : 0)
            .ThenByDescending(d => d.AssignedAt)
            .Take(25)
            .ToListAsync(cancellationToken);

        var activeDeliveries = deliveryEntities.Select(d =>
        {
            var req = d.Request;
            var wh = d.Voucher.Warehouse;
            var whLat = wh.Latitude ?? wh.Area.Latitude ?? 16.054400m;
            var whLng = wh.Longitude ?? wh.Area.Longitude ?? 108.202200m;
            var rLat = req.Latitude ?? req.Area.Latitude ?? whLat;
            var rLng = req.Longitude ?? req.Area.Longitude ?? whLng;
            return new
            {
                d.DeliveryOrderId,
                d.DeliveryCode,
                d.Status,
                d.ConfirmedByRequester,
                d.AssignedAt,
                d.StartedAt,
                d.CompletedAt,
                d.FailureOrPartialReason,
                VoucherCode = d.Voucher.VoucherCode,
                WarehouseName = wh.WarehouseName,
                req.RequestId,
                req.RequestCode,
                AreaName = req.Area.AreaName,
                req.AddressDetail,
                req.ContactName,
                req.ContactPhone,
                req.UrgencyLevel,
                GoogleMapsDirUrl = BuildDirUrl(whLat, whLng, rLat, rLng),
                Items = d.DeliveryItems.Select(i => new
                {
                    i.DeliveryItemId,
                    i.SupplyItemId,
                    ItemName = i.SupplyItem.ItemName,
                    Unit = i.SupplyItem.Unit,
                    BatchCode = i.Batch.BatchCode,
                    i.IssuedQty,
                    i.DeliveredQty,
                    i.DamagedQty,
                    i.ReceivedQty
                }).ToList()
            };
        }).ToList();

        return Ok(new { readyVouchers, activeDeliveries });
    }

    [HttpPost("delivery/vouchers/{voucherId:int}/claim")]
    public async Task<IActionResult> ClaimDelivery(int voucherId, CancellationToken cancellationToken)
    {
        var (_, deliveryUserId, _) = await ResolveStaffIdsAsync(cancellationToken);

        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var voucher = await _context.StockIssueVouchers
            .Include(v => v.Allocation)
            .Include(v => v.StockIssueItems)
            .SingleOrDefaultAsync(v => v.VoucherId == voucherId, cancellationToken);

        if (voucher is null)
        {
            return NotFound(new { message = "Không tìm thấy phiếu xuất." });
        }

        if (voucher.Status != "ISSUED"
            || await _context.DeliveryOrders.AnyAsync(d => d.VoucherId == voucherId, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return BadRequest(new { message = "Chỉ phiếu đã xuất kho và chưa tạo đơn giao mới nhận được." });
        }

        var delivery = new DeliveryOrder
        {
            DeliveryCode = $"GH-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..38],
            RequestId = voucher.Allocation.RequestId,
            VoucherId = voucher.VoucherId,
            DeliveryStaffId = deliveryUserId,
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
            await transaction.RollbackAsync(cancellationToken);
            return BadRequest(new { message = "Phiếu xuất không có số lượng thực xuất để giao." });
        }

        _context.DeliveryOrders.Add(delivery);
        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            deliveryUserId, "CREATE_DELIVERY", "DeliveryOrders", delivery.DeliveryOrderId.ToString(),
            newData: new { delivery.DeliveryCode, delivery.RequestId, delivery.VoucherId, Source = "MOBILE_APP" },
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Ok(new { message = $"Đã nhận đơn giao hàng {delivery.DeliveryCode}.", delivery.DeliveryOrderId, delivery.DeliveryCode });
    }

    [HttpPost("delivery/{deliveryOrderId:int}/start")]
    public async Task<IActionResult> StartDelivery(int deliveryOrderId, CancellationToken cancellationToken)
    {
        var (_, deliveryUserId, _) = await ResolveStaffIdsAsync(cancellationToken);

        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var delivery = await _context.DeliveryOrders
            .FromSqlInterpolated($"SELECT * FROM dbo.DeliveryOrders WITH (UPDLOCK, ROWLOCK) WHERE DeliveryOrderId = {deliveryOrderId}")
            .SingleOrDefaultAsync(cancellationToken);

        if (delivery is null)
        {
            return NotFound(new { message = "Không tìm thấy đơn giao hàng." });
        }
        if (delivery.Status != "ASSIGNED")
        {
            await transaction.RollbackAsync(cancellationToken);
            return BadRequest(new { message = "Chỉ đơn đang ở trạng thái ASSIGNED mới có thể bắt đầu giao." });
        }

        delivery.Status = "IN_TRANSIT";
        delivery.StartedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            deliveryUserId, "UPDATE_DELIVERY", "DeliveryOrders", delivery.DeliveryOrderId.ToString(),
            oldData: new { Status = "ASSIGNED" },
            newData: new { delivery.Status, Source = "MOBILE_APP" },
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Ok(new { message = $"Đơn {delivery.DeliveryCode} đang vận chuyển.", delivery.Status });
    }

    [HttpPost("delivery/{deliveryOrderId:int}/complete")]
    public async Task<IActionResult> CompleteDelivery(
        int deliveryOrderId,
        [FromBody] CompleteDeliveryApiRequest body,
        CancellationToken cancellationToken)
    {
        var (_, deliveryUserId, _) = await ResolveStaffIdsAsync(cancellationToken);

        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var delivery = await _context.DeliveryOrders
            .FromSqlInterpolated($"SELECT * FROM dbo.DeliveryOrders WITH (UPDLOCK, ROWLOCK) WHERE DeliveryOrderId = {deliveryOrderId}")
            .Include(d => d.DeliveryItems)
            .SingleOrDefaultAsync(cancellationToken);

        if (delivery is null)
        {
            return NotFound(new { message = "Không tìm thấy đơn giao hàng." });
        }
        if (delivery.Status != "IN_TRANSIT" || body.Status is not ("DELIVERED" or "PARTIAL" or "FAILED"))
        {
            await transaction.RollbackAsync(cancellationToken);
            return BadRequest(new { message = "Trạng thái chuyển giao không hợp lệ." });
        }
        if (body.Status is "PARTIAL" or "FAILED" && string.IsNullOrWhiteSpace(body.Reason))
        {
            await transaction.RollbackAsync(cancellationToken);
            return BadRequest(new { message = "Vui lòng nhập nguyên nhân giao thiếu hoặc thất bại (QĐ10)." });
        }

        var posted = body.Items.GroupBy(i => i.DeliveryItemId).ToDictionary(g => g.Key, g => g.First());
        if (posted.Count != delivery.DeliveryItems.Count
            || delivery.DeliveryItems.Any(i => !posted.ContainsKey(i.DeliveryItemId)))
        {
            await transaction.RollbackAsync(cancellationToken);
            return BadRequest(new { message = "Danh sách mặt hàng giao không hợp lệ." });
        }

        foreach (var item in delivery.DeliveryItems)
        {
            var input = posted[item.DeliveryItemId];
            if (input.DeliveredQty < 0 || input.DeliveredQty > item.IssuedQty
                || input.DamagedQty < 0 || input.DamagedQty > input.DeliveredQty)
            {
                await transaction.RollbackAsync(cancellationToken);
                return BadRequest(new { message = "Số lượng giao hoặc hỏng không hợp lệ." });
            }
            if (body.Status == "DELIVERED" && input.DeliveredQty != item.IssuedQty)
            {
                await transaction.RollbackAsync(cancellationToken);
                return BadRequest(new { message = "Đơn giao đủ phải có số lượng giao bằng số lượng đã xuất." });
            }
            if (body.Status == "FAILED" && input.DeliveredQty != 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return BadRequest(new { message = "Đơn giao thất bại phải có số lượng giao bằng 0." });
            }
        }

        if (body.Status == "PARTIAL")
        {
            if (delivery.DeliveryItems.All(i => posted[i.DeliveryItemId].DeliveredQty >= i.IssuedQty))
            {
                await transaction.RollbackAsync(cancellationToken);
                return BadRequest(new { message = "Đơn giao một phần phải có ít nhất 1 mặt hàng giao thiếu." });
            }
            if (posted.Values.All(i => i.DeliveredQty == 0))
            {
                await transaction.RollbackAsync(cancellationToken);
                return BadRequest(new { message = "Đơn giao một phần phải có ít nhất 1 mặt hàng đã giao." });
            }
        }

        foreach (var item in delivery.DeliveryItems)
        {
            item.DeliveredQty = posted[item.DeliveryItemId].DeliveredQty;
            item.DamagedQty = posted[item.DeliveryItemId].DamagedQty;
        }

        var oldStatus = delivery.Status;
        delivery.Status = body.Status;
        delivery.CompletedAt = DateTime.UtcNow;
        delivery.FailureOrPartialReason = body.Reason?.Trim();

        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            deliveryUserId, "UPDATE_DELIVERY", "DeliveryOrders", delivery.DeliveryOrderId.ToString(),
            oldData: new { Status = oldStatus },
            newData: new { delivery.Status, delivery.FailureOrPartialReason, Source = "MOBILE_APP" },
            reason: delivery.FailureOrPartialReason,
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Ok(new { message = $"Đã cập nhật kết quả giao hàng ({delivery.Status}).", delivery.Status });
    }

    [HttpPost("delivery/{deliveryOrderId:int}/handover")]
    public async Task<IActionResult> ConfirmHandover(
        int deliveryOrderId,
        [FromBody] ConfirmHandoverApiRequest body,
        CancellationToken cancellationToken)
    {
        var (_, _, requesterUserId) = await ResolveStaffIdsAsync(cancellationToken);

        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var delivery = await _context.DeliveryOrders
            .FromSqlInterpolated($"SELECT * FROM dbo.DeliveryOrders WITH (UPDLOCK, ROWLOCK) WHERE DeliveryOrderId = {deliveryOrderId}")
            .Include(d => d.Request)
            .Include(d => d.DeliveryItems)
            .SingleOrDefaultAsync(cancellationToken);

        if (delivery is null)
        {
            return NotFound(new { message = "Không tìm thấy đơn giao hàng." });
        }
        if (delivery.ConfirmedByRequester || delivery.Status is not ("DELIVERED" or "PARTIAL" or "FAILED"))
        {
            await transaction.RollbackAsync(cancellationToken);
            return BadRequest(new { message = "Đơn chưa thể xác nhận bàn giao hoặc đã được xác nhận." });
        }

        var posted = body.Items.GroupBy(i => i.DeliveryItemId).ToDictionary(g => g.Key, g => g.First());
        if (posted.Count != delivery.DeliveryItems.Count
            || delivery.DeliveryItems.Any(i => !posted.ContainsKey(i.DeliveryItemId) || posted[i.DeliveryItemId].ReceivedQty < 0))
        {
            await transaction.RollbackAsync(cancellationToken);
            return BadRequest(new { message = "Số lượng thực nhận không hợp lệ." });
        }

        var hasDiscrepancy = delivery.DeliveryItems.Any(item =>
            posted[item.DeliveryItemId].ReceivedQty != item.IssuedQty || item.DamagedQty > 0);
        if (hasDiscrepancy && string.IsNullOrWhiteSpace(body.Reason))
        {
            await transaction.RollbackAsync(cancellationToken);
            return BadRequest(new { message = "Vui lòng nhập nguyên nhân chênh lệch để lập biên bản đối soát (QĐ11)." });
        }

        var discrepanciesCreated = 0;
        var reasonText = string.IsNullOrWhiteSpace(body.Reason) ? "Ghi nhận chênh lệch khi bàn giao." : body.Reason.Trim();

        foreach (var item in delivery.DeliveryItems)
        {
            var received = posted[item.DeliveryItemId].ReceivedQty;
            item.ReceivedQty = received;
            var shortageTotal = item.IssuedQty - received;

            if (received > item.IssuedQty)
            {
                AddDiscrepancy(delivery, item, "SURPLUS", item.IssuedQty, received, reasonText, requesterUserId);
                discrepanciesCreated++;
                if (item.DamagedQty > 0)
                {
                    var damagedEffective = Math.Min(item.DamagedQty, item.IssuedQty);
                    AddDiscrepancy(delivery, item, "DAMAGED", item.IssuedQty, item.IssuedQty - damagedEffective,
                        $"[Hư hỏng: {damagedEffective}] {reasonText}", requesterUserId);
                    discrepanciesCreated++;
                }
            }
            else if (item.DamagedQty > 0)
            {
                var damagedEffective = Math.Min(item.DamagedQty, item.IssuedQty);
                if (shortageTotal <= damagedEffective)
                {
                    var effectiveReceived = Math.Min(received, item.IssuedQty - damagedEffective);
                    AddDiscrepancy(delivery, item, "DAMAGED", item.IssuedQty, effectiveReceived,
                        $"[Hư hỏng: {damagedEffective}] {reasonText}", requesterUserId);
                    discrepanciesCreated++;
                }
                else
                {
                    var extraShortage = shortageTotal - damagedEffective;
                    var afterDamageQty = item.IssuedQty - damagedEffective;
                    AddDiscrepancy(delivery, item, "DAMAGED", item.IssuedQty, afterDamageQty,
                        $"[Hư hỏng: {damagedEffective}] {reasonText}", requesterUserId);
                    AddDiscrepancy(delivery, item, "SHORTAGE", afterDamageQty, received,
                        $"[Thiếu thêm ngoài hàng hỏng: {extraShortage}] {reasonText}", requesterUserId);
                    discrepanciesCreated += 2;
                }
            }
            else if (shortageTotal > 0)
            {
                AddDiscrepancy(delivery, item, "SHORTAGE", item.IssuedQty, received, reasonText, requesterUserId);
                discrepanciesCreated++;
            }
        }

        delivery.ConfirmedByRequester = true;
        delivery.RequesterConfirmedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        var relatedDeliveries = await _context.DeliveryOrders
            .Where(d => d.RequestId == delivery.RequestId)
            .ToListAsync(cancellationToken);
        var hasIncompleteAllocations = await _context.AllocationPlans.AnyAsync(
            a => a.RequestId == delivery.RequestId && a.Status != "ISSUED" && a.Status != "CANCELLED",
            cancellationToken);
        var hasUnconfirmedVouchers = await _context.StockIssueVouchers.AnyAsync(
            v => v.Allocation.RequestId == delivery.RequestId
                && v.Status == "ISSUED"
                && !v.DeliveryOrders.Any(d => d.ConfirmedByRequester),
            cancellationToken);

        if (!hasIncompleteAllocations && !hasUnconfirmedVouchers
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
            requesterUserId, "CONFIRM_HANDOVER", "DeliveryOrders", delivery.DeliveryOrderId.ToString(),
            newData: new { delivery.ConfirmedByRequester, delivery.RequesterConfirmedAt, discrepanciesCreated, Source = "MOBILE_APP" },
            reason: body.Reason,
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Ok(new
        {
            message = discrepanciesCreated > 0
                ? $"Đã xác nhận bàn giao và lập {discrepanciesCreated} biên bản đối soát (QĐ11)."
                : "Đã xác nhận bàn giao đầy đủ.",
            requestStatus = delivery.Request.Status,
            discrepanciesCreated
        });
    }

    private void AddDiscrepancy(
        DeliveryOrder delivery,
        DeliveryItem item,
        string type,
        int issuedQty,
        int actualReceivedQty,
        string reason,
        int reportedBy)
    {
        var trimmed = reason.Trim();
        if (trimmed.Length > 500) trimmed = trimmed[..500];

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
            ReportedBy = reportedBy,
            CreatedAt = DateTime.UtcNow
        });
    }

    private async Task<(int WarehouseUserId, int DeliveryUserId, int RequesterUserId)> ResolveStaffIdsAsync(
        CancellationToken cancellationToken)
    {
        var users = await _context.Users
            .AsNoTracking()
            .Where(u => u.IsActive && !u.IsLocked)
            .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
            .OrderBy(u => u.UserId)
            .ToListAsync(cancellationToken);

        int Pick(string roleCode)
        {
            var match = users.FirstOrDefault(u => u.UserRoles.Any(ur => ur.Role.RoleCode == roleCode));
            if (match is not null) return match.UserId;
            var admin = users.FirstOrDefault(u => u.UserRoles.Any(ur => ur.Role.RoleCode == "ADMIN"));
            return admin?.UserId ?? users.First().UserId;
        }

        return (Pick("WAREHOUSE"), Pick("DELIVERY"), Pick("REQUESTER"));
    }

    private static string BuildDirUrl(decimal fromLat, decimal fromLng, decimal toLat, decimal toLng)
    {
        return $"https://www.google.com/maps/dir/?api=1&origin={fromLat.ToString(CultureInfo.InvariantCulture)},{fromLng.ToString(CultureInfo.InvariantCulture)}&destination={toLat.ToString(CultureInfo.InvariantCulture)},{toLng.ToString(CultureInfo.InvariantCulture)}&travelmode=driving";
    }
}
