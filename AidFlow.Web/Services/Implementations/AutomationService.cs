using System.Data;
using AidFlow.Web.Data;
using AidFlow.Web.Hubs;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Services.Implementations;

public class AutomationService : IAutomationService
{
    private static readonly string[] TerminalStatuses = ["COMPLETED", "CANCELLED", "REJECTED"];
    private static readonly string[] CoordinatorRoles = ["COORDINATOR", "ADMIN"];
    private static readonly string[] WarehouseAndCoordinatorRoles = ["WAREHOUSE", "COORDINATOR", "ADMIN"];

    private readonly AidFlowDbContext _context;
    private readonly IAuditLogService _auditLogService;
    private readonly IHubContext<NotificationsHub> _hubContext;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AutomationService> _logger;

    public AutomationService(
        AidFlowDbContext context,
        IAuditLogService auditLogService,
        IHubContext<NotificationsHub> hubContext,
        IConfiguration configuration,
        ILogger<AutomationService> logger)
    {
        _context = context;
        _auditLogService = auditLogService;
        _hubContext = hubContext;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<AutomationOverviewDto> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var slaBreaches = await ComputeSlaBreachesAsync(now, cancellationToken);
        var hotspots = await ComputeHotspotClustersAsync(now, cancellationToken);

        var proposalEntities = await _context.WarehouseTransferProposals
            .AsNoTracking()
            .Include(t => t.FromWarehouse)
            .Include(t => t.ToWarehouse)
            .Include(t => t.SupplyItem)
            .OrderBy(t => t.Status == "PROPOSED" ? 0 : 1)
            .ThenByDescending(t => t.CreatedAt)
            .Take(50)
            .ToListAsync(cancellationToken);

        var proposals = proposalEntities.Select(ToProposalDto).ToList();

        var proposedCount = proposals.Count(p => p.Status == "PROPOSED");

        return new AutomationOverviewDto(
            now,
            slaBreaches.Count,
            proposedCount,
            hotspots.Count,
            slaBreaches,
            proposals,
            hotspots);
    }

    public async Task<AutomationScanResultDto> RunAutomationScanAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var actorUserId = await ResolveSystemActorIdAsync(null, cancellationToken);

        var slaBreaches = await ComputeSlaBreachesAsync(now, cancellationToken);
        var newSlaAlerts = await EscalateSlaBreachesAsync(slaBreaches, now, actorUserId, cancellationToken);

        var newTransfers = await GenerateReplenishmentProposalsAsync(now, actorUserId, cancellationToken);
        var hotspots = await ComputeHotspotClustersAsync(now, cancellationToken);

        var summary = $"SLA quá hạn: {slaBreaches.Count} (cảnh báo mới: {newSlaAlerts}), " +
                      $"đề xuất bù kho mới: {newTransfers}, cụm điểm nóng GPS: {hotspots.Count}.";

