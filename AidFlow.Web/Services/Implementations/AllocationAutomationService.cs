using System.Data;
using AidFlow.Web.Data;
using AidFlow.Web.Hubs;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Services.Implementations;

public class AllocationAutomationService : IAllocationAutomationService
{
    private readonly AidFlowDbContext _context;
    private readonly IAuditLogService _auditLogService;
    private readonly IHubContext<NotificationsHub> _hubContext;
    private readonly IAutomationService _automationService;

    public AllocationAutomationService(
        AidFlowDbContext context,
        IAuditLogService auditLogService,
        IHubContext<NotificationsHub> hubContext,
        IAutomationService automationService)
    {
        _context = context;
        _auditLogService = auditLogService;
        _hubContext = hubContext;
        _automationService = automationService;
    }

    public async Task<int> EnsureIssueVouchersCreatedAsync(
        int allocationId,
        int actorUserId,
        CancellationToken cancellationToken = default)
    {
        var allocation = await _context.AllocationPlans
            .Include(a => a.AllocationItems)
                .ThenInclude(i => i.Batch)
                    .ThenInclude(b => b.Warehouse)
            .Include(a => a.StockIssueVouchers)
            .FirstOrDefaultAsync(a => a.AllocationId == allocationId, cancellationToken);

        if (allocation is null || allocation.Status != "CONFIRMED")
        {
            return 0;
        }

        var itemsToIssue = allocation.AllocationItems
            .Where(i => i.AllocatedQty - i.IssuedQty > 0)
            .ToList();

        if (itemsToIssue.Count == 0)
        {
            return 0;
        }

        var fallbackStaffId = await _context.UserRoles
            .AsNoTracking()
            .Where(ur => ur.User.IsActive && !ur.User.IsLocked && ur.Role.RoleCode == "WAREHOUSE")
            .Select(ur => (int?)ur.UserId)
            .FirstOrDefaultAsync(cancellationToken) ?? actorUserId;

        var existingWhIds = allocation.StockIssueVouchers
            .Select(v => v.WarehouseId)
            .ToHashSet();

        var createdCount = 0;
        var now = DateTime.UtcNow;

        foreach (var whGroup in itemsToIssue.GroupBy(i => i.Batch.WarehouseId))
        {
            if (existingWhIds.Contains(whGroup.Key))
            {
                continue;
            }

            var warehouse = whGroup.First().Batch.Warehouse;
            var staffId = warehouse.ManagerUserId ?? fallbackStaffId;
            var voucherCode = $"PXK-{now:yyMMddHHmmss}-{whGroup.Key}-{Guid.NewGuid():N}";
            if (voucherCode.Length > 38)
            {
                voucherCode = voucherCode[..38];
            }

            var voucher = new StockIssueVoucher
            {
                VoucherCode = voucherCode,
                AllocationId = allocation.AllocationId,
                WarehouseId = whGroup.Key,
                WarehouseStaffId = staffId,
                QrcodeValue = $"AIDFLOW:VOUCHER:{allocation.AllocationId}:{Guid.NewGuid():N}",
                Status = "CREATED",
                Note = $"Tự động lập từ phương án {allocation.AllocationCode}"
            };

            foreach (var item in whGroup)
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
            createdCount++;
        }

        if (createdCount > 0)
        {
            await _context.SaveChangesAsync(cancellationToken);
        }

        return createdCount;
    }