        return new AutomationScanResultDto(
            now,
            newSlaAlerts,
            newTransfers,
            slaBreaches.Count,
            hotspots.Count,
            summary);
    }

    public async Task<AutomationActionResultDto> ExecuteTransferAsync(
        int transferId,
        int? actorUserId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var resolvedUserId = await ResolveSystemActorIdAsync(actorUserId, cancellationToken);
        if (resolvedUserId == null)
        {
            return new AutomationActionResultDto(false, "Không tìm thấy tài khoản thực thi hợp lệ trong hệ thống.");
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var proposal = await _context.WarehouseTransferProposals
            .Include(p => p.FromWarehouse)
            .Include(p => p.ToWarehouse)
            .Include(p => p.SupplyItem)
            .FirstOrDefaultAsync(p => p.TransferId == transferId, cancellationToken);

        if (proposal == null)
        {
            return new AutomationActionResultDto(false, "Không tìm thấy phiếu đề xuất chuyển kho.");
        }

        if (!string.Equals(proposal.Status, "PROPOSED", StringComparison.OrdinalIgnoreCase))
        {
            return new AutomationActionResultDto(false, $"Đề xuất {proposal.TransferCode} đang ở trạng thái {proposal.Status}, không thể duyệt.");
        }

        var donorBatches = await _context.InventoryBatches
            .Where(b => b.WarehouseId == proposal.FromWarehouseId && b.SupplyItemId == proposal.SupplyItemId)
            .ToListAsync(cancellationToken);

        var usableDonorBatches = donorBatches
            .Select(b => new
            {
                Batch = b,
                Available = b.OnHandQty - b.ReservedQty - b.DamagedQty - b.ExpiredQty - b.SafetyReserveQty
            })
            .Where(x => x.Available > 0)
            .OrderBy(x => x.Batch.ExpiryDate == null ? 1 : 0)
            .ThenBy(x => x.Batch.ExpiryDate)
            .ThenBy(x => x.Batch.ReceivedDate)
            .ThenBy(x => x.Batch.BatchId)
            .ToList();

        var totalDonorAvailable = usableDonorBatches.Sum(x => x.Available);
        if (totalDonorAvailable < proposal.Quantity)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new AutomationActionResultDto(
                false,
                $"Kho nguồn {proposal.FromWarehouse.WarehouseName} chỉ còn {totalDonorAvailable} {proposal.SupplyItem.Unit}, không đủ {proposal.Quantity} để chuyển.");
        }

        var remaining = proposal.Quantity;
        DateOnly? earliestExpiry = null;

        foreach (var entry in usableDonorBatches)
        {
            if (remaining <= 0)
            {
                break;
            }

            var take = Math.Min(remaining, entry.Available);
            var beforeOnHand = entry.Batch.OnHandQty;
            entry.Batch.OnHandQty -= take;
            entry.Batch.UpdatedAt = now;
            remaining -= take;

            if (entry.Batch.ExpiryDate.HasValue && (!earliestExpiry.HasValue || entry.Batch.ExpiryDate < earliestExpiry))
            {
                earliestExpiry = entry.Batch.ExpiryDate;
            }

            _context.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionCode = BuildCode("TRFEX", now),
                BatchId = entry.Batch.BatchId,
                TransactionType = "EXPORT",
                Quantity = take,
                BeforeOnHand = beforeOnHand,
                AfterOnHand = entry.Batch.OnHandQty,
                ReferenceType = "TRANSFER",
                ReferenceId = proposal.TransferId,
                PerformedBy = resolvedUserId.Value,
                PerformedAt = now,
                Note = $"Điều chuyển tự động sang {proposal.ToWarehouse.WarehouseCode} ({proposal.TransferCode})"
            });
        }

        var currentDestReserve = await _context.InventoryBatches
            .Where(b => b.WarehouseId == proposal.ToWarehouseId && b.SupplyItemId == proposal.SupplyItemId)
            .SumAsync(b => (int?)b.SafetyReserveQty, cancellationToken) ?? 0;

        var targetReserveFloor = Math.Max(10, proposal.SupplyItem.MinStockAlert / 3);
        var reserveShortfall = Math.Max(0, targetReserveFloor - currentDestReserve);
        var safetyReserveToAllocate = Math.Min(proposal.Quantity, Math.Max(reserveShortfall, proposal.Quantity / 4));

        var incomingBatch = new InventoryBatch
        {
            BatchCode = BuildCode($"TRFB-{proposal.ToWarehouse.WarehouseCode}", now, 50),
            WarehouseId = proposal.ToWarehouseId,
            SupplyItemId = proposal.SupplyItemId,
            ReceivedDate = DateOnly.FromDateTime(now),
            ExpiryDate = earliestExpiry,
            OnHandQty = proposal.Quantity,
            ReservedQty = 0,
            DamagedQty = 0,
            ExpiredQty = 0,
            SafetyReserveQty = safetyReserveToAllocate,
            UpdatedAt = now
        };

        _context.InventoryBatches.Add(incomingBatch);
        await _context.SaveChangesAsync(cancellationToken);

        _context.InventoryTransactions.Add(new InventoryTransaction
        {
            TransactionCode = BuildCode("TRFIM", now),
            BatchId = incomingBatch.BatchId,
            TransactionType = "IMPORT",
            Quantity = proposal.Quantity,
            BeforeOnHand = 0,
            AfterOnHand = proposal.Quantity,
            ReferenceType = "TRANSFER",
            ReferenceId = proposal.TransferId,
            PerformedBy = resolvedUserId.Value,
            PerformedAt = now,
            Note = $"Nhận điều chuyển từ {proposal.FromWarehouse.WarehouseCode} ({proposal.TransferCode})"
        });

        if (safetyReserveToAllocate > 0)
        {
            _context.InventoryTransactions.Add(new InventoryTransaction
            {
                TransactionCode = BuildCode("TRFSR", now),
                BatchId = incomingBatch.BatchId,
                TransactionType = "SAFETY_RESERVE",
                Quantity = safetyReserveToAllocate,
                BeforeOnHand = proposal.Quantity,
                AfterOnHand = proposal.Quantity,
                ReferenceType = "TRANSFER",
                ReferenceId = proposal.TransferId,
                PerformedBy = resolvedUserId.Value,
                PerformedAt = now,
                Note = $"Khôi phục quỹ dự trữ phòng thiếu ({safetyReserveToAllocate} {proposal.SupplyItem.Unit}) từ {proposal.TransferCode}"
            });
        }

        proposal.Status = "COMPLETED";
        proposal.ExecutedAt = now;
        proposal.ExecutedByUserId = resolvedUserId.Value;

        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            resolvedUserId.Value,
            "EXECUTE_WAREHOUSE_TRANSFER",
            "WAREHOUSE_TRANSFER",
            proposal.TransferId.ToString(),
            new { Status = "PROPOSED" },
            new
            {
                Status = "COMPLETED",
                proposal.TransferCode,
                proposal.FromWarehouseId,
                proposal.ToWarehouseId,
                proposal.SupplyItemId,
                proposal.Quantity,
                SafetyReserveRestored = safetyReserveToAllocate
            },
            $"Thực thi điều chuyển liên kho {proposal.TransferCode}",
            null,
            cancellationToken);

        var targetUserIds = await GetActiveUserIdsByRolesAsync(WarehouseAndCoordinatorRoles, cancellationToken);
        await AddNotificationsAsync(
            targetUserIds,
            "TRANSFER_COMPLETED",
            $"Đã điều chuyển {proposal.TransferCode}",
            $"Đã chuyển {proposal.Quantity} {proposal.SupplyItem.Unit} {proposal.SupplyItem.ItemName} từ {proposal.FromWarehouse.WarehouseName} về {proposal.ToWarehouse.WarehouseName}.",
            "WAREHOUSE_TRANSFER",
            proposal.TransferId,
            now,
            dedupeHours: 0,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return new AutomationActionResultDto(
            true,
            $"Đã thực thi điều chuyển {proposal.Quantity} {proposal.SupplyItem.Unit} {proposal.SupplyItem.ItemName} từ {proposal.FromWarehouse.WarehouseName} sang {proposal.ToWarehouse.WarehouseName} (dự trữ bổ sung: {safetyReserveToAllocate}).",
            ToProposalDto(proposal));
    }

    public async Task<AutomationActionResultDto> CancelTransferAsync(
        int transferId,
        int? actorUserId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var resolvedUserId = await ResolveSystemActorIdAsync(actorUserId, cancellationToken);

        var proposal = await _context.WarehouseTransferProposals
            .Include(p => p.FromWarehouse)
            .Include(p => p.ToWarehouse)
            .Include(p => p.SupplyItem)
            .FirstOrDefaultAsync(p => p.TransferId == transferId, cancellationToken);

        if (proposal == null)
        {
            return new AutomationActionResultDto(false, "Không tìm thấy phiếu đề xuất chuyển kho.");
        }

        if (!string.Equals(proposal.Status, "PROPOSED", StringComparison.OrdinalIgnoreCase))
        {
            return new AutomationActionResultDto(false, $"Đề xuất {proposal.TransferCode} đã ở trạng thái {proposal.Status}.");
        }

        proposal.Status = "CANCELLED";
        proposal.ExecutedAt = now;
        proposal.ExecutedByUserId = resolvedUserId;

        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            resolvedUserId,
            "CANCEL_WAREHOUSE_TRANSFER",
            "WAREHOUSE_TRANSFER",
            proposal.TransferId.ToString(),
            new { Status = "PROPOSED" },
            new { Status = "CANCELLED", proposal.TransferCode },
            $"Hủy đề xuất chuyển kho {proposal.TransferCode}",
            null,
            cancellationToken);

        return new AutomationActionResultDto(true, $"Đã hủy đề xuất {proposal.TransferCode}.", ToProposalDto(proposal));
    }

    private async Task<List<SlaBreachItemDto>> ComputeSlaBreachesAsync(DateTime now, CancellationToken cancellationToken)
    {
        var activeRequests = await _context.ReliefRequests
            .AsNoTracking()
            .Include(r => r.Area)
            .Where(r => !TerminalStatuses.Contains(r.Status))
            .OrderByDescending(r => r.UrgencyLevel)
            .ThenBy(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        var breaches = new List<SlaBreachItemDto>();
        foreach (var req in activeRequests)
        {
            var slaMinutes = GetSlaMinutes(req.UrgencyLevel);
            var elapsedMinutes = Math.Max(0, (int)Math.Floor((now - req.CreatedAt).TotalMinutes));
            if (elapsedMinutes > slaMinutes)
            {
                breaches.Add(new SlaBreachItemDto(
                    req.RequestId,
                    req.RequestCode,
                    req.Area?.AreaName ?? "Chưa rõ khu vực",
                    req.DisasterType,
                    req.UrgencyLevel,
                    req.Status,
                    elapsedMinutes,
                    slaMinutes,
                    elapsedMinutes - slaMinutes,
                    req.CreatedAt));
            }
        }

        return breaches
            .OrderByDescending(b => b.UrgencyLevel)
            .ThenByDescending(b => b.OverdueMinutes)
            .ToList();
    }

    private async Task<int> EscalateSlaBreachesAsync(
        List<SlaBreachItemDto> breaches,
        DateTime now,
        int? actorUserId,
        CancellationToken cancellationToken)
    {
        if (breaches.Count == 0)
        {
            return 0;
        }

        var coordinatorIds = await GetActiveUserIdsByRolesAsync(CoordinatorRoles, cancellationToken);
        if (coordinatorIds.Count == 0)
        {
            return 0;
        }

        var createdAlerts = 0;
        foreach (var breach in breaches)
        {
            var title = $"Cảnh báo SLA quá hạn #{breach.RequestCode}";
            var message = $"Yêu cầu {breach.RequestCode} ({breach.AreaName}, mức {breach.UrgencyLevel}) ở trạng thái {breach.Status} đã quá hạn {breach.OverdueMinutes} phút (SLA {breach.SlaLimitMinutes} phút).";

            var added = await AddNotificationsAsync(
                coordinatorIds,
                "SLA_BREACH",
                title,
                message,
                "RELIEF_REQUEST",
                breach.RequestId,
                now,
                dedupeHours: 2,
                cancellationToken);

            if (added > 0)
            {
                createdAlerts += added;
                await _auditLogService.LogAsync(
                    actorUserId,
                    "SLA_ESCALATION",
                    "RELIEF_REQUEST",
                    breach.RequestId.ToString(),
                    null,
                    new
                    {
                        breach.RequestCode,
                        breach.UrgencyLevel,
                        breach.Status,
                        breach.ElapsedMinutes,
                        breach.SlaLimitMinutes,
                        breach.OverdueMinutes
                    },
                    $"Tự động nâng cấp cảnh báo SLA quá {breach.OverdueMinutes} phút",
                    null,
                    cancellationToken);
            }
        }

        return createdAlerts;
    }

    private async Task<int> GenerateReplenishmentProposalsAsync(
        DateTime now,
        int? actorUserId,
        CancellationToken cancellationToken)
    {
        var warehouses = await _context.Warehouses
            .AsNoTracking()
            .Where(w => w.IsActive)
            .ToListAsync(cancellationToken);

        var items = await _context.SupplyItems
            .AsNoTracking()
            .Where(s => s.IsActive)
            .ToListAsync(cancellationToken);

        if (warehouses.Count < 2 || items.Count == 0)
        {
            return 0;
        }

        var batchAggregates = await _context.InventoryBatches
            .AsNoTracking()
            .GroupBy(b => new { b.WarehouseId, b.SupplyItemId })
            .Select(g => new
            {
                g.Key.WarehouseId,
                g.Key.SupplyItemId,
                TotalAvailable = g.Sum(x => x.OnHandQty - x.ReservedQty - x.DamagedQty - x.ExpiredQty - x.SafetyReserveQty),
                TotalSafetyReserve = g.Sum(x => x.SafetyReserveQty)
            })
            .ToListAsync(cancellationToken);

        var stockMap = batchAggregates.ToDictionary(
            x => (x.WarehouseId, x.SupplyItemId),
            x => (Available: Math.Max(0, x.TotalAvailable), Reserve: Math.Max(0, x.TotalSafetyReserve)));

        var openProposals = await _context.WarehouseTransferProposals
            .AsNoTracking()
            .Where(p => p.Status == "PROPOSED")
            .Select(p => new { p.ToWarehouseId, p.SupplyItemId })
            .ToListAsync(cancellationToken);

        var openKeys = openProposals
            .Select(p => (p.ToWarehouseId, p.SupplyItemId))
            .ToHashSet();

        var createdProposals = new List<WarehouseTransferProposal>();
        // Track remaining donor capacity within this scan pass so multiple low warehouses don't over-draft one donor.
        var virtualDonorDeductions = new Dictionary<(int WarehouseId, int SupplyItemId), int>();

        foreach (var targetWh in warehouses)
        {
            foreach (var item in items)
            {
                if (openKeys.Contains((targetWh.WarehouseId, item.SupplyItemId)))
                {
                    continue;
                }

                stockMap.TryGetValue((targetWh.WarehouseId, item.SupplyItemId), out var destStock);
                var minReserveFloor = Math.Max(10, item.MinStockAlert / 3);
                var isLowAvailable = destStock.Available <= item.MinStockAlert;
                var isLowReserve = destStock.Reserve < minReserveFloor;

                if (!isLowAvailable && !isLowReserve)
                {
                    continue;
                }

                var availShortfall = Math.Max(0, item.MinStockAlert * 2 - destStock.Available);
                var reserveShortfall = Math.Max(0, minReserveFloor - destStock.Reserve);
                var neededQty = Math.Max(10, Math.Max(availShortfall, reserveShortfall));

                var candidates = warehouses
                    .Where(d => d.WarehouseId != targetWh.WarehouseId)
                    .Select(d =>
                    {
                        stockMap.TryGetValue((d.WarehouseId, item.SupplyItemId), out var donorStock);
                        virtualDonorDeductions.TryGetValue((d.WarehouseId, item.SupplyItemId), out var reservedInScan);
                        var effectiveAvailable = Math.Max(0, donorStock.Available - reservedInScan);
                        var donorSurplus = effectiveAvailable - item.MinStockAlert;
                        var distKm = ComputeDistanceKm(d, targetWh);
                        return new { Donor = d, Surplus = donorSurplus, DistanceKm = distKm };
                    })
                    .Where(x => x.Surplus >= 10)
                    .OrderBy(x => x.DistanceKm)
                    .ThenByDescending(x => x.Surplus)
                    .ToList();

                var bestDonor = candidates.FirstOrDefault();
                if (bestDonor == null)
                {
                    continue;
                }

                var transferQty = Math.Min(neededQty, bestDonor.Surplus);
                if (transferQty <= 0)
                {
                    continue;
                }

                var reasonText = isLowAvailable && isLowReserve
                    ? $"Tồn khả dụng ({destStock.Available}) ≤ ngưỡng ({item.MinStockAlert}) & dự trữ ({destStock.Reserve}) < mức an toàn ({minReserveFloor})."
                    : isLowAvailable
                        ? $"Tồn khả dụng ({destStock.Available}) ≤ ngưỡng cảnh báo ({item.MinStockAlert})."
                        : $"Quỹ dự trữ phòng thiếu ({destStock.Reserve}) < mức an toàn ({minReserveFloor}).";

                var proposal = new WarehouseTransferProposal
                {
                    TransferCode = BuildCode("TRF", now),
                    FromWarehouseId = bestDonor.Donor.WarehouseId,
                    ToWarehouseId = targetWh.WarehouseId,
                    SupplyItemId = item.SupplyItemId,
                    Quantity = transferQty,
                    Reason = reasonText.Length > 300 ? reasonText[..300] : reasonText,
                    DistanceKm = Math.Round((decimal)bestDonor.DistanceKm, 2),
                    Status = "PROPOSED",
                    CreatedAt = now
                };

                _context.WarehouseTransferProposals.Add(proposal);
                createdProposals.Add(proposal);
                openKeys.Add((targetWh.WarehouseId, item.SupplyItemId));

                var donorKey = (bestDonor.Donor.WarehouseId, item.SupplyItemId);
                virtualDonorDeductions[donorKey] = virtualDonorDeductions.GetValueOrDefault(donorKey) + transferQty;
            }
        }

        if (createdProposals.Count == 0)
        {
            return 0;
        }

        await _context.SaveChangesAsync(cancellationToken);

        var warehouseMap = warehouses.ToDictionary(w => w.WarehouseId);
        var itemMap = items.ToDictionary(i => i.SupplyItemId);
        var targetUsers = await GetActiveUserIdsByRolesAsync(WarehouseAndCoordinatorRoles, cancellationToken);

        foreach (var proposal in createdProposals)
        {
            var fromWh = warehouseMap[proposal.FromWarehouseId];
            var toWh = warehouseMap[proposal.ToWarehouseId];
            var item = itemMap[proposal.SupplyItemId];

            await _auditLogService.LogAsync(
                actorUserId,
                "AUTO_TRANSFER_PROPOSED",
                "WAREHOUSE_TRANSFER",
                proposal.TransferId.ToString(),
                null,
                new
                {
                    proposal.TransferCode,
                    From = fromWh.WarehouseCode,
                    To = toWh.WarehouseCode,
                    Item = item.ItemCode,
                    proposal.Quantity,
                    proposal.DistanceKm
                },
                proposal.Reason,
                null,
                cancellationToken);

            await AddNotificationsAsync(
                targetUsers,
                "TRANSFER_PROPOSED",
                $"Đề xuất bù kho {proposal.TransferCode}",
                $"Đề xuất chuyển {proposal.Quantity} {item.Unit} {item.ItemName} từ {fromWh.WarehouseName} → {toWh.WarehouseName} ({proposal.DistanceKm:0.#} km).",
                "WAREHOUSE_TRANSFER",
                proposal.TransferId,
                now,
                dedupeHours: 24,
                cancellationToken);
        }

        return createdProposals.Count;
    }

    private async Task<List<HotspotClusterDto>> ComputeHotspotClustersAsync(DateTime now, CancellationToken cancellationToken)
    {
        var radiusKm = GetHotspotRadiusKm();
        var windowHours = GetHotspotWindowHours();
        var cutoff = now.AddHours(-windowHours);

        var recentRequests = await _context.ReliefRequests
            .AsNoTracking()
            .Include(r => r.Area)
            .Where(r => r.CreatedAt >= cutoff && !TerminalStatuses.Contains(r.Status))
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        var geoItems = recentRequests
            .Select(r => new
            {
                Request = r,
                Lat = r.Latitude ?? r.Area?.Latitude,
                Lng = r.Longitude ?? r.Area?.Longitude
            })
            .Where(x => x.Lat.HasValue && x.Lng.HasValue)
            .ToList();

        var visited = new bool[geoItems.Count];
        var clusters = new List<HotspotClusterDto>();

        for (var i = 0; i < geoItems.Count; i++)
        {
            if (visited[i])
            {
                continue;
            }

            visited[i] = true;
            var queue = new Queue<int>();
            queue.Enqueue(i);
            var memberIndices = new List<int> { i };

            while (queue.Count > 0)
            {
                var currentIdx = queue.Dequeue();
                var curr = geoItems[currentIdx];

                for (var j = 0; j < geoItems.Count; j++)
                {
                    if (visited[j])
                    {
                        continue;
                    }

                    var candidate = geoItems[j];
                    var dist = HaversineKm(
                        (double)curr.Lat!.Value, (double)curr.Lng!.Value,
                        (double)candidate.Lat!.Value, (double)candidate.Lng!.Value);

                    if (dist <= radiusKm)
                    {
                        visited[j] = true;
                        queue.Enqueue(j);
                        memberIndices.Add(j);
                    }
                }
            }

            if (memberIndices.Count < 2)
            {
                continue;
            }

            var members = memberIndices
                .Select(idx => geoItems[idx])
                .OrderByDescending(m => m.Request.CreatedAt)
                .ToList();

            var centerLat = Math.Round(members.Average(m => m.Lat!.Value), 6);
            var centerLng = Math.Round(members.Average(m => m.Lng!.Value), 6);
            var totalPeople = members.Sum(m => m.Request.AffectedPeopleCount);
            var maxUrgency = members.Max(m => m.Request.UrgencyLevel);
            var primaryArea = members[0].Request.Area?.AreaName ?? "Khu vực SOS";

            var summaries = members.Select(m => new HotspotRequestSummaryDto(
                m.Request.RequestId,
                m.Request.RequestCode,
                m.Request.Area?.AreaName ?? primaryArea,
                m.Request.DisasterType,
                m.Request.AffectedPeopleCount,
                m.Request.UrgencyLevel,
                m.Request.Status,
                m.Request.CreatedAt,
                m.Request.IsPotentialDuplicate)).ToList();

            var suggestion = $"Gộp {members.Count} yêu cầu trong bán kính {radiusKm:0.#} km ({windowHours}h gần nhất, tổng {totalPeople} người) thành 1 chuyến điều phối/vận chuyển chung.";

            clusters.Add(new HotspotClusterDto(
                $"HS-{members[0].Request.RequestId}",
                primaryArea,
                centerLat,
                centerLng,
                members.Count,
                totalPeople,
                maxUrgency,
                radiusKm,
                summaries,
                suggestion));
        }

        return clusters
            .OrderByDescending(c => c.MaxUrgencyLevel)
            .ThenByDescending(c => c.RequestCount)
            .ToList();
    }

    private async Task<int> AddNotificationsAsync(
        IReadOnlyCollection<int> userIds,
        string type,
        string title,
        string message,
        string referenceType,
        int referenceId,
        DateTime now,
        int dedupeHours,
        CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return 0;
        }

        var safeTitle = title.Length > 200 ? title[..200] : title;
        var safeMessage = message.Length > 500 ? message[..500] : message;

        List<int> recentUserIds = [];
        if (dedupeHours > 0)
        {
            var cutoff = now.AddHours(-dedupeHours);
            recentUserIds = await _context.Notifications
                .AsNoTracking()
                .Where(n => n.NotificationType == type
                            && n.ReferenceType == referenceType
                            && n.ReferenceId == referenceId
                            && n.CreatedAt >= cutoff
                            && userIds.Contains(n.UserId))
                .Select(n => n.UserId)
                .ToListAsync(cancellationToken);
        }

        var targets = userIds.Except(recentUserIds).Distinct().ToList();
        if (targets.Count == 0)
        {
            return 0;
        }

        var notifications = targets.Select(uid => new Notification
        {
            UserId = uid,
            Title = safeTitle,
            Message = safeMessage,
            NotificationType = type,
            ReferenceType = referenceType,
            ReferenceId = referenceId,
            IsRead = false,
            CreatedAt = now
        }).ToList();

        _context.Notifications.AddRange(notifications);
        await _context.SaveChangesAsync(cancellationToken);

        foreach (var n in notifications)
        {
            try
            {
                await _hubContext.Clients.User(n.UserId.ToString())
                    .SendAsync("NotificationReceived", new
                    {
                        n.Title,
                        n.Message,
                        n.NotificationType
                    }, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "SignalR push skipped for user {UserId}", n.UserId);
            }
        }

        return notifications.Count;
    }

    private async Task<List<int>> GetActiveUserIdsByRolesAsync(string[] roleCodes, CancellationToken cancellationToken)
    {
        return await _context.UserRoles
            .AsNoTracking()
            .Where(ur => ur.User.IsActive && !ur.User.IsLocked && roleCodes.Contains(ur.Role.RoleCode))
            .Select(ur => ur.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    private async Task<int?> ResolveSystemActorIdAsync(int? preferredUserId, CancellationToken cancellationToken)
    {
        if (preferredUserId.HasValue)
        {
            var exists = await _context.Users.AsNoTracking().AnyAsync(u => u.UserId == preferredUserId.Value && u.IsActive, cancellationToken);
            if (exists)
            {
                return preferredUserId.Value;
            }
        }

        var adminOrOps = await _context.UserRoles
            .AsNoTracking()
            .Where(ur => ur.User.IsActive && !ur.User.IsLocked && WarehouseAndCoordinatorRoles.Contains(ur.Role.RoleCode))
            .OrderBy(ur => ur.Role.RoleCode == "ADMIN" ? 0 : 1)
            .Select(ur => (int?)ur.UserId)
            .FirstOrDefaultAsync(cancellationToken);

        if (adminOrOps.HasValue)
        {
            return adminOrOps.Value;
        }

        return await _context.Users
            .AsNoTracking()
            .Where(u => u.IsActive)
            .Select(u => (int?)u.UserId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private int GetSlaMinutes(byte urgencyLevel)
    {
        var configured = _configuration.GetValue<int?>($"Emergency:SlaMinutesByUrgency:{urgencyLevel}");
        if (configured.HasValue && configured.Value > 0)
        {
            return configured.Value;
        }

        return urgencyLevel switch
        {
            >= 4 => 15,
            3 => 30,
            2 => 120,
            _ => 360
        };
    }

    private double GetHotspotRadiusKm()
    {
        var val = _configuration.GetValue<double?>("Emergency:HotspotRadiusKm");
        return val.HasValue && val.Value > 0 ? val.Value : 2.0;
    }

    private int GetHotspotWindowHours()
    {
        var val = _configuration.GetValue<int?>("Emergency:HotspotWindowHours");
        return val.HasValue && val.Value > 0 ? val.Value : 2;
    }

    private static double ComputeDistanceKm(Warehouse a, Warehouse b)
    {
        if (!a.Latitude.HasValue || !a.Longitude.HasValue || !b.Latitude.HasValue || !b.Longitude.HasValue)
        {
            return 9999.0;
        }

        return HaversineKm((double)a.Latitude.Value, (double)a.Longitude.Value, (double)b.Latitude.Value, (double)b.Longitude.Value);
    }

    private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double EarthRadiusKm = 6371.0;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return EarthRadiusKm * c;
    }

    private static string BuildCode(string prefix, DateTime now, int maxLength = 50)
    {
        var suffix = $"{now:yyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var raw = $"{prefix}-{suffix}";
        return raw.Length <= maxLength ? raw : raw[..maxLength];
    }

    private static WarehouseTransferProposalDto ToProposalDto(WarehouseTransferProposal p) =>
        new(
            p.TransferId,
            p.TransferCode,
            p.FromWarehouseId,
            p.FromWarehouse.WarehouseCode,
            p.FromWarehouse.WarehouseName,
            p.ToWarehouseId,
            p.ToWarehouse.WarehouseCode,
            p.ToWarehouse.WarehouseName,
            p.SupplyItemId,
            p.SupplyItem.ItemCode,
            p.SupplyItem.ItemName,
            p.SupplyItem.Unit,
            p.Quantity,
            p.Reason,
            p.DistanceKm,
            p.Status,
            p.CreatedAt,
            p.ExecutedAt);
}