    public async Task<AllocationAutoResult> AutoAllocateRequestAsync(
        int requestId,
        int coordinatorId,
        bool autoConfirm,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var request = await _context.ReliefRequests
            .AsSplitQuery()
            .Include(r => r.Area)
            .Include(r => r.ReliefRequestItems)
                .ThenInclude(i => i.SupplyItem)
            .Include(r => r.AllocationPlans)
                .ThenInclude(a => a.AllocationItems)
            .FirstOrDefaultAsync(r => r.RequestId == requestId, cancellationToken);

        if (request is null)
        {
            return new AllocationAutoResult(false, "Không tìm thấy yêu cầu cứu trợ.");
        }

        if (request.Status is not ("APPROVED" or "ALLOCATED"))
        {
            return new AllocationAutoResult(false, $"Yêu cầu {request.RequestCode} ở trạng thái {request.Status}, chưa đủ điều kiện phân bổ (QĐ03).");
        }

        var alreadyByItem = request.AllocationPlans
            .Where(a => a.Status != "CANCELLED")
            .SelectMany(a => a.AllocationItems)
            .GroupBy(ai => ai.SupplyItemId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.AllocatedQty));

        var remainingDemands = request.ReliefRequestItems
            .Select(ri => new
            {
                ri.SupplyItemId,
                Needed = Math.Max(0, (ri.VerifiedQty ?? ri.RequestedQty) - alreadyByItem.GetValueOrDefault(ri.SupplyItemId, 0))
            })
            .Where(x => x.Needed > 0)
            .ToList();

        if (remainingDemands.Count == 0)
        {
            return new AllocationAutoResult(false, $"Yêu cầu {request.RequestCode} đã được phân bổ đủ theo nhu cầu xác minh.");
        }

        var reqLat = request.Latitude ?? request.Area.Latitude ?? 16.054400m;
        var reqLng = request.Longitude ?? request.Area.Longitude ?? 108.202200m;

        var warehouses = await _context.Warehouses
            .AsNoTracking()
            .Include(w => w.Area)
            .Where(w => w.IsActive)
            .ToListAsync(cancellationToken);

        var warehouseOrder = warehouses
            .Select(w =>
            {
                var wLat = w.Latitude ?? w.Area.Latitude ?? reqLat;
                var wLng = w.Longitude ?? w.Area.Longitude ?? reqLng;
                return new { w.WarehouseId, Dist = HaversineKm((double)reqLat, (double)reqLng, (double)wLat, (double)wLng) };
            })
            .OrderBy(x => x.Dist)
            .ThenBy(x => x.WarehouseId)
            .Select((x, idx) => new { x.WarehouseId, Order = idx })
            .ToDictionary(x => x.WarehouseId, x => x.Order);

        var today = DateOnly.FromDateTime(DateTime.Today);
        var neededIds = remainingDemands.Select(d => d.SupplyItemId).Distinct().ToList();
        var candidateBatches = await _context.InventoryBatches
            .AsNoTracking()
            .Where(b => neededIds.Contains(b.SupplyItemId) && (b.ExpiryDate == null || b.ExpiryDate >= today))
            .Select(b => new { b.BatchId, b.WarehouseId, b.ExpiryDate, b.ReceivedDate })
            .ToListAsync(cancellationToken);

        var orderedBatchIds = candidateBatches
            .Where(b => warehouseOrder.ContainsKey(b.WarehouseId))
            .OrderBy(b => warehouseOrder[b.WarehouseId])
            .ThenBy(b => b.ExpiryDate == null)
            .ThenBy(b => b.ExpiryDate)
            .ThenBy(b => b.ReceivedDate)
            .ThenBy(b => b.BatchId)
            .Select(b => b.BatchId)
            .ToList();

        var lockedBatches = new List<InventoryBatch>(orderedBatchIds.Count);
        foreach (var bid in orderedBatchIds)
        {
            var batch = await _context.InventoryBatches
                .FromSqlInterpolated($"SELECT * FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK) WHERE BatchId = {bid}")
                .SingleAsync(cancellationToken);
            lockedBatches.Add(batch);
        }

        var entries = new List<(InventoryBatch Batch, int SupplyItemId, int Qty)>();
        foreach (var demand in remainingDemands)
        {
            var remaining = demand.Needed;
            foreach (var batch in lockedBatches.Where(b => b.SupplyItemId == demand.SupplyItemId))
            {
                if (remaining <= 0) break;
                var avail = Math.Max(0, batch.OnHandQty - batch.ReservedQty - batch.DamagedQty - batch.ExpiredQty - batch.SafetyReserveQty);
                if (avail <= 0) continue;
                var take = Math.Min(remaining, avail);
                entries.Add((batch, demand.SupplyItemId, take));
                remaining -= take;
            }
        }

        if (entries.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new AllocationAutoResult(false, $"Hiện các kho không còn đủ tồn khả dụng để phân bổ tự động cho {request.RequestCode}.");
        }

        var shouldConfirm = autoConfirm || request.UrgencyLevel >= 4;
        var codePrefix = shouldConfirm ? "AL-AUTO" : "AL-DRF";
        var allocation = new AllocationPlan
        {
            AllocationCode = $"{codePrefix}-{now:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..38],
            RequestId = request.RequestId,
            CoordinatorId = coordinatorId,
            Status = shouldConfirm ? "CONFIRMED" : "DRAFT",
            CreatedAt = now,
            Note = shouldConfirm
                ? $"Tự động phân bổ kho gần nhất + FEFO ({request.RequestCode})"
                : $"Phương án nháp tự động kho gần nhất + FEFO ({request.RequestCode})"
        };

        var totalUnits = 0;
        foreach (var entry in entries)
        {
            totalUnits += entry.Qty;
            allocation.AllocationItems.Add(new AllocationItem
            {
                BatchId = entry.Batch.BatchId,
                SupplyItemId = entry.SupplyItemId,
                AllocatedQty = entry.Qty,
                IssuedQty = 0
            });

            if (shouldConfirm)
            {
                entry.Batch.ReservedQty += entry.Qty;
                entry.Batch.UpdatedAt = now;
            }
        }

        _context.AllocationPlans.Add(allocation);
        if (shouldConfirm)
        {
            request.Status = "ALLOCATED";
            request.UpdatedAt = now;
        }
        await _context.SaveChangesAsync(cancellationToken);

        var vouchersCreated = 0;
        if (shouldConfirm)
        {
            var idx = 0;
            foreach (var entry in entries)
            {
                idx++;
                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionCode = $"RES-AT-{allocation.AllocationId}-{idx}-{Guid.NewGuid():N}"[..40],
                    BatchId = entry.Batch.BatchId,
                    TransactionType = "RESERVE",
                    Quantity = entry.Qty,
                    BeforeOnHand = entry.Batch.OnHandQty,
                    AfterOnHand = entry.Batch.OnHandQty,
                    ReferenceType = "ALLOCATION",
                    ReferenceId = allocation.AllocationId,
                    PerformedBy = coordinatorId,
                    PerformedAt = now,
                    Note = $"Giữ chỗ tự động {allocation.AllocationCode} ({request.RequestCode})"
                });
            }

            await _context.SaveChangesAsync(cancellationToken);
            vouchersCreated = await EnsureIssueVouchersCreatedAsync(allocation.AllocationId, coordinatorId, cancellationToken);

            await NotifyWarehouseStaffAsync(
                $"Phiếu xuất tự động #{request.RequestCode}",
                $"Phương án {allocation.AllocationCode} ({totalUnits} đơn vị) đã giữ chỗ & tự tạo {vouchersCreated} phiếu xuất kho sẵn sàng.",
                allocation.AllocationId,
                now,
                cancellationToken);
        }

        var warehouseCount = entries.Select(e => e.Batch.WarehouseId).Distinct().Count();
        await _auditLogService.LogAsync(
            coordinatorId,
            shouldConfirm ? "AUTO_ALLOCATE_CONFIRMED" : "AUTO_ALLOCATE_DRAFT",
            "AllocationPlans",
            allocation.AllocationId.ToString(),
            null,
            new { allocation.AllocationCode, request.RequestCode, TotalUnits = totalUnits, WarehouseCount = warehouseCount, VouchersCreated = vouchersCreated },
            allocation.Note,
            ipAddress,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        if (shouldConfirm)
        {
            await TryRunAutomationScanSafeAsync(cancellationToken);
        }

        var msg = shouldConfirm
            ? $"Đã tự động phân bổ {totalUnits} đơn vị từ {warehouseCount} kho gần nhất ({allocation.AllocationCode}) và lập sẵn {vouchersCreated} phiếu xuất kho."
            : $"Đã tạo phương án nháp {allocation.AllocationCode} ({totalUnits} đơn vị từ {warehouseCount} kho). Kiểm tra và bấm Xác nhận để giữ chỗ & lập phiếu xuất.";

        return new AllocationAutoResult(true, msg, 1, totalUnits, vouchersCreated);
    }

    public async Task<AllocationAutoResult> ConfirmDraftAsync(
        int allocationId,
        int coordinatorId,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var allocation = await _context.AllocationPlans
            .Include(a => a.Request)
            .Include(a => a.AllocationItems)
            .FirstOrDefaultAsync(a => a.AllocationId == allocationId, cancellationToken);

        if (allocation is null)
        {
            return new AllocationAutoResult(false, "Không tìm thấy phương án phân bổ.");
        }

        if (allocation.Status != "DRAFT")
        {
            return new AllocationAutoResult(false, $"Phương án {allocation.AllocationCode} đang ở trạng thái {allocation.Status}, không thể xác nhận nháp.");
        }

        var batchIds = allocation.AllocationItems.Select(i => i.BatchId).Distinct().ToList();
        var lockedBatches = new Dictionary<int, InventoryBatch>(batchIds.Count);
        foreach (var bid in batchIds)
        {
            var batch = await _context.InventoryBatches
                .FromSqlInterpolated($"SELECT * FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK) WHERE BatchId = {bid}")
                .SingleAsync(cancellationToken);
            lockedBatches[bid] = batch;
        }

        foreach (var byBatch in allocation.AllocationItems.GroupBy(i => i.BatchId))
        {
            var batch = lockedBatches[byBatch.Key];
            var need = byBatch.Sum(x => x.AllocatedQty);
            var avail = Math.Max(0, batch.OnHandQty - batch.ReservedQty - batch.DamagedQty - batch.ExpiredQty - batch.SafetyReserveQty);
            if (need > avail)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new AllocationAutoResult(false, $"Lô {batch.BatchCode} chỉ còn {avail} khả dụng, không đủ {need} để xác nhận phương án nháp.");
            }
        }

        var totalUnits = 0;
        var idx = 0;
        foreach (var item in allocation.AllocationItems)
        {
            var batch = lockedBatches[item.BatchId];
            batch.ReservedQty += item.AllocatedQty;
            batch.UpdatedAt = now;
            totalUnits += item.AllocatedQty;
            idx++;

            _context.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionCode = $"RES-DR-{allocation.AllocationId}-{idx}-{Guid.NewGuid():N}"[..40],
                BatchId = batch.BatchId,
                TransactionType = "RESERVE",
                Quantity = item.AllocatedQty,
                BeforeOnHand = batch.OnHandQty,
                AfterOnHand = batch.OnHandQty,
                ReferenceType = "ALLOCATION",
                ReferenceId = allocation.AllocationId,
                PerformedBy = coordinatorId,
                PerformedAt = now,
                Note = $"Xác nhận phương án nháp {allocation.AllocationCode}"
            });
        }

        allocation.Status = "CONFIRMED";
        allocation.UpdatedAt = now;
        allocation.Request.Status = "ALLOCATED";
        allocation.Request.UpdatedAt = now;
        await _context.SaveChangesAsync(cancellationToken);

        var vouchersCreated = await EnsureIssueVouchersCreatedAsync(allocation.AllocationId, coordinatorId, cancellationToken);

        await NotifyWarehouseStaffAsync(
            $"Phiếu xuất mới #{allocation.Request.RequestCode}",
            $"Điều phối đã xác nhận {allocation.AllocationCode} ({totalUnits} đơn vị) và tạo sẵn {vouchersCreated} phiếu xuất kho.",
            allocation.AllocationId,
            now,
            cancellationToken);

        await _auditLogService.LogAsync(
            coordinatorId,
            "CONFIRM_DRAFT_ALLOCATION",
            "AllocationPlans",
            allocation.AllocationId.ToString(),
            new { Status = "DRAFT" },
            new { Status = "CONFIRMED", TotalUnits = totalUnits, VouchersCreated = vouchersCreated },
            $"Xác nhận nháp {allocation.AllocationCode}",
            ipAddress,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        await TryRunAutomationScanSafeAsync(cancellationToken);

        return new AllocationAutoResult(
            true,
            $"Đã xác nhận {allocation.AllocationCode} ({totalUnits} đơn vị) và lập sẵn {vouchersCreated} phiếu xuất kho.",
            1, totalUnits, vouchersCreated);
    }

    public async Task<AllocationAutoResult> CancelDraftAsync(
        int allocationId,
        int coordinatorId,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        var allocation = await _context.AllocationPlans
            .FirstOrDefaultAsync(a => a.AllocationId == allocationId, cancellationToken);

        if (allocation is null)
        {
            return new AllocationAutoResult(false, "Không tìm thấy phương án nháp.");
        }

        if (allocation.Status != "DRAFT")
        {
            return new AllocationAutoResult(false, $"Phương án {allocation.AllocationCode} không ở trạng thái nháp.");
        }

        allocation.Status = "CANCELLED";
        allocation.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            coordinatorId,
            "CANCEL_DRAFT_ALLOCATION",
            "AllocationPlans",
            allocation.AllocationId.ToString(),
            new { Status = "DRAFT" },
            new { Status = "CANCELLED" },
            $"Hủy phương án nháp {allocation.AllocationCode}",
            ipAddress,
            cancellationToken);

        return new AllocationAutoResult(true, $"Đã hủy phương án nháp {allocation.AllocationCode}.");
    }

    public async Task<AllocationAutoResult> BatchPriorityFairShareAllocateAsync(
        int coordinatorId,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var candidateRequests = await _context.ReliefRequests
            .AsSplitQuery()
            .Include(r => r.Area)
            .Include(r => r.ReliefRequestItems)
            .Include(r => r.AllocationPlans)
                .ThenInclude(a => a.AllocationItems)
            .Where(r => r.Status == "APPROVED" || r.Status == "ALLOCATED")
            .ToListAsync(cancellationToken);

        var demandQueue = candidateRequests
            .Select(r =>
            {
                var allocated = r.AllocationPlans
                    .Where(a => a.Status != "CANCELLED")
                    .SelectMany(a => a.AllocationItems)
                    .GroupBy(ai => ai.SupplyItemId)
                    .ToDictionary(g => g.Key, g => g.Sum(x => x.AllocatedQty));

                var itemDemands = r.ReliefRequestItems
                    .Select(ri => new
                    {
                        ri.SupplyItemId,
                        Need = Math.Max(0, (ri.VerifiedQty ?? ri.RequestedQty) - allocated.GetValueOrDefault(ri.SupplyItemId, 0))
                    })
                    .Where(x => x.Need > 0)
                    .ToDictionary(x => x.SupplyItemId, x => x.Need);

                return new { Request = r, ItemDemands = itemDemands };
            })
            .Where(x => x.ItemDemands.Count > 0)
            .OrderByDescending(x => x.Request.UrgencyLevel)
            .ThenBy(x => x.Request.CreatedAt)
            .ThenByDescending(x => x.Request.AffectedPeopleCount)
            .ToList();

        if (demandQueue.Count == 0)
        {
            return new AllocationAutoResult(false, "Tất cả yêu cầu đã phê duyệt đều đã được phân bổ đủ.");
        }

        var warehouses = await _context.Warehouses
            .AsNoTracking()
            .Include(w => w.Area)
            .Where(w => w.IsActive)
            .ToListAsync(cancellationToken);

        var whById = warehouses.ToDictionary(w => w.WarehouseId);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var neededItemIds = demandQueue.SelectMany(d => d.ItemDemands.Keys).Distinct().ToList();

        var candidateBatchIds = await _context.InventoryBatches
            .AsNoTracking()
            .Where(b => neededItemIds.Contains(b.SupplyItemId)
                && (b.ExpiryDate == null || b.ExpiryDate >= today)
                && (b.OnHandQty - b.ReservedQty - b.DamagedQty - b.ExpiredQty - b.SafetyReserveQty) > 0)
            .Select(b => b.BatchId)
            .ToListAsync(cancellationToken);

        if (candidateBatchIds.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new AllocationAutoResult(false, "Hiện không còn tồn khả dụng trong kho để phân bổ hàng loạt.");
        }

        var lockedBatches = new List<InventoryBatch>(candidateBatchIds.Count);
        foreach (var bid in candidateBatchIds)
        {
            var batch = await _context.InventoryBatches
                .FromSqlInterpolated($"SELECT * FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK) WHERE BatchId = {bid}")
                .SingleAsync(cancellationToken);
            if (whById.ContainsKey(batch.WarehouseId))
            {
                lockedBatches.Add(batch);
            }
        }

        var remainingPool = lockedBatches.ToDictionary(
            b => b.BatchId,
            b => Math.Max(0, b.OnHandQty - b.ReservedQty - b.DamagedQty - b.ExpiredQty - b.SafetyReserveQty));

        var plansCreated = 0;
        var totalUnitsAllocated = 0;
        var totalVouchersCreated = 0;
        var fairShareApplied = false;

        foreach (var tier in demandQueue.GroupBy(x => x.Request.UrgencyLevel).OrderByDescending(g => g.Key))
        {
            var tierList = tier
                .OrderBy(x => x.Request.CreatedAt)
                .ThenByDescending(x => x.Request.AffectedPeopleCount)
                .ToList();

            var quotas = tierList.ToDictionary(x => x.Request.RequestId, _ => new Dictionary<int, int>());
            var tierItemIds = tierList.SelectMany(x => x.ItemDemands.Keys).Distinct().ToList();

            foreach (var itemId in tierItemIds)
            {
                var poolAvail = lockedBatches
                    .Where(b => b.SupplyItemId == itemId)
                    .Sum(b => remainingPool[b.BatchId]);

                if (poolAvail <= 0)
                {
                    continue;
                }

                var demandEntries = tierList
                    .Where(x => x.ItemDemands.ContainsKey(itemId))
                    .Select(x => new { x.Request.RequestId, Need = x.ItemDemands[itemId] })
                    .ToList();

                var totalDemand = demandEntries.Sum(d => d.Need);
                if (totalDemand <= poolAvail)
                {
                    foreach (var d in demandEntries)
                    {
                        quotas[d.RequestId][itemId] = d.Need;
                    }
                }
                else
                {
                    fairShareApplied = true;
                    var assigned = new Dictionary<int, int>(demandEntries.Count);
                    var assignedSum = 0;

                    foreach (var d in demandEntries)
                    {
                        var share = Math.Min(d.Need, (int)Math.Floor((double)poolAvail * d.Need / totalDemand));
                        assigned[d.RequestId] = share;
                        assignedSum += share;
                    }

                    var rem = poolAvail - assignedSum;
                    foreach (var d in demandEntries)
                    {
                        if (rem <= 0) break;
                        if (assigned[d.RequestId] < d.Need)
                        {
                            assigned[d.RequestId] += 1;
                            rem--;
                        }
                    }

                    foreach (var (reqId, qty) in assigned.Where(kv => kv.Value > 0))
                    {
                        quotas[reqId][itemId] = qty;
                    }
                }
            }

            foreach (var entry in tierList)
            {
                var req = entry.Request;
                var reqQuotas = quotas[req.RequestId];
                if (reqQuotas.Count == 0)
                {
                    continue;
                }

                var reqLat = req.Latitude ?? req.Area.Latitude ?? 16.054400m;
                var reqLng = req.Longitude ?? req.Area.Longitude ?? 108.202200m;

                var whOrder = warehouses
                    .Select(w =>
                    {
                        var wLat = w.Latitude ?? w.Area.Latitude ?? reqLat;
                        var wLng = w.Longitude ?? w.Area.Longitude ?? reqLng;
                        return new { w.WarehouseId, Dist = HaversineKm((double)reqLat, (double)reqLng, (double)wLat, (double)wLng) };
                    })
                    .OrderBy(x => x.Dist)
                    .ThenBy(x => x.WarehouseId)
                    .Select((x, idx) => new { x.WarehouseId, Order = idx })
                    .ToDictionary(x => x.WarehouseId, x => x.Order);

                var orderedBatches = lockedBatches
                    .Where(b => whOrder.ContainsKey(b.WarehouseId) && remainingPool[b.BatchId] > 0)
                    .OrderBy(b => whOrder[b.WarehouseId])
                    .ThenBy(b => b.ExpiryDate == null)
                    .ThenBy(b => b.ExpiryDate)
                    .ThenBy(b => b.ReceivedDate)
                    .ThenBy(b => b.BatchId)
                    .ToList();

                var planEntries = new List<(InventoryBatch Batch, int SupplyItemId, int Qty)>();
                foreach (var (sid, quotaQty) in reqQuotas)
                {
                    var remaining = quotaQty;
                    foreach (var batch in orderedBatches.Where(b => b.SupplyItemId == sid))
                    {
                        if (remaining <= 0) break;
                        var avail = remainingPool[batch.BatchId];
                        if (avail <= 0) continue;
                        var take = Math.Min(remaining, avail);
                        remainingPool[batch.BatchId] -= take;
                        batch.ReservedQty += take;
                        batch.UpdatedAt = now;
                        planEntries.Add((batch, sid, take));
                        remaining -= take;
                    }
                }

                if (planEntries.Count == 0)
                {
                    continue;
                }

                var allocation = new AllocationPlan
                {
                    AllocationCode = $"AL-FS-{now:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..38],
                    RequestId = req.RequestId,
                    CoordinatorId = coordinatorId,
                    Status = "CONFIRMED",
                    CreatedAt = now,
                    Note = fairShareApplied
                        ? $"Phân bổ hàng loạt theo Ưu tiên Mức {req.UrgencyLevel} + Fair-Share"
                        : $"Phân bổ hàng loạt tự động theo Ưu tiên Mức {req.UrgencyLevel}"
                };

                var planUnits = 0;
                foreach (var pe in planEntries)
                {
                    planUnits += pe.Qty;
                    allocation.AllocationItems.Add(new AllocationItem
                    {
                        BatchId = pe.Batch.BatchId,
                        SupplyItemId = pe.SupplyItemId,
                        AllocatedQty = pe.Qty,
                        IssuedQty = 0
                    });
                }

                _context.AllocationPlans.Add(allocation);
                req.Status = "ALLOCATED";
                req.UpdatedAt = now;
                await _context.SaveChangesAsync(cancellationToken);

                var txIdx = 0;
                foreach (var pe in planEntries)
                {
                    txIdx++;
                    _context.InventoryTransactions.Add(new InventoryTransaction
                    {
                        TransactionCode = $"RES-FS-{allocation.AllocationId}-{txIdx}-{Guid.NewGuid():N}"[..40],
                        BatchId = pe.Batch.BatchId,
                        TransactionType = "RESERVE",
                        Quantity = pe.Qty,
                        BeforeOnHand = pe.Batch.OnHandQty,
                        AfterOnHand = pe.Batch.OnHandQty,
                        ReferenceType = "ALLOCATION",
                        ReferenceId = allocation.AllocationId,
                        PerformedBy = coordinatorId,
                        PerformedAt = now,
                        Note = $"Giữ chỗ hàng loạt {allocation.AllocationCode} ({req.RequestCode})"
                    });
                }

                await _context.SaveChangesAsync(cancellationToken);
                var vouchers = await EnsureIssueVouchersCreatedAsync(allocation.AllocationId, coordinatorId, cancellationToken);

                plansCreated++;
                totalUnitsAllocated += planUnits;
                totalVouchersCreated += vouchers;
            }
        }

        if (plansCreated == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new AllocationAutoResult(false, "Không có mặt hàng nào còn đủ tồn khả dụng để phân bổ.");
        }

        await NotifyWarehouseStaffAsync(
            $"Phân bổ hàng loạt ({plansCreated} phương án)",
            $"Hệ thống vừa giữ chỗ {totalUnitsAllocated} đơn vị và lập sẵn {totalVouchersCreated} phiếu xuất kho theo thứ tự ưu tiên.",
            null,
            now,
            cancellationToken);

        await _auditLogService.LogAsync(
            coordinatorId,
            "BATCH_FAIRSHARE_ALLOCATE",
            "AllocationPlans",
            "BATCH",
            null,
            new { PlansCreated = plansCreated, TotalUnits = totalUnitsAllocated, VouchersCreated = totalVouchersCreated, FairShareApplied = fairShareApplied },
            "Phân bổ hàng loạt theo độ ưu tiên + Fair-Share",
            ipAddress,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        await TryRunAutomationScanSafeAsync(cancellationToken);

        var summaryMsg = fairShareApplied
            ? $"Đã phân bổ hàng loạt {plansCreated} yêu cầu ({totalUnitsAllocated} đơn vị, {totalVouchersCreated} phiếu xuất sẵn sàng) — đã áp dụng chia công bằng (Fair-Share) cho các ca thiếu hàng cùng mức ưu tiên."
            : $"Đã phân bổ hàng loạt {plansCreated} yêu cầu ({totalUnitsAllocated} đơn vị) và lập sẵn {totalVouchersCreated} phiếu xuất kho.";

        return new AllocationAutoResult(true, summaryMsg, plansCreated, totalUnitsAllocated, totalVouchersCreated, fairShareApplied);
    }

    private async Task NotifyWarehouseStaffAsync(
        string title,
        string message,
        int? referenceId,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var staffIds = await _context.UserRoles
            .AsNoTracking()
            .Where(ur => ur.User.IsActive && !ur.User.IsLocked
                && (ur.Role.RoleCode == "WAREHOUSE" || ur.Role.RoleCode == "COORDINATOR" || ur.Role.RoleCode == "ADMIN"))
            .Select(ur => ur.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var safeTitle = title.Length <= 200 ? title : title[..200];
        var safeMsg = message.Length <= 500 ? message : message[..500];

        foreach (var uid in staffIds)
        {
            _context.Notifications.Add(new Notification
            {
                UserId = uid,
                Title = safeTitle,
                Message = safeMsg,
                NotificationType = "AUTO_ALLOCATION",
                ReferenceType = "ALLOCATION",
                ReferenceId = referenceId,
                IsRead = false,
                CreatedAt = now
            });
        }

        if (staffIds.Count > 0)
        {
            await _context.SaveChangesAsync(cancellationToken);
            foreach (var uid in staffIds)
            {
                try
                {
                    await _hubContext.Clients.User(uid.ToString())
                        .SendAsync("NotificationReceived", new
                        {
                            Title = safeTitle,
                            Message = safeMsg,
                            NotificationType = "AUTO_ALLOCATION"
                        }, cancellationToken);
                }
                catch
                {
                    // Ignore SignalR failure
                }
            }
        }
    }

    private async Task TryRunAutomationScanSafeAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _automationService.RunAutomationScanAsync(cancellationToken);
        }
        catch
        {
            // Post-commit automation scan must not fail allocation flow
        }
    }

    private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6371.0;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return r * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
}
