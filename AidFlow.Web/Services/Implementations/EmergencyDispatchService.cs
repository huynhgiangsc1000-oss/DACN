using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AidFlow.Web.Data;
using AidFlow.Web.Hubs;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Services.Implementations;

public class EmergencyDispatchService : IEmergencyDispatchService
{
    private readonly AidFlowDbContext _context;
    private readonly IAiAdvisoryService _aiAdvisoryService;
    private readonly IAuditLogService _auditLogService;
    private readonly IHubContext<NotificationsHub> _hubContext;
    private readonly IConfiguration _configuration;
    private readonly IAutomationService _automationService;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IAllocationAutomationService _allocationAutomationService;

    public EmergencyDispatchService(
        AidFlowDbContext context,
        IAiAdvisoryService aiAdvisoryService,
        IAuditLogService auditLogService,
        IHubContext<NotificationsHub> hubContext,
        IConfiguration configuration,
        IAutomationService automationService,
        IHttpClientFactory httpClientFactory,
        IAllocationAutomationService allocationAutomationService)
    {
        _context = context;
        _aiAdvisoryService = aiAdvisoryService;
        _auditLogService = auditLogService;
        _hubContext = hubContext;
        _configuration = configuration;
        _automationService = automationService;
        _httpClientFactory = httpClientFactory;
        _allocationAutomationService = allocationAutomationService;
    }

    public async Task<EmergencyDispatchResponse> TriggerEmergencyAsync(
        EmergencyTriggerRequest input,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        var channel = input.Channel?.Trim().ToUpperInvariant() switch
        {
            "HOTLINE_CALL" => "HOTLINE_CALL",
            "HOTLINE_SMS" => "HOTLINE_SMS",
            _ => "APP_SOS"
        };

        var rawDisaster = input.DisasterType?.Trim() ?? string.Empty;
        var rawDescription = input.Description?.Trim() ?? string.Empty;
        var normDisasterInput = NormalizeText(rawDisaster);
        var isUnspecifiedInput = (string.IsNullOrWhiteSpace(rawDisaster) || normDisasterInput.Contains("chua ro"))
            && string.IsNullOrWhiteSpace(rawDescription);

        var contactName = string.IsNullOrWhiteSpace(input.ContactName)
            ? (channel == "APP_SOS" ? "Người dùng App SOS" : "Người gọi Hotline khẩn cấp")
            : Truncate(input.ContactName.Trim(), 150);

        var contactPhone = string.IsNullOrWhiteSpace(input.ContactPhone)
            ? "112"
            : Truncate(input.ContactPhone.Trim(), 20);

        var isPeopleCountUnknown = input.AffectedPeopleCount <= 0;
        var peopleCount = isPeopleCountUnknown ? 5 : Math.Clamp(input.AffectedPeopleCount, 1, 1_000_000);

        var description = isUnspecifiedInput
            ? "Tín hiệu SOS khẩn cấp 1 chạm (chưa có mô tả hiện trường) — đề nghị tổng đài gọi lại xác minh ngay."
            : string.IsNullOrWhiteSpace(rawDescription)
                ? $"Tín hiệu khẩn cấp tự động qua {channel} cần hỗ trợ ngay."
                : rawDescription;
        if (isPeopleCountUnknown)
        {
            description += " [Chưa rõ số người — tạm dự phòng tối thiểu 1 hộ (~5 người), cần gọi lại xác minh]";
        }
        var sanitizedDescription = Regex.Replace(description, @"[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}", "[email]");

        var disasterType = isUnspecifiedInput || normDisasterInput.Contains("chua ro")
            ? "SOS khẩn cấp (chưa rõ mô tả)"
            : string.IsNullOrWhiteSpace(rawDisaster)
                ? InferDisasterType(description)
                : Truncate(rawDisaster, 80);

        var autoMobilizeMinDanger = _configuration.GetValue<int?>("Emergency:AutoMobilizeSafetyReserveMinDanger") ?? 3;

        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var (requesterId, verifierId, coordinatorId) = await ResolveSystemActorsAsync(cancellationToken);
        var resolvedLoc = await ResolveLocationAsync(input.Latitude, input.Longitude, cancellationToken);
        var matchedArea = await _context.Areas
            .AsNoTracking()
            .FirstAsync(a => a.AreaId == resolvedLoc.AreaId, cancellationToken);
        var resolvedLat = input.Latitude ?? resolvedLoc.Latitude;
        var resolvedLng = input.Longitude ?? resolvedLoc.Longitude;
        var addressDetail = string.IsNullOrWhiteSpace(input.AddressDetail)
            ? Truncate(resolvedLoc.DisplayAddress, 300)
            : Truncate(input.AddressDetail.Trim(), 300);

        var minStockMap = await _context.SupplyItems
            .AsNoTracking()
            .ToDictionaryAsync(s => s.SupplyItemId, s => s.MinStockAlert, cancellationToken);

        var stockRows = await _context.VwAvailableInventoryByWarehouses
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var warehouseStocks = stockRows
            .GroupBy(v => new { v.SupplyItemId, v.ItemCode, v.ItemName, v.Unit })
            .Select(g => new AiStockSnapshotItem(
                g.Key.SupplyItemId,
                g.Key.ItemCode,
                g.Key.ItemName,
                g.Key.Unit,
                g.Sum(x => x.TotalAvailable ?? 0),
                g.Sum(x => x.TotalSafetyReserve ?? 0),
                minStockMap.GetValueOrDefault(g.Key.SupplyItemId, 0)))
            .ToList();

        var hotspotRadiusKm = _configuration.GetValue<double?>("Emergency:HotspotRadiusKm") ?? 2.0;
        var hotspotHours = _configuration.GetValue<int?>("Emergency:HotspotWindowHours") ?? 2;
        var hotspotCutoff = DateTime.UtcNow.AddHours(-hotspotHours);

        var recentOpenRequests = await _context.ReliefRequests
            .AsNoTracking()
            .Where(r => r.CreatedAt >= hotspotCutoff
                && r.Status != "COMPLETED"
                && r.Status != "CANCELLED"
                && r.Status != "REJECTED"
                && r.Latitude != null
                && r.Longitude != null)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new { r.RequestId, r.RequestCode, r.DisasterType, Lat = r.Latitude!.Value, Lng = r.Longitude!.Value })
            .ToListAsync(cancellationToken);

        var nearbyMatches = recentOpenRequests
            .Select(r => new
            {
                r.RequestId,
                r.RequestCode,
                r.DisasterType,
                DistKm = HaversineKm((double)resolvedLat, (double)resolvedLng, (double)r.Lat, (double)r.Lng)
            })
            .Where(x => x.DistKm <= hotspotRadiusKm)
            .OrderBy(x => x.DistKm)
            .ToList();

        var isPotentialDuplicate = nearbyMatches.Count > 0;
        var duplicateOfRequestId = nearbyMatches.FirstOrDefault()?.RequestId;
        string? hotspotWarning = nearbyMatches.Count > 0
            ? (isUnspecifiedInput
                ? $"Ca SOS 1 chạm chưa có mô tả nằm trong cụm điểm nóng GPS (gần nhất: {nearbyMatches[0].RequestCode} - {nearbyMatches[0].DisasterType}, cách {nearbyMatches[0].DistKm:0.##} km). Khả năng cao cùng sự cố — đề nghị gọi lại nạn nhân ({contactPhone}) xác minh ngay."
                : $"Phát hiện cụm điểm nóng GPS: có {nearbyMatches.Count} yêu cầu đang mở trong bán kính {hotspotRadiusKm:0.#} km (gần nhất: {nearbyMatches[0].RequestCode}, cách {nearbyMatches[0].DistKm:0.##} km). Có thể gộp chuyến điều phối.")
            : null;

        var aiResult = await _aiAdvisoryService.AnalyzeAsync(
            new AiAnalysisInput(
                "DANGER_EQUIPMENT",
                channel == "APP_SOS" ? "SOS-NEW" : "HTL-NEW",
                matchedArea.AreaName,
                disasterType,
                sanitizedDescription,
                peopleCount,
                3,
                isPotentialDuplicate,
                nearbyMatches.Count,
                Array.Empty<AiRequestedItemInfo>(),
                warehouseStocks),
            cancellationToken);

        var parsedAi = ParseAiJson(aiResult.ResultJson);
        var prefix = channel == "APP_SOS" ? "SOS" : "HTL";
        var requestCode = await GenerateUniqueRequestCodeAsync(prefix, cancellationToken);

        var request = new ReliefRequest
        {
            RequestCode = requestCode,
            RequesterId = requesterId,
            AreaId = matchedArea.AreaId,
            ContactName = contactName,
            ContactPhone = contactPhone,
            AddressDetail = addressDetail,
            Latitude = resolvedLat,
            Longitude = resolvedLng,
            DisasterType = disasterType,
            Description = $"[{channel}] {description}",
            AffectedPeopleCount = peopleCount,
            UrgencyLevel = (byte)parsedAi.DangerLevel,
            Status = "PENDING_VERIFICATION",
            IsPotentialDuplicate = isPotentialDuplicate,
            DuplicateOfRequestId = duplicateOfRequestId,
            CreatedAt = DateTime.UtcNow
        };

        var activeSupplyItems = await _context.SupplyItems
            .AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.SupplyItemId)
            .ToListAsync(cancellationToken);
        var activeById = activeSupplyItems.ToDictionary(s => s.SupplyItemId);

        var addedItemIds = new HashSet<int>();
        foreach (var eq in parsedAi.Equipment.Where(e => e.SupplyItemId.HasValue && e.RecommendedQty > 0))
        {
            if (activeById.ContainsKey(eq.SupplyItemId!.Value) && addedItemIds.Add(eq.SupplyItemId.Value))
            {
                request.ReliefRequestItems.Add(new ReliefRequestItem
                {
                    SupplyItemId = eq.SupplyItemId.Value,
                    RequestedQty = eq.RecommendedQty,
                    VerifiedQty = eq.RecommendedQty,
                    Note = Truncate($"AI đề xuất ({eq.Priority})", 255)
                });
            }
        }

        if (request.ReliefRequestItems.Count == 0)
        {
            foreach (var fallbackItem in activeSupplyItems.Take(2))
            {
                var qty = Math.Max(5, (int)Math.Ceiling(peopleCount / 4.0));
                request.ReliefRequestItems.Add(new ReliefRequestItem
                {
                    SupplyItemId = fallbackItem.SupplyItemId,
                    RequestedQty = qty,
                    VerifiedQty = qty,
                    Note = "Nhu yếu phẩm thiết yếu khẩn cấp"
                });
            }
        }

        _context.ReliefRequests.Add(request);
        await _context.SaveChangesAsync(cancellationToken);

        _context.AiAdvisoryLogs.Add(new AiAdvisoryLog
        {
            RequestId = request.RequestId,
            AdvisoryType = "DANGER_EQUIPMENT",
            InputPromptSummary = Truncate($"{channel}; {disasterType}; {peopleCount} người; {matchedArea.AreaName}", 1000),
            SuggestedResultJson = aiResult.ResultJson,
            ConfidenceScore = aiResult.ConfidenceScore,
            IsAcceptedByHuman = true,
            ReviewedBy = coordinatorId,
            ReviewedAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        });

        _context.RequestVerifications.Add(new RequestVerification
        {
            RequestId = request.RequestId,
            VerifierId = verifierId,
            VerificationResult = "VALID",
            SuggestedPriority = (byte)parsedAi.DangerLevel,
            Notes = Truncate($"[Tự động {channel}] Xác nhận từ GPS & AI mức {parsedAi.DangerLevel}/4 (điểm rủi ro {parsedAi.RiskScore}/100).", 500),
            VerifiedAt = DateTime.UtcNow
        });

        _context.RequestApprovals.Add(new RequestApproval
        {
            RequestId = request.RequestId,
            ApproverId = coordinatorId,
            Decision = "APPROVED",
            Reason = Truncate($"[Tự động phê duyệt khẩn cấp {channel}] Mức nguy hiểm {parsedAi.DangerLabel}.", 500),
            ApprovedAt = DateTime.UtcNow
        });

        // Định tuyến tới các kho gần nhất theo khoảng cách Haversine và giữ chỗ theo FEFO
        var warehousesWithCoords = await _context.Warehouses
            .AsNoTracking()
            .Include(w => w.Area)
            .Include(w => w.ManagerUser)
            .Where(w => w.IsActive)
            .ToListAsync(cancellationToken);

        var sortedWarehouses = warehousesWithCoords
            .Select(w =>
            {
                var wLat = w.Latitude ?? w.Area.Latitude ?? resolvedLat;
                var wLng = w.Longitude ?? w.Area.Longitude ?? resolvedLng;
                var dist = HaversineKm((double)resolvedLat, (double)resolvedLng, (double)wLat, (double)wLng);
                return new { Warehouse = w, Lat = wLat, Lng = wLng, DistanceKm = Math.Round(dist, 1) };
            })
            .OrderBy(x => x.DistanceKm)
            .ThenBy(x => x.Warehouse.WarehouseId)
            .ToList();

        var warehouseOrderMap = sortedWarehouses
            .Select((x, idx) => new { x.Warehouse.WarehouseId, Order = idx, Meta = x })
            .ToDictionary(x => x.WarehouseId);

        var today = DateOnly.FromDateTime(DateTime.Today);
        var supplyIdsNeeded = request.ReliefRequestItems.Select(i => i.SupplyItemId).Distinct().ToList();
        var candidateBatches = await _context.InventoryBatches
            .AsNoTracking()
            .Where(b => supplyIdsNeeded.Contains(b.SupplyItemId)
                && (b.ExpiryDate == null || b.ExpiryDate >= today))
            .Select(b => new { b.BatchId, b.WarehouseId, b.SupplyItemId, b.ExpiryDate })
            .ToListAsync(cancellationToken);

        var orderedBatchIds = candidateBatches
            .Where(b => warehouseOrderMap.ContainsKey(b.WarehouseId))
            .OrderBy(b => warehouseOrderMap[b.WarehouseId].Order)
            .ThenBy(b => b.ExpiryDate == null)
            .ThenBy(b => b.ExpiryDate)
            .ThenBy(b => b.BatchId)
            .Select(b => b.BatchId)
            .ToList();

        var lockedBatches = new List<InventoryBatch>(orderedBatchIds.Count);
        foreach (var batchId in orderedBatchIds)
        {
            var b = await _context.InventoryBatches
                .FromSqlInterpolated($"SELECT * FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK) WHERE BatchId = {batchId}")
                .SingleAsync(cancellationToken);
            lockedBatches.Add(b);
        }

        var canUseSafetyReserve = parsedAi.DangerLevel >= autoMobilizeMinDanger;
        var allocationEntries = new List<(InventoryBatch Batch, int SupplyItemId, int Qty, int FromSafety)>();
        var unfulfilled = new List<UnfulfilledItemDto>();

        foreach (var reqItem in request.ReliefRequestItems)
        {
            var remaining = reqItem.RequestedQty;
            var batchesForItem = lockedBatches.Where(b => b.SupplyItemId == reqItem.SupplyItemId).ToList();
            var allocatedPerBatch = new Dictionary<int, (InventoryBatch Batch, int Qty, int FromSafety)>();

            // Pass 1: Khả dụng bình thường từ kho gần nhất -> xa hơn (FEFO)
            foreach (var b in batchesForItem)
            {
                if (remaining == 0) break;
                var avail = Math.Max(0, b.OnHandQty - b.ReservedQty - b.DamagedQty - b.ExpiredQty - b.SafetyReserveQty);
                if (avail <= 0) continue;
                var take = Math.Min(remaining, avail);
                allocatedPerBatch[b.BatchId] = (b, take, 0);
                remaining -= take;
            }

            // Pass 2: Huy động dự trữ phòng thiếu nếu mức nguy hiểm cao/khẩn cấp
            if (remaining > 0 && canUseSafetyReserve)
            {
                foreach (var b in batchesForItem)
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

            foreach (var entry in allocatedPerBatch.Values)
            {
                allocationEntries.Add((entry.Batch, reqItem.SupplyItemId, entry.Qty, entry.FromSafety));
            }

            if (remaining > 0)
            {
                var itemMeta = activeById[reqItem.SupplyItemId];
                unfulfilled.Add(new UnfulfilledItemDto(
                    itemMeta.ItemName,
                    itemMeta.Unit,
                    reqItem.RequestedQty,
                    remaining,
                    "Kho hiện có không đủ số lượng yêu cầu"));
            }
        }

        string? allocationCode = null;
        if (allocationEntries.Count > 0)
        {
            var allocation = new AllocationPlan
            {
                AllocationCode = $"AL-SOS-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..38],
                RequestId = request.RequestId,
                CoordinatorId = coordinatorId,
                Status = "CONFIRMED",
                CreatedAt = DateTime.UtcNow,
                Note = Truncate($"Tự động phân bổ khẩn cấp ({channel}) - AI mức {parsedAi.DangerLevel}/4", 500)
            };

            foreach (var entry in allocationEntries)
            {
                if (entry.FromSafety > 0)
                {
                    var beforeSafety = entry.Batch.SafetyReserveQty;
                    entry.Batch.SafetyReserveQty -= entry.FromSafety;
                    _context.InventoryTransactions.Add(new InventoryTransaction
                    {
                        TransactionCode = $"SAF-SOS-{request.RequestId}-{Guid.NewGuid():N}"[..40],
                        BatchId = entry.Batch.BatchId,
                        TransactionType = "SAFETY_RESERVE",
                        Quantity = entry.FromSafety,
                        BeforeOnHand = entry.Batch.OnHandQty,
                        AfterOnHand = entry.Batch.OnHandQty,
                        ReferenceType = "ALLOCATION",
                        ReferenceId = request.RequestId,
                        PerformedBy = coordinatorId,
                        PerformedAt = DateTime.UtcNow,
                        Note = Truncate($"Huy động khẩn cấp dự trữ phòng thiếu ({beforeSafety} → {entry.Batch.SafetyReserveQty}) cho {request.RequestCode}", 500)
                    });
                }

                entry.Batch.ReservedQty += entry.Qty;
                entry.Batch.UpdatedAt = DateTime.UtcNow;
                allocation.AllocationItems.Add(new AllocationItem
                {
                    BatchId = entry.Batch.BatchId,
                    SupplyItemId = entry.SupplyItemId,
                    AllocatedQty = entry.Qty,
                    IssuedQty = 0
                });
            }

            _context.AllocationPlans.Add(allocation);
            request.Status = "ALLOCATED";
            request.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);
            allocationCode = allocation.AllocationCode;

            var idx = 0;
            foreach (var entry in allocationEntries)
            {
                idx++;
                _context.InventoryTransactions.Add(new InventoryTransaction
                {
                    TransactionCode = $"RES-SOS-{allocation.AllocationId}-{idx}-{Guid.NewGuid():N}"[..40],
                    BatchId = entry.Batch.BatchId,
                    TransactionType = "RESERVE",
                    Quantity = entry.Qty,
                    BeforeOnHand = entry.Batch.OnHandQty,
                    AfterOnHand = entry.Batch.OnHandQty,
                    ReferenceType = "ALLOCATION",
                    ReferenceId = allocation.AllocationId,
                    PerformedBy = coordinatorId,
                    PerformedAt = DateTime.UtcNow,
                    Note = Truncate($"Tự động giữ chỗ khẩn cấp {allocation.AllocationCode} ({request.RequestCode})", 500)
                });
            }

            await _context.SaveChangesAsync(cancellationToken);
            await _allocationAutomationService.EnsureIssueVouchersCreatedAsync(allocation.AllocationId, coordinatorId, cancellationToken);
        }
        else
        {
            request.Status = "APPROVED";
            request.UpdatedAt = DateTime.UtcNow;
        }

        // Gửi thông báo khẩn cấp cho Thủ kho, Điều phối, Admin
        var staffUserIds = await _context.UserRoles
            .AsNoTracking()
            .Where(ur => ur.Role.RoleCode == "WAREHOUSE"
                || ur.Role.RoleCode == "COORDINATOR"
                || ur.Role.RoleCode == "ADMIN")
            .Select(ur => ur.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var notifTitle = $"KHẨN CẤP {request.RequestCode} - Mức {parsedAi.DangerLevel}/4 ({parsedAi.DangerLabel})";
        var notifMsg = allocationCode is not null
            ? $"{disasterType} tại {matchedArea.AreaName} ({peopleCount} người). Đã tự động giữ chỗ {allocationCode} tại kho gần nhất."
            : $"{disasterType} tại {matchedArea.AreaName} ({peopleCount} người). Cần nhập/điều hàng gấp.";

        foreach (var uid in staffUserIds)
        {
            _context.Notifications.Add(new Notification
            {
                UserId = uid,
                Title = Truncate(notifTitle, 200),
                Message = Truncate(notifMsg, 500),
                NotificationType = "EMERGENCY_SOS",
                ReferenceType = "RELIEF_REQUEST",
                ReferenceId = request.RequestId,
                IsRead = false,
                CreatedAt = DateTime.UtcNow
            });
        }

        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            requesterId,
            "EMERGENCY_AUTO_DISPATCH",
            "ReliefRequests",
            request.RequestId.ToString(),
            newData: new
            {
                request.RequestCode,
                Channel = channel,
                parsedAi.DangerLevel,
                parsedAi.RiskScore,
                AllocationCode = allocationCode,
                DispatchedBatches = allocationEntries.Count
            },
            reason: Truncate($"Tự động tiếp nhận khẩn cấp ({channel}) & điều phối kho gần nhất", 500),
            ipAddress: ipAddress,
            cancellationToken: cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        foreach (var uid in staffUserIds)
        {
            try
            {
                await _hubContext.Clients.User(uid.ToString())
                    .SendAsync("NotificationReceived", new
                    {
                        Title = Truncate(notifTitle, 200),
                        Message = Truncate(notifMsg, 500),
                        NotificationType = "EMERGENCY_SOS"
                    }, cancellationToken);

                await _hubContext.Clients.User(uid.ToString())
                    .SendAsync("EmergencySosReceived", new
                    {
                        requestId = request.RequestId,
                        requestCode = request.RequestCode,
                        channel,
                        areaName = matchedArea.AreaName,
                        addressDetail,
                        latitude = resolvedLat,
                        longitude = resolvedLng,
                        disasterType,
                        contactName,
                        contactPhone,
                        affectedPeopleCount = peopleCount,
                        isPeopleCountUnknown,
                        dangerLevel = parsedAi.DangerLevel,
                        dangerLabel = parsedAi.DangerLabel,
                        riskScore = parsedAi.RiskScore,
                        status = request.Status,
                        allocationCode,
                        hotspotWarning,
                        createdAt = request.CreatedAt
                    }, cancellationToken);
            }
            catch
            {
                // SignalR failure must not fail the emergency REST API
            }
        }

        var dispatchedWarehouses = allocationEntries
            .GroupBy(e => e.Batch.WarehouseId)
            .Select(g =>
            {
                var meta = warehouseOrderMap[g.Key].Meta;
                var dirUrl = $"https://www.google.com/maps/dir/?api=1&origin={meta.Lat.ToString(CultureInfo.InvariantCulture)},{meta.Lng.ToString(CultureInfo.InvariantCulture)}&destination={resolvedLat.ToString(CultureInfo.InvariantCulture)},{resolvedLng.ToString(CultureInfo.InvariantCulture)}&travelmode=driving";
                return new DispatchedWarehouseDto(
                    meta.Warehouse.WarehouseId,
                    meta.Warehouse.WarehouseCode,
                    meta.Warehouse.WarehouseName,
                    meta.Warehouse.Address,
                    meta.Lat,
                    meta.Lng,
                    meta.DistanceKm,
                    dirUrl,
                    g.Select(x =>
                    {
                        var itemMeta = activeById[x.SupplyItemId];
                        return new AllocatedItemDto(
                            x.SupplyItemId,
                            itemMeta.ItemName,
                            itemMeta.Unit,
                            x.Batch.BatchCode,
                            x.Qty,
                            x.FromSafety);
                    }).ToList(),
                    meta.Warehouse.ManagerUser?.FullName,
                    meta.Warehouse.ManagerUser?.PhoneNumber);
            })
            .OrderBy(w => w.DistanceKm)
            .ToList();

        var autoTransfersCreated = 0;
        try
        {
            var scanResult = await _automationService.RunAutomationScanAsync(cancellationToken);
            autoTransfersCreated = scanResult.NewTransferProposalsCreated;
        }
        catch
        {
            // Post-commit automation scan must not fail emergency dispatch response
        }

        return new EmergencyDispatchResponse(
            request.RequestId,
            request.RequestCode,
            channel,
            request.Status,
            matchedArea.AreaName,
            resolvedLat,
            resolvedLng,
            parsedAi.DangerLevel,
            parsedAi.DangerLabel,
            parsedAi.RiskScore,
            parsedAi.Source,
            parsedAi.Suggestion,
            parsedAi.Rationale,
            parsedAi.SafetyReserveAdvice,
            allocationCode,
            request.CreatedAt,
            parsedAi.Equipment,
            dispatchedWarehouses,
            unfulfilled,
            hotspotWarning,
            autoTransfersCreated);
    }

    public async Task<List<NearbyWarehouseDto>> GetNearbyWarehousesAsync(
        decimal? lat,
        decimal? lng,
        CancellationToken cancellationToken = default)
    {
        var warehouses = await _context.Warehouses
            .AsNoTracking()
            .Include(w => w.Area)
            .Where(w => w.IsActive)
            .ToListAsync(cancellationToken);

        var invRows = await _context.VwAvailableInventoryByWarehouses
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var byWh = invRows.GroupBy(v => v.WarehouseId).ToDictionary(g => g.Key, g => g.ToList());

        return warehouses
            .Select(w =>
            {
                var wLat = w.Latitude ?? w.Area.Latitude ?? 16.054400m;
                var wLng = w.Longitude ?? w.Area.Longitude ?? 108.202200m;
                double? dist = lat.HasValue && lng.HasValue
                    ? Math.Round(HaversineKm((double)lat.Value, (double)lng.Value, (double)wLat, (double)wLng), 1)
                    : null;
                var rows = byWh.GetValueOrDefault(w.WarehouseId) ?? new List<VwAvailableInventoryByWarehouse>();
                var items = rows
                    .OrderBy(r => r.ItemName)
                    .Select(r => new WarehouseStockItemDto(
                        r.ItemCode,
                        r.ItemName,
                        r.Unit,
                        r.TotalAvailable ?? 0,
                        r.TotalSafetyReserve ?? 0))
                    .ToList();

                return new NearbyWarehouseDto(
                    w.WarehouseId,
                    w.WarehouseCode,
                    w.WarehouseName,
                    w.Area.AreaName,
                    w.Address,
                    wLat,
                    wLng,
                    dist,
                    items.Sum(i => i.AvailableQty),
                    items.Sum(i => i.SafetyReserveQty),
                    $"https://www.google.com/maps?q={wLat.ToString(CultureInfo.InvariantCulture)},{wLng.ToString(CultureInfo.InvariantCulture)}",
                    items);
            })
            .OrderBy(w => w.DistanceKm ?? double.MaxValue)
            .ThenBy(w => w.WarehouseName)
            .ToList();
    }

    public async Task<List<EmergencyRequestSummaryDto>> GetRecentRequestsAsync(
        int take = 20,
        CancellationToken cancellationToken = default)
    {
        return await _context.ReliefRequests
            .AsNoTracking()
            .Include(r => r.Area)
            .OrderByDescending(r => r.CreatedAt)
            .Take(Math.Clamp(take, 1, 100))
            .Select(r => new EmergencyRequestSummaryDto(
                r.RequestId,
                r.RequestCode,
                r.Area.AreaName,
                r.DisasterType,
                r.AffectedPeopleCount,
                r.UrgencyLevel,
                r.Status,
                r.Latitude,
                r.Longitude,
                r.CreatedAt,
                r.ContactPhone))
            .ToListAsync(cancellationToken);
    }

    public async Task<EmergencyDispatchResponse?> GetRequestDispatchDetailAsync(
        int requestId,
        CancellationToken cancellationToken = default)
    {
        var request = await _context.ReliefRequests
            .AsNoTracking()
            .Include(r => r.Area)
            .Include(r => r.AiAdvisoryLogs)
            .Include(r => r.AllocationPlans)
                .ThenInclude(a => a.AllocationItems)
                    .ThenInclude(ai => ai.Batch)
                        .ThenInclude(b => b.Warehouse)
                            .ThenInclude(w => w.Area)
            .Include(r => r.AllocationPlans)
                .ThenInclude(a => a.AllocationItems)
                    .ThenInclude(ai => ai.Batch)
                        .ThenInclude(b => b.Warehouse)
                            .ThenInclude(w => w.ManagerUser)
            .Include(r => r.AllocationPlans)
                .ThenInclude(a => a.AllocationItems)
                    .ThenInclude(ai => ai.SupplyItem)
            .SingleOrDefaultAsync(r => r.RequestId == requestId, cancellationToken);

        if (request is null)
        {
            return null;
        }

        var lat = request.Latitude ?? request.Area.Latitude ?? 16.054400m;
        var lng = request.Longitude ?? request.Area.Longitude ?? 108.202200m;

        var latestAi = request.AiAdvisoryLogs
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefault();

        var parsedAi = latestAi is not null
            ? ParseAiJson(latestAi.SuggestedResultJson)
            : new ParsedAi(request.UrgencyLevel, "Khẩn cấp", request.UrgencyLevel * 22, "AidFlow", request.Description, string.Empty, string.Empty, new List<AiEquipmentItemDto>());

        var activeAlloc = request.AllocationPlans
            .Where(a => a.Status != "CANCELLED")
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefault();

        var dispatchedWarehouses = activeAlloc is null
            ? new List<DispatchedWarehouseDto>()
            : activeAlloc.AllocationItems
                .GroupBy(i => i.Batch.WarehouseId)
                .Select(g =>
                {
                    var w = g.First().Batch.Warehouse;
                    var wLat = w.Latitude ?? w.Area.Latitude ?? lat;
                    var wLng = w.Longitude ?? w.Area.Longitude ?? lng;
                    var dist = Math.Round(HaversineKm((double)lat, (double)lng, (double)wLat, (double)wLng), 1);
                    return new DispatchedWarehouseDto(
                        w.WarehouseId,
                        w.WarehouseCode,
                        w.WarehouseName,
                        w.Address,
                        wLat,
                        wLng,
                        dist,
                        $"https://www.google.com/maps/dir/?api=1&origin={wLat.ToString(CultureInfo.InvariantCulture)},{wLng.ToString(CultureInfo.InvariantCulture)}&destination={lat.ToString(CultureInfo.InvariantCulture)},{lng.ToString(CultureInfo.InvariantCulture)}&travelmode=driving",
                        g.Select(x => new AllocatedItemDto(
                            x.SupplyItemId,
                            x.SupplyItem.ItemName,
                            x.SupplyItem.Unit,
                            x.Batch.BatchCode,
                            x.AllocatedQty,
                            0)).ToList(),
                        w.ManagerUser?.FullName,
                        w.ManagerUser?.PhoneNumber);
                })
                .OrderBy(w => w.DistanceKm)
                .ToList();

        var channel = request.RequestCode.StartsWith("HTL-", StringComparison.OrdinalIgnoreCase)
            ? "HOTLINE"
            : request.RequestCode.StartsWith("SOS-", StringComparison.OrdinalIgnoreCase)
                ? "APP_SOS"
                : "WEB";

        return new EmergencyDispatchResponse(
            request.RequestId,
            request.RequestCode,
            channel,
            request.Status,
            request.Area.AreaName,
            lat,
            lng,
            parsedAi.DangerLevel,
            parsedAi.DangerLabel,
            parsedAi.RiskScore,
            parsedAi.Source,
            parsedAi.Suggestion,
            parsedAi.Rationale,
            parsedAi.SafetyReserveAdvice,
            activeAlloc?.AllocationCode,
            request.CreatedAt,
            parsedAi.Equipment,
            dispatchedWarehouses,
            new List<UnfulfilledItemDto>(),
            request.IsPotentialDuplicate && request.DuplicateOfRequestId.HasValue
                ? $"Yêu cầu trùng cụm điểm nóng GPS với yêu cầu #{request.DuplicateOfRequestId.Value}."
                : null,
            0);
    }

    private async Task<(int RequesterId, int VerifierId, int CoordinatorId)> ResolveSystemActorsAsync(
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

        return (Pick("REQUESTER"), Pick("VERIFIER"), Pick("COORDINATOR"));
    }

    public async Task<ResolvedLocationDto> ResolveLocationAsync(
        decimal? lat,
        decimal? lng,
        CancellationToken cancellationToken = default)
    {
        var areas = await _context.Areas
            .AsNoTracking()
            .Where(a => a.IsActive)
            .ToListAsync(cancellationToken);

        var fallbackArea = areas.FirstOrDefault(a => a.AreaCode == "VN-DN") ?? areas.First();
        if (!lat.HasValue || !lng.HasValue)
        {
            var fLat = fallbackArea.Latitude ?? 16.054400m;
            var fLng = fallbackArea.Longitude ?? 108.202200m;
            return new ResolvedLocationDto(
                fallbackArea.AreaId,
                fallbackArea.AreaCode,
                fallbackArea.AreaName,
                fallbackArea.Province,
                $"{fallbackArea.AreaName} ({fLat:0.#####}, {fLng:0.#####})",
                fLat,
                fLng,
                "DefaultArea");
        }

        var (nominatimArea, nominatimAddress) = await TryReverseGeocodeAsync(lat.Value, lng.Value, areas, cancellationToken);
        if (nominatimArea != null)
        {
            var display = !string.IsNullOrWhiteSpace(nominatimAddress)
                ? nominatimAddress
                : $"{nominatimArea.AreaName} ({lat.Value:0.#####}, {lng.Value:0.#####})";
            return new ResolvedLocationDto(
                nominatimArea.AreaId,
                nominatimArea.AreaCode,
                nominatimArea.AreaName,
                nominatimArea.Province,
                display,
                lat.Value,
                lng.Value,
                "Nominatim");
        }

        var bboxArea = MatchMetroBoundingBox(lat.Value, lng.Value, areas);
        if (bboxArea != null)
        {
            var display = !string.IsNullOrWhiteSpace(nominatimAddress)
                ? $"{nominatimAddress} - {bboxArea.AreaName}"
                : $"{bboxArea.AreaName} ({lat.Value.ToString("0.#####", CultureInfo.InvariantCulture)}, {lng.Value.ToString("0.#####", CultureInfo.InvariantCulture)})";
            return new ResolvedLocationDto(
                bboxArea.AreaId,
                bboxArea.AreaCode,
                bboxArea.AreaName,
                bboxArea.Province,
                display,
                lat.Value,
                lng.Value,
                "MetroBoundingBox");
        }

        var centroidArea = MatchNearestCentroid(lat.Value, lng.Value, areas) ?? fallbackArea;
        var centroidDisplay = !string.IsNullOrWhiteSpace(nominatimAddress)
            ? nominatimAddress
            : $"{centroidArea.AreaName} ({lat.Value.ToString("0.#####", CultureInfo.InvariantCulture)}, {lng.Value.ToString("0.#####", CultureInfo.InvariantCulture)})";

        return new ResolvedLocationDto(
            centroidArea.AreaId,
            centroidArea.AreaCode,
            centroidArea.AreaName,
            centroidArea.Province,
            centroidDisplay,
            lat.Value,
            lng.Value,
            "CentroidHaversine");
    }

    private async Task<(Area? MatchedArea, string? DisplayAddress)> TryReverseGeocodeAsync(
        decimal lat,
        decimal lng,
        List<Area> areas,
        CancellationToken cancellationToken)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromMilliseconds(2500));

            var client = _httpClientFactory.CreateClient("Nominatim");
            var url = $"https://nominatim.openstreetmap.org/reverse?format=jsonv2&lat={lat.ToString(CultureInfo.InvariantCulture)}&lon={lng.ToString(CultureInfo.InvariantCulture)}&zoom=16&addressdetails=1&accept-language=vi";
            using var response = await client.GetAsync(url, cts.Token);
            if (!response.IsSuccessStatusCode)
            {
                return (null, null);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cts.Token);
            var root = doc.RootElement;

            string? displayAddress = null;
            var candidateTexts = new List<string>();

            if (root.TryGetProperty("address", out var addr) && addr.ValueKind == JsonValueKind.Object)
            {
                string? Pick(params string[] keys)
                {
                    foreach (var k in keys)
                    {
                        if (addr.TryGetProperty(k, out var el) && el.ValueKind == JsonValueKind.String)
                        {
                            var val = el.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(val)) return val;
                        }
                    }
                    return null;
                }

                var road = Pick("road", "pedestrian", "path");
                var ward = Pick("suburb", "quarter", "neighbourhood", "village");
                var district = Pick("city_district", "county", "town", "city");
                var province = Pick("state", "city");

                var parts = new[] { road, ward, district, province }
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (parts.Count > 0)
                {
                    displayAddress = Truncate(string.Join(", ", parts), 280);
                }

                if (!string.IsNullOrWhiteSpace(province)) candidateTexts.Add(province);
                if (!string.IsNullOrWhiteSpace(district)) candidateTexts.Add(district);
            }

            if (root.TryGetProperty("display_name", out var dn) && dn.ValueKind == JsonValueKind.String)
            {
                var full = dn.GetString();
                if (!string.IsNullOrWhiteSpace(full))
                {
                    candidateTexts.Add(full);
                    displayAddress ??= Truncate(full, 280);
                }
            }

            var joinedNorm = NormalizeText(string.Join(" | ", candidateTexts));
            if (string.IsNullOrWhiteSpace(joinedNorm))
            {
                return (null, displayAddress);
            }

            Area? FindCode(string code) => areas.FirstOrDefault(a => a.AreaCode == code);
            if (joinedNorm.Contains("ho chi minh") || joinedNorm.Contains("thu duc") || joinedNorm.Contains("sai gon"))
            {
                var hcm = FindCode("VN-HCM");
                if (hcm != null) return (hcm, displayAddress);
            }
            if (joinedNorm.Contains("ha noi"))
            {
                var hn = FindCode("VN-HN");
                if (hn != null) return (hn, displayAddress);
            }
            if (joinedNorm.Contains("da nang"))
            {
                var dnArea = FindCode("VN-DN");
                if (dnArea != null) return (dnArea, displayAddress);
            }
            if (joinedNorm.Contains("can tho"))
            {
                var ct = FindCode("VN-CT");
                if (ct != null) return (ct, displayAddress);
            }

            foreach (var area in areas)
            {
                var provNorm = NormalizeText(area.Province);
                var nameNorm = NormalizeText(area.AreaName);
                if ((!string.IsNullOrWhiteSpace(provNorm) && joinedNorm.Contains(provNorm, StringComparison.Ordinal))
                    || (!string.IsNullOrWhiteSpace(nameNorm) && joinedNorm.Contains(nameNorm, StringComparison.Ordinal)))
                {
                    return (area, displayAddress);
                }
            }

            return (null, displayAddress);
        }
        catch
        {
            return (null, null);
        }
    }

    private static Area? MatchMetroBoundingBox(decimal lat, decimal lng, List<Area> areas)
    {
        if (lat >= 10.35m && lat <= 11.16m && lng >= 106.36m && lng <= 106.82m)
            return areas.FirstOrDefault(a => a.AreaCode == "VN-HCM");
        if (lat >= 20.56m && lat <= 21.39m && lng >= 105.28m && lng <= 106.02m)
            return areas.FirstOrDefault(a => a.AreaCode == "VN-HN");
        if (lat >= 15.92m && lat <= 16.21m && lng >= 107.82m && lng <= 108.34m)
            return areas.FirstOrDefault(a => a.AreaCode == "VN-DN");
        if (lat >= 9.92m && lat <= 10.33m && lng >= 105.22m && lng <= 105.84m)
            return areas.FirstOrDefault(a => a.AreaCode == "VN-CT");
        return null;
    }

    private static Area? MatchNearestCentroid(decimal lat, decimal lng, List<Area> areas)
    {
        var withCoords = areas.Where(a => a.Latitude.HasValue && a.Longitude.HasValue).ToList();
        if (withCoords.Count == 0)
        {
            return null;
        }

        return withCoords
            .OrderBy(a => HaversineKm((double)lat, (double)lng, (double)a.Latitude!.Value, (double)a.Longitude!.Value))
            .First();
    }

    private async Task<Area> MatchAreaAsync(decimal? lat, decimal? lng, CancellationToken cancellationToken)
    {
        var areas = await _context.Areas
            .AsNoTracking()
            .Where(a => a.IsActive)
            .ToListAsync(cancellationToken);

        if (lat.HasValue && lng.HasValue)
        {
            var bbox = MatchMetroBoundingBox(lat.Value, lng.Value, areas);
            if (bbox != null) return bbox;
            var centroid = MatchNearestCentroid(lat.Value, lng.Value, areas);
            if (centroid != null) return centroid;
        }

        return areas.FirstOrDefault(a => a.AreaCode == "VN-DN") ?? areas.First();
    }

    private async Task<string> GenerateUniqueRequestCodeAsync(string prefix, CancellationToken cancellationToken)
    {
        var datePrefix = $"{prefix}-{DateTime.UtcNow:yyyyMMdd}-";
        for (var i = 0; i < 10; i++)
        {
            var candidate = $"{datePrefix}{Random.Shared.Next(1000, 9999)}";
            if (!await _context.ReliefRequests.AsNoTracking().AnyAsync(r => r.RequestCode == candidate, cancellationToken))
            {
                return candidate;
            }
        }

        return $"{prefix}-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    private sealed record ParsedAi(
        int DangerLevel,
        string DangerLabel,
        int RiskScore,
        string Source,
        string Suggestion,
        string Rationale,
        string SafetyReserveAdvice,
        List<AiEquipmentItemDto> Equipment);

    private static ParsedAi ParseAiJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var dangerLevel = root.TryGetProperty("dangerLevel", out var dl) && dl.TryGetInt32(out var dlv) ? Math.Clamp(dlv, 1, 4) : 3;
            var dangerLabel = root.TryGetProperty("dangerLabel", out var dlab) ? dlab.GetString() ?? "Cao" : "Cao";
            var riskScore = root.TryGetProperty("riskScore", out var rs) && rs.TryGetInt32(out var rsv) ? Math.Clamp(rsv, 0, 100) : dangerLevel * 22;
            var source = root.TryGetProperty("source", out var src) ? src.GetString() ?? "AidFlow AI Engine" : "AidFlow AI Engine";
            var suggestion = root.TryGetProperty("suggestion", out var sug) ? sug.GetString() ?? string.Empty : string.Empty;
            var rationale = root.TryGetProperty("rationale", out var rat) ? rat.GetString() ?? string.Empty : string.Empty;
            var reserveAdvice = root.TryGetProperty("safetyReserveAdvice", out var sa) ? sa.GetString() ?? string.Empty : string.Empty;

            var equipment = new List<AiEquipmentItemDto>();
            if (root.TryGetProperty("requiredEquipment", out var eqArr) && eqArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var eq in eqArr.EnumerateArray())
                {
                    int? supplyId = eq.TryGetProperty("supplyItemId", out var sid) && sid.ValueKind == JsonValueKind.Number && sid.TryGetInt32(out var sidVal)
                        ? sidVal
                        : null;
                    equipment.Add(new AiEquipmentItemDto(
                        supplyId,
                        eq.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                        eq.TryGetProperty("category", out var c) ? c.GetString() ?? "" : "",
                        eq.TryGetProperty("priority", out var p) ? p.GetString() ?? "" : "",
                        eq.TryGetProperty("recommendedQty", out var q) && q.TryGetInt32(out var qv) ? qv : 0,
                        eq.TryGetProperty("unit", out var u) ? u.GetString() ?? "" : "",
                        eq.TryGetProperty("inStockQty", out var i) && i.TryGetInt32(out var iv) ? iv : 0,
                        eq.TryGetProperty("safetyReserveQty", out var sr) && sr.TryGetInt32(out var srv) ? srv : 0,
                        eq.TryGetProperty("shortageQty", out var sh) && sh.TryGetInt32(out var shv) ? shv : 0,
                        eq.TryGetProperty("status", out var st) ? st.GetString() ?? "" : "",
                        eq.TryGetProperty("reason", out var re) ? re.GetString() ?? "" : ""));
                }
            }

            return new ParsedAi(dangerLevel, dangerLabel, riskScore, source, suggestion, rationale, reserveAdvice, equipment);
        }
        catch (JsonException)
        {
            return new ParsedAi(3, "Cao", 70, "AidFlow AI Engine", string.Empty, string.Empty, string.Empty, new List<AiEquipmentItemDto>());
        }
    }

    private static string InferDisasterType(string description)
    {
        var norm = NormalizeText(description);
        if (norm.Contains("sat lo") || norm.Contains("vui lap")) return "Sạt lở đất khẩn cấp";
        if (norm.Contains("chay") || norm.Contains("hoa hoan")) return "Hỏa hoạn khẩn cấp";
        if (norm.Contains("lu") || norm.Contains("ngap") || norm.Contains("bao")) return "Bão lũ ngập sâu";
        if (norm.Contains("y te") || norm.Contains("bi thuong") || norm.Contains("cap cuu")) return "Cứu hộ y tế khẩn cấp";
        return "Tình huống khẩn cấp";
    }

    public async Task<CallbackVerificationResult> ProcessCallbackUpdateAsync(
        CallbackVerificationInput input,
        int actorUserId,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var outcome = input.Outcome?.Trim().ToUpperInvariant() ?? string.Empty;
        if (outcome is not ("CONFIRMED" or "NO_ANSWER" or "FALSE_ALARM"))
        {
            return new CallbackVerificationResult(false, "Kết quả gọi lại không hợp lệ.");
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var request = await _context.ReliefRequests
            .AsSplitQuery()
            .Include(r => r.Area)
            .Include(r => r.ReliefRequestItems)
            .Include(r => r.AllocationPlans)
                .ThenInclude(a => a.AllocationItems)
            .Include(r => r.AllocationPlans)
                .ThenInclude(a => a.StockIssueVouchers)
                    .ThenInclude(v => v.StockIssueItems)
            .FirstOrDefaultAsync(r => r.RequestId == input.RequestId, cancellationToken);

        if (request is null)
        {
            return new CallbackVerificationResult(false, "Không tìm thấy yêu cầu cứu trợ.");
        }

        if (request.Status is "COMPLETED" or "CANCELLED" or "REJECTED")
        {
            return new CallbackVerificationResult(false, $"Yêu cầu {request.RequestCode} đang ở trạng thái {request.Status}, không thể cập nhật thêm.");
        }

        var rawNotes = string.IsNullOrWhiteSpace(input.Notes) ? string.Empty : input.Notes.Trim();

        if (outcome == "FALSE_ALARM")
        {
            var hasIssuedVoucher = request.AllocationPlans
                .Where(a => a.Status != "CANCELLED")
                .SelectMany(a => a.StockIssueVouchers)
                .Any(v => v.Status == "ISSUED");

            if (hasIssuedVoucher)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new CallbackVerificationResult(
                    false,
                    "Yêu cầu đã xuất kho thực tế, không thể hủy báo nhầm — vui lòng xử lý hoàn nhập tại mục Đối soát.");
            }

            var totalReleased = 0;
            foreach (var alloc in request.AllocationPlans.Where(a => a.Status != "CANCELLED"))
            {
                var unissuedVouchers = alloc.StockIssueVouchers.Where(v => v.Status != "ISSUED").ToList();
                foreach (var v in unissuedVouchers)
                {
                    if (v.StockIssueItems.Count > 0)
                    {
                        _context.StockIssueItems.RemoveRange(v.StockIssueItems);
                    }
                    _context.StockIssueVouchers.Remove(v);
                }

                var idx = 0;
                foreach (var item in alloc.AllocationItems)
                {
                    var releaseQty = Math.Max(0, item.AllocatedQty - item.IssuedQty);
                    if (releaseQty <= 0) continue;

                    var batch = await _context.InventoryBatches
                        .FromSqlInterpolated($"SELECT * FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK) WHERE BatchId = {item.BatchId}")
                        .SingleAsync(cancellationToken);

                    batch.ReservedQty = Math.Max(0, batch.ReservedQty - releaseQty);
                    batch.UpdatedAt = now;
                    totalReleased += releaseQty;
                    idx++;

                    _context.InventoryTransactions.Add(new InventoryTransaction
                    {
                        TransactionCode = $"REL-CB-{alloc.AllocationId}-{idx}-{Guid.NewGuid():N}"[..40],
                        BatchId = batch.BatchId,
                        TransactionType = "RELEASE_RESERVE",
                        Quantity = releaseQty,
                        BeforeOnHand = batch.OnHandQty,
                        AfterOnHand = batch.OnHandQty,
                        ReferenceType = "ALLOCATION",
                        ReferenceId = alloc.AllocationId,
                        PerformedBy = actorUserId,
                        PerformedAt = now,
                        Note = Truncate($"Hoàn trả giữ chỗ do báo nhầm/đã an toàn ({request.RequestCode})", 500)
                    });
                }

                alloc.Status = "CANCELLED";
            }

            request.Status = "CANCELLED";
            request.UpdatedAt = now;

            _context.RequestVerifications.Add(new RequestVerification
            {
                RequestId = request.RequestId,
                VerifierId = actorUserId,
                VerificationResult = "INVALID",
                SuggestedPriority = 1,
                Notes = Truncate($"[Gọi lại xác minh: Báo nhầm / Đã an toàn] {rawNotes}", 500),
                VerifiedAt = now
            });

            await _context.SaveChangesAsync(cancellationToken);

            await _auditLogService.LogAsync(
                actorUserId,
                "CALLBACK_CANCEL_FALSE_ALARM",
                "RELIEF_REQUEST",
                request.RequestId.ToString(),
                null,
                new { request.RequestCode, TotalReleased = totalReleased, Notes = rawNotes },
                $"Hủy yêu cầu {request.RequestCode} sau khi gọi lại xác minh báo nhầm/an toàn",
                ipAddress,
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            return new CallbackVerificationResult(
                true,
                $"Đã hủy yêu cầu {request.RequestCode} và hoàn trả {totalReleased} đơn vị hàng giữ chỗ về tồn kho khả dụng.");
        }

        if (outcome == "NO_ANSWER")
        {
            _context.RequestVerifications.Add(new RequestVerification
            {
                RequestId = request.RequestId,
                VerifierId = actorUserId,
                VerificationResult = "NEED_MORE_INFO",
                SuggestedPriority = request.UrgencyLevel,
                Notes = Truncate($"[Gọi lại xác minh: Không nghe máy / mất sóng — giữ nguyên gói sơ ứng tối thiểu đi cứu hộ theo GPS] {rawNotes}", 500),
                VerifiedAt = now
            });

            var warehouseUserIds = await _context.UserRoles
                .AsNoTracking()
                .Where(ur => ur.User.IsActive && !ur.User.IsLocked && ur.Role.RoleCode == "WAREHOUSE")
                .Select(ur => ur.UserId)
                .Distinct()
                .ToListAsync(cancellationToken);

            var pingTitle = $"Xuất gói sơ ứng khẩn #{request.RequestCode}";
            var pingMsg = $"Nạn nhân ({request.ContactPhone}) không nghe máy — giữ nguyên gói sơ ứng tối thiểu tiếp cận GPS {request.Area.AreaName}.";

            foreach (var uid in warehouseUserIds)
            {
                _context.Notifications.Add(new Notification
                {
                    UserId = uid,
                    Title = Truncate(pingTitle, 200),
                    Message = Truncate(pingMsg, 500),
                    NotificationType = "WAREHOUSE_PING",
                    ReferenceType = "RELIEF_REQUEST",
                    ReferenceId = request.RequestId,
                    IsRead = false,
                    CreatedAt = now
                });
            }

            await _context.SaveChangesAsync(cancellationToken);

            await _auditLogService.LogAsync(
                actorUserId,
                "CALLBACK_NO_ANSWER_DISPATCH",
                "RELIEF_REQUEST",
                request.RequestId.ToString(),
                null,
                new { request.RequestCode, request.ContactPhone, Notes = rawNotes },
                "Không nghe máy sau khi gọi lại — nhắc xuất gói sơ ứng theo GPS",
                ipAddress,
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            foreach (var uid in warehouseUserIds)
            {
                try
                {
                    await _hubContext.Clients.User(uid.ToString())
                        .SendAsync("NotificationReceived", new
                        {
                            Title = Truncate(pingTitle, 200),
                            Message = Truncate(pingMsg, 500),
                            NotificationType = "WAREHOUSE_PING"
                        }, cancellationToken);
                }
                catch
                {
                    // Ignore SignalR failure
                }
            }

            return new CallbackVerificationResult(
                true,
                $"Đã ghi nhận không liên lạc được và gửi lệnh nhắc xuất kho khẩn cho {request.RequestCode} theo tọa độ GPS.");
        }

        // CONFIRMED: cập nhật sự cố + số người -> chạy lại AI -> phân bổ bổ sung phần chênh lệch (delta)
        if (!string.IsNullOrWhiteSpace(input.DisasterType))
        {
            request.DisasterType = Truncate(input.DisasterType.Trim(), 80);
        }
        if (input.AffectedPeopleCount.HasValue && input.AffectedPeopleCount.Value > 0)
        {
            request.AffectedPeopleCount = Math.Clamp(input.AffectedPeopleCount.Value, 1, 1_000_000);
        }

        var callbackDesc = string.IsNullOrWhiteSpace(rawNotes)
            ? $"Xác minh qua điện thoại: {request.DisasterType}, khoảng {request.AffectedPeopleCount} người cần hỗ trợ."
            : rawNotes;

        request.Description = Truncate($"[XÁC MINH GỌI LẠI] {callbackDesc}", 1000);

        var minStockMap = await _context.SupplyItems
            .AsNoTracking()
            .ToDictionaryAsync(s => s.SupplyItemId, s => s.MinStockAlert, cancellationToken);

        var stockRows = await _context.VwAvailableInventoryByWarehouses
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var warehouseStocks = stockRows
            .GroupBy(v => new { v.SupplyItemId, v.ItemCode, v.ItemName, v.Unit })
            .Select(g => new AiStockSnapshotItem(
                g.Key.SupplyItemId,
                g.Key.ItemCode,
                g.Key.ItemName,
                g.Key.Unit,
                g.Sum(x => x.TotalAvailable ?? 0),
                g.Sum(x => x.TotalSafetyReserve ?? 0),
                minStockMap.GetValueOrDefault(g.Key.SupplyItemId, 0)))
            .ToList();

        var aiResult = await _aiAdvisoryService.AnalyzeAsync(
            new AiAnalysisInput(
                "DANGER_EQUIPMENT",
                request.RequestCode,
                request.Area.AreaName,
                request.DisasterType,
                callbackDesc,
                request.AffectedPeopleCount,
                request.UrgencyLevel,
                request.IsPotentialDuplicate,
                0,
                Array.Empty<AiRequestedItemInfo>(),
                warehouseStocks),
            cancellationToken);

        var parsedAi = ParseAiJson(aiResult.ResultJson);
        request.UrgencyLevel = (byte)parsedAi.DangerLevel;

        _context.AiAdvisoryLogs.Add(new AiAdvisoryLog
        {
            RequestId = request.RequestId,
            AdvisoryType = "DANGER_EQUIPMENT",
            InputPromptSummary = Truncate($"[CALLBACK] {request.DisasterType}; {request.AffectedPeopleCount} người; {request.Area.AreaName}", 1000),
            SuggestedResultJson = aiResult.ResultJson,
            ConfidenceScore = aiResult.ConfidenceScore,
            IsAcceptedByHuman = true,
            ReviewedBy = actorUserId,
            ReviewedAt = now,
            CreatedAt = now
        });

        _context.RequestVerifications.Add(new RequestVerification
        {
            RequestId = request.RequestId,
            VerifierId = actorUserId,
            VerificationResult = "VALID",
            SuggestedPriority = (byte)parsedAi.DangerLevel,
            Notes = Truncate($"[Gọi lại xác minh] {callbackDesc}", 500),
            VerifiedAt = now
        });

        var alreadyAllocatedByItem = request.AllocationPlans
            .Where(a => a.Status != "CANCELLED")
            .SelectMany(a => a.AllocationItems)
            .GroupBy(ai => ai.SupplyItemId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.AllocatedQty));

        var activeById = await _context.SupplyItems
            .AsNoTracking()
            .Where(s => s.IsActive)
            .ToDictionaryAsync(s => s.SupplyItemId, cancellationToken);

        var deltaNeededByItem = new Dictionary<int, int>();
        foreach (var eq in parsedAi.Equipment.Where(e => e.SupplyItemId.HasValue && e.RecommendedQty > 0))
        {
            var sid = eq.SupplyItemId!.Value;
            if (!activeById.ContainsKey(sid)) continue;

            var existingItem = request.ReliefRequestItems.FirstOrDefault(ri => ri.SupplyItemId == sid);
            if (existingItem is not null)
            {
                existingItem.RequestedQty = Math.Max(existingItem.RequestedQty, eq.RecommendedQty);
                existingItem.VerifiedQty = Math.Max(existingItem.VerifiedQty ?? 0, eq.RecommendedQty);
                existingItem.Note = Truncate($"Cập nhật sau gọi lại ({eq.Priority})", 255);
            }
            else
            {
                request.ReliefRequestItems.Add(new ReliefRequestItem
                {
                    SupplyItemId = sid,
                    RequestedQty = eq.RecommendedQty,
                    VerifiedQty = eq.RecommendedQty,
                    Note = Truncate($"Bổ sung sau gọi lại ({eq.Priority})", 255)
                });
            }

            var already = alreadyAllocatedByItem.GetValueOrDefault(sid, 0);
            var delta = Math.Max(0, eq.RecommendedQty - already);
            if (delta > 0)
            {
                deltaNeededByItem[sid] = delta;
            }
        }

        string? suppAllocationCode = null;
        var suppAllocatedUnits = 0;

        if (deltaNeededByItem.Count > 0)
        {
            var reqLat = request.Latitude ?? request.Area.Latitude ?? 16.054400m;
            var reqLng = request.Longitude ?? request.Area.Longitude ?? 108.202200m;
            var autoMobilizeMinDanger = _configuration.GetValue<int?>("Emergency:AutoMobilizeSafetyReserveMinDanger") ?? 3;
            var canUseSafetyReserve = parsedAi.DangerLevel >= autoMobilizeMinDanger;

            var warehousesWithCoords = await _context.Warehouses
                .AsNoTracking()
                .Include(w => w.Area)
                .Where(w => w.IsActive)
                .ToListAsync(cancellationToken);

            var warehouseOrder = warehousesWithCoords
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
            var neededIds = deltaNeededByItem.Keys.ToList();
            var candidateBatches = await _context.InventoryBatches
                .AsNoTracking()
                .Where(b => neededIds.Contains(b.SupplyItemId) && (b.ExpiryDate == null || b.ExpiryDate >= today))
                .Select(b => new { b.BatchId, b.WarehouseId, b.ExpiryDate })
                .ToListAsync(cancellationToken);

            var orderedBatchIds = candidateBatches
                .Where(b => warehouseOrder.ContainsKey(b.WarehouseId))
                .OrderBy(b => warehouseOrder[b.WarehouseId])
                .ThenBy(b => b.ExpiryDate == null)
                .ThenBy(b => b.ExpiryDate)
                .ThenBy(b => b.BatchId)
                .Select(b => b.BatchId)
                .ToList();

            var lockedBatches = new List<InventoryBatch>(orderedBatchIds.Count);
            foreach (var bid in orderedBatchIds)
            {
                var b = await _context.InventoryBatches
                    .FromSqlInterpolated($"SELECT * FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK) WHERE BatchId = {bid}")
                    .SingleAsync(cancellationToken);
                lockedBatches.Add(b);
            }

            var suppEntries = new List<(InventoryBatch Batch, int SupplyItemId, int Qty, int FromSafety)>();
            foreach (var (sid, neededQty) in deltaNeededByItem)
            {
                var remaining = neededQty;
                var batchesForItem = lockedBatches.Where(b => b.SupplyItemId == sid).ToList();
                var perBatch = new Dictionary<int, (InventoryBatch Batch, int Qty, int FromSafety)>();

                foreach (var b in batchesForItem)
                {
                    if (remaining == 0) break;
                    var avail = Math.Max(0, b.OnHandQty - b.ReservedQty - b.DamagedQty - b.ExpiredQty - b.SafetyReserveQty);
                    if (avail <= 0) continue;
                    var take = Math.Min(remaining, avail);
                    perBatch[b.BatchId] = (b, take, 0);
                    remaining -= take;
                }

                if (remaining > 0 && canUseSafetyReserve)
                {
                    foreach (var b in batchesForItem)
                    {
                        if (remaining == 0) break;
                        if (b.SafetyReserveQty <= 0) continue;
                        var takeSafety = Math.Min(remaining, b.SafetyReserveQty);
                        perBatch[b.BatchId] = perBatch.TryGetValue(b.BatchId, out var existing)
                            ? (b, existing.Qty + takeSafety, existing.FromSafety + takeSafety)
                            : (b, takeSafety, takeSafety);
                        remaining -= takeSafety;
                    }
                }

                foreach (var e in perBatch.Values)
                {
                    suppEntries.Add((e.Batch, sid, e.Qty, e.FromSafety));
                }
            }

            if (suppEntries.Count > 0)
            {
                var allocation = new AllocationPlan
                {
                    AllocationCode = $"AL-CB-{now:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..38],
                    RequestId = request.RequestId,
                    CoordinatorId = actorUserId,
                    Status = "CONFIRMED",
                    CreatedAt = now,
                    Note = Truncate($"Phân bổ bổ sung sau gọi lại xác minh ({request.DisasterType}, {request.AffectedPeopleCount} người)", 500)
                };

                foreach (var entry in suppEntries)
                {
                    if (entry.FromSafety > 0)
                    {
                        var beforeSafety = entry.Batch.SafetyReserveQty;
                        entry.Batch.SafetyReserveQty -= entry.FromSafety;
                        _context.InventoryTransactions.Add(new InventoryTransaction
                        {
                            TransactionCode = $"SAF-CB-{request.RequestId}-{Guid.NewGuid():N}"[..40],
                            BatchId = entry.Batch.BatchId,
                            TransactionType = "SAFETY_RESERVE",
                            Quantity = entry.FromSafety,
                            BeforeOnHand = entry.Batch.OnHandQty,
                            AfterOnHand = entry.Batch.OnHandQty,
                            ReferenceType = "ALLOCATION",
                            ReferenceId = request.RequestId,
                            PerformedBy = actorUserId,
                            PerformedAt = now,
                            Note = Truncate($"Huy động dự trữ bổ sung sau gọi lại ({beforeSafety} → {entry.Batch.SafetyReserveQty}) cho {request.RequestCode}", 500)
                        });
                    }

                    entry.Batch.ReservedQty += entry.Qty;
                    entry.Batch.UpdatedAt = now;
                    suppAllocatedUnits += entry.Qty;
                    allocation.AllocationItems.Add(new AllocationItem
                    {
                        BatchId = entry.Batch.BatchId,
                        SupplyItemId = entry.SupplyItemId,
                        AllocatedQty = entry.Qty,
                        IssuedQty = 0
                    });
                }

                _context.AllocationPlans.Add(allocation);
                await _context.SaveChangesAsync(cancellationToken);
                suppAllocationCode = allocation.AllocationCode;

                var idx = 0;
                foreach (var entry in suppEntries)
                {
                    idx++;
                    _context.InventoryTransactions.Add(new InventoryTransaction
                    {
                        TransactionCode = $"RES-CB-{allocation.AllocationId}-{idx}-{Guid.NewGuid():N}"[..40],
                        BatchId = entry.Batch.BatchId,
                        TransactionType = "RESERVE",
                        Quantity = entry.Qty,
                        BeforeOnHand = entry.Batch.OnHandQty,
                        AfterOnHand = entry.Batch.OnHandQty,
                        ReferenceType = "ALLOCATION",
                        ReferenceId = allocation.AllocationId,
                        PerformedBy = actorUserId,
                        PerformedAt = now,
                        Note = Truncate($"Giữ chỗ bổ sung sau gọi lại {allocation.AllocationCode} ({request.RequestCode})", 500)
                    });
                }

                await _context.SaveChangesAsync(cancellationToken);
                await _allocationAutomationService.EnsureIssueVouchersCreatedAsync(allocation.AllocationId, actorUserId, cancellationToken);
            }
        }

        if (request.Status is "APPROVED" or "PENDING_VERIFICATION" or "VERIFIED" or "NEED_MORE_INFO"
            && request.AllocationPlans.Any(a => a.Status != "CANCELLED"))
        {
            request.Status = "ALLOCATED";
        }
        request.UpdatedAt = now;

        var staffIds = await _context.UserRoles
            .AsNoTracking()
            .Where(ur => ur.User.IsActive && !ur.User.IsLocked
                && (ur.Role.RoleCode == "WAREHOUSE" || ur.Role.RoleCode == "COORDINATOR" || ur.Role.RoleCode == "ADMIN"))
            .Select(ur => ur.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var cbTitle = $"Cập nhật sau gọi lại #{request.RequestCode}";
        var cbMsg = suppAllocationCode is not null
            ? $"Đã xác minh {request.DisasterType} ({request.AffectedPeopleCount} người). Phân bổ bổ sung {suppAllocatedUnits} đơn vị ({suppAllocationCode})."
            : $"Đã xác minh {request.DisasterType} ({request.AffectedPeopleCount} người).";

        foreach (var uid in staffIds)
        {
            _context.Notifications.Add(new Notification
            {
                UserId = uid,
                Title = Truncate(cbTitle, 200),
                Message = Truncate(cbMsg, 500),
                NotificationType = "CALLBACK_UPDATE",
                ReferenceType = "RELIEF_REQUEST",
                ReferenceId = request.RequestId,
                IsRead = false,
                CreatedAt = now
            });
        }

        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            actorUserId,
            "CALLBACK_UPDATE_REDISPATCH",
            "RELIEF_REQUEST",
            request.RequestId.ToString(),
            null,
            new
            {
                request.RequestCode,
                request.DisasterType,
                request.AffectedPeopleCount,
                request.UrgencyLevel,
                SuppAllocationCode = suppAllocationCode,
                SuppAllocatedUnits = suppAllocatedUnits
            },
            $"Cập nhật kết quả gọi lại & AI phân bổ bổ sung cho {request.RequestCode}",
            ipAddress,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        foreach (var uid in staffIds)
        {
            try
            {
                await _hubContext.Clients.User(uid.ToString())
                    .SendAsync("NotificationReceived", new
                    {
                        Title = Truncate(cbTitle, 200),
                        Message = Truncate(cbMsg, 500),
                        NotificationType = "CALLBACK_UPDATE"
                    }, cancellationToken);
            }
            catch
            {
                // Ignore SignalR failure
            }
        }

        try
        {
            await _automationService.RunAutomationScanAsync(cancellationToken);
        }
        catch
        {
            // Post-commit scan failure must not fail callback response
        }

        var resultMsg = suppAllocationCode is not null
            ? $"Đã cập nhật {request.RequestCode} ({request.DisasterType}, {request.AffectedPeopleCount} người, Mức {parsedAi.DangerLevel}/4) và AI đã tự động giữ chỗ bổ sung {suppAllocatedUnits} đơn vị ({suppAllocationCode})."
            : $"Đã cập nhật {request.RequestCode} ({request.DisasterType}, {request.AffectedPeopleCount} người, Mức {parsedAi.DangerLevel}/4). Tồn đã giữ chỗ hiện tại đã đáp ứng đủ.";

        return new CallbackVerificationResult(true, resultMsg);
    }

    public async Task<CallbackVerificationResult> ProcessManualFieldAssessmentAsync(
        ManualFieldAssessmentInput input,
        int actorUserId,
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
            .Include(r => r.AllocationPlans)
            .FirstOrDefaultAsync(r => r.RequestId == input.RequestId, cancellationToken);

        if (request is null)
        {
            return new CallbackVerificationResult(false, "Không tìm thấy yêu cầu cứu trợ.");
        }

        if (request.Status is "COMPLETED" or "CANCELLED" or "REJECTED")
        {
            return new CallbackVerificationResult(false, $"Yêu cầu {request.RequestCode} đang ở trạng thái {request.Status}, không thể cập nhật thêm.");
        }

        var normalizedItems = (input.Items ?? new List<ManualSupplyAdditionItem>())
            .Where(i => i.SupplyItemId > 0 && i.Quantity > 0)
            .GroupBy(i => i.SupplyItemId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        request.UrgencyLevel = (byte)Math.Clamp((int)input.UrgencyLevel, 1, 4);
        if (!string.IsNullOrWhiteSpace(input.DisasterType))
        {
            request.DisasterType = Truncate(input.DisasterType.Trim(), 80);
        }
        if (input.AffectedPeopleCount.HasValue && input.AffectedPeopleCount.Value > 0)
        {
            request.AffectedPeopleCount = Math.Clamp(input.AffectedPeopleCount.Value, 1, 1_000_000);
        }

        var rawNotes = string.IsNullOrWhiteSpace(input.Notes) ? string.Empty : input.Notes.Trim();
        if (!string.IsNullOrWhiteSpace(rawNotes))
        {
            request.Description = Truncate($"[CHỐT THỰC ĐỊA] {rawNotes}", 1000);
        }
        request.UpdatedAt = now;

        var selectedIds = normalizedItems.Keys.ToList();
        var activeSupplyById = selectedIds.Count > 0
            ? await _context.SupplyItems
                .AsNoTracking()
                .Where(s => s.IsActive && selectedIds.Contains(s.SupplyItemId))
                .ToDictionaryAsync(s => s.SupplyItemId, cancellationToken)
            : new Dictionary<int, SupplyItem>();

        var validAddedItems = new Dictionary<int, int>();
        var addedLabels = new List<string>();
        foreach (var (sid, addQty) in normalizedItems)
        {
            if (!activeSupplyById.TryGetValue(sid, out var meta))
            {
                continue;
            }

            validAddedItems[sid] = addQty;
            addedLabels.Add($"{meta.ItemName}: +{addQty} {meta.Unit}");

            var existingItem = request.ReliefRequestItems.FirstOrDefault(ri => ri.SupplyItemId == sid);
            if (existingItem is not null)
            {
                existingItem.RequestedQty += addQty;
                existingItem.VerifiedQty = (existingItem.VerifiedQty ?? 0) + addQty;
                existingItem.Note = Truncate("Bổ sung thủ công từ hiện trường", 255);
            }
            else
            {
                request.ReliefRequestItems.Add(new ReliefRequestItem
                {
                    SupplyItemId = sid,
                    RequestedQty = addQty,
                    VerifiedQty = addQty,
                    Note = Truncate("Bổ sung thủ công từ hiện trường", 255)
                });
            }
        }

        var verSummary = addedLabels.Count > 0
            ? $"[Chốt thực địa Mức {request.UrgencyLevel}/4] Bổ sung: {string.Join(", ", addedLabels)}. {rawNotes}"
            : $"[Chốt thực địa Mức {request.UrgencyLevel}/4] {rawNotes}";

        _context.RequestVerifications.Add(new RequestVerification
        {
            RequestId = request.RequestId,
            VerifierId = actorUserId,
            VerificationResult = "VALID",
            SuggestedPriority = request.UrgencyLevel,
            Notes = Truncate(verSummary.Trim(), 500),
            VerifiedAt = now
        });

        string? manualAllocationCode = null;
        var manualAllocatedUnits = 0;
        var shortageMessages = new List<string>();
        var warehouseUserIds = new List<int>();
        string? pingTitle = null;
        string? pingMsg = null;

        if (input.AutoAllocateAndCreateVoucher && validAddedItems.Count > 0)
        {
            var reqLat = request.Latitude ?? request.Area.Latitude ?? 16.054400m;
            var reqLng = request.Longitude ?? request.Area.Longitude ?? 108.202200m;
            var autoMobilizeMinDanger = _configuration.GetValue<int?>("Emergency:AutoMobilizeSafetyReserveMinDanger") ?? 3;
            var canUseSafetyReserve = request.UrgencyLevel >= autoMobilizeMinDanger;

            var warehousesWithCoords = await _context.Warehouses
                .AsNoTracking()
                .Include(w => w.Area)
                .Where(w => w.IsActive)
                .ToListAsync(cancellationToken);

            var warehouseOrder = warehousesWithCoords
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
            var neededIds = validAddedItems.Keys.ToList();
            var candidateBatches = await _context.InventoryBatches
                .AsNoTracking()
                .Where(b => neededIds.Contains(b.SupplyItemId) && (b.ExpiryDate == null || b.ExpiryDate >= today))
                .Select(b => new { b.BatchId, b.WarehouseId, b.ExpiryDate })
                .ToListAsync(cancellationToken);

            var orderedBatchIds = candidateBatches
                .Where(b => warehouseOrder.ContainsKey(b.WarehouseId))
                .OrderBy(b => warehouseOrder[b.WarehouseId])
                .ThenBy(b => b.ExpiryDate == null)
                .ThenBy(b => b.ExpiryDate)
                .ThenBy(b => b.BatchId)
                .Select(b => b.BatchId)
                .ToList();

            var lockedBatches = new List<InventoryBatch>(orderedBatchIds.Count);
            foreach (var bid in orderedBatchIds)
            {
                var b = await _context.InventoryBatches
                    .FromSqlInterpolated($"SELECT * FROM dbo.InventoryBatches WITH (UPDLOCK, ROWLOCK) WHERE BatchId = {bid}")
                    .SingleAsync(cancellationToken);
                lockedBatches.Add(b);
            }

            var entries = new List<(InventoryBatch Batch, int SupplyItemId, int Qty, int FromSafety)>();
            foreach (var (sid, neededQty) in validAddedItems)
            {
                var remaining = neededQty;
                var batchesForItem = lockedBatches.Where(b => b.SupplyItemId == sid).ToList();
                var perBatch = new Dictionary<int, (InventoryBatch Batch, int Qty, int FromSafety)>();

                foreach (var b in batchesForItem)
                {
                    if (remaining == 0) break;
                    var avail = Math.Max(0, b.OnHandQty - b.ReservedQty - b.DamagedQty - b.ExpiredQty - b.SafetyReserveQty);
                    if (avail <= 0) continue;
                    var take = Math.Min(remaining, avail);
                    perBatch[b.BatchId] = (b, take, 0);
                    remaining -= take;
                }

                if (remaining > 0 && canUseSafetyReserve)
                {
                    foreach (var b in batchesForItem)
                    {
                        if (remaining == 0) break;
                        if (b.SafetyReserveQty <= 0) continue;
                        var takeSafety = Math.Min(remaining, b.SafetyReserveQty);
                        perBatch[b.BatchId] = perBatch.TryGetValue(b.BatchId, out var existing)
                            ? (b, existing.Qty + takeSafety, existing.FromSafety + takeSafety)
                            : (b, takeSafety, takeSafety);
                        remaining -= takeSafety;
                    }
                }

                foreach (var e in perBatch.Values)
                {
                    entries.Add((e.Batch, sid, e.Qty, e.FromSafety));
                }

                if (remaining > 0 && activeSupplyById.TryGetValue(sid, out var meta))
                {
                    shortageMessages.Add($"{meta.ItemName} (thiếu {remaining} {meta.Unit})");
                }
            }

            if (entries.Count > 0)
            {
                var allocation = new AllocationPlan
                {
                    AllocationCode = $"AL-MAN-{now:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..38],
                    RequestId = request.RequestId,
                    CoordinatorId = actorUserId,
                    Status = "CONFIRMED",
                    CreatedAt = now,
                    Note = Truncate($"Admin chốt thực địa (Mức {request.UrgencyLevel}/4) & bổ sung vật tư thủ công", 500)
                };

                foreach (var entry in entries)
                {
                    if (entry.FromSafety > 0)
                    {
                        var beforeSafety = entry.Batch.SafetyReserveQty;
                        entry.Batch.SafetyReserveQty -= entry.FromSafety;
                        _context.InventoryTransactions.Add(new InventoryTransaction
                        {
                            TransactionCode = $"SAF-MAN-{request.RequestId}-{Guid.NewGuid():N}"[..40],
                            BatchId = entry.Batch.BatchId,
                            TransactionType = "SAFETY_RESERVE",
                            Quantity = entry.FromSafety,
                            BeforeOnHand = entry.Batch.OnHandQty,
                            AfterOnHand = entry.Batch.OnHandQty,
                            ReferenceType = "ALLOCATION",
                            ReferenceId = request.RequestId,
                            PerformedBy = actorUserId,
                            PerformedAt = now,
                            Note = Truncate($"Huy động dự trữ bổ sung thủ công ({beforeSafety} → {entry.Batch.SafetyReserveQty}) cho {request.RequestCode}", 500)
                        });
                    }

                    entry.Batch.ReservedQty += entry.Qty;
                    entry.Batch.UpdatedAt = now;
                    manualAllocatedUnits += entry.Qty;
                    allocation.AllocationItems.Add(new AllocationItem
                    {
                        BatchId = entry.Batch.BatchId,
                        SupplyItemId = entry.SupplyItemId,
                        AllocatedQty = entry.Qty,
                        IssuedQty = 0
                    });
                }

                _context.AllocationPlans.Add(allocation);
                if (request.Status is "PENDING_VERIFICATION" or "NEED_MORE_INFO" or "VERIFIED" or "APPROVED")
                {
                    request.Status = "ALLOCATED";
                }

                await _context.SaveChangesAsync(cancellationToken);
                manualAllocationCode = allocation.AllocationCode;

                var idx = 0;
                foreach (var entry in entries)
                {
                    idx++;
                    _context.InventoryTransactions.Add(new InventoryTransaction
                    {
                        TransactionCode = $"RES-MAN-{allocation.AllocationId}-{idx}-{Guid.NewGuid():N}"[..40],
                        BatchId = entry.Batch.BatchId,
                        TransactionType = "RESERVE",
                        Quantity = entry.Qty,
                        BeforeOnHand = entry.Batch.OnHandQty,
                        AfterOnHand = entry.Batch.OnHandQty,
                        ReferenceType = "ALLOCATION",
                        ReferenceId = allocation.AllocationId,
                        PerformedBy = actorUserId,
                        PerformedAt = now,
                        Note = Truncate($"Giữ chỗ bổ sung thủ công {allocation.AllocationCode} ({request.RequestCode})", 500)
                    });
                }

                await _context.SaveChangesAsync(cancellationToken);
                await _allocationAutomationService.EnsureIssueVouchersCreatedAsync(allocation.AllocationId, actorUserId, cancellationToken);

                warehouseUserIds = await _context.UserRoles
                    .AsNoTracking()
                    .Where(ur => ur.User.IsActive && !ur.User.IsLocked && ur.Role.RoleCode == "WAREHOUSE")
                    .Select(ur => ur.UserId)
                    .Distinct()
                    .ToListAsync(cancellationToken);

                pingTitle = $"Xuất kho bổ sung thủ công #{request.RequestCode}";
                pingMsg = $"Admin chốt mức {request.UrgencyLevel}/4 và bổ sung {manualAllocatedUnits} đơn vị ({manualAllocationCode}). Vui lòng kiểm tra phiếu xuất kho.";

                foreach (var uid in warehouseUserIds)
                {
                    _context.Notifications.Add(new Notification
                    {
                        UserId = uid,
                        Title = Truncate(pingTitle, 200),
                        Message = Truncate(pingMsg, 500),
                        NotificationType = "WAREHOUSE_PING",
                        ReferenceType = "RELIEF_REQUEST",
                        ReferenceId = request.RequestId,
                        IsRead = false,
                        CreatedAt = now
                    });
                }
            }
        }

        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            actorUserId,
            "MANUAL_FIELD_ASSESSMENT",
            "RELIEF_REQUEST",
            request.RequestId.ToString(),
            null,
            new
            {
                request.RequestCode,
                request.UrgencyLevel,
                request.DisasterType,
                request.AffectedPeopleCount,
                AddedItems = addedLabels,
                ManualAllocationCode = manualAllocationCode,
                ManualAllocatedUnits = manualAllocatedUnits,
                Shortages = shortageMessages
            },
            $"Chốt mức nguy hiểm {request.UrgencyLevel}/4 & bổ sung vật tư thủ công cho {request.RequestCode}",
            ipAddress,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        if (pingTitle is not null && pingMsg is not null)
        {
            foreach (var uid in warehouseUserIds)
            {
                try
                {
                    await _hubContext.Clients.User(uid.ToString())
                        .SendAsync("NotificationReceived", new
                        {
                            Title = Truncate(pingTitle, 200),
                            Message = Truncate(pingMsg, 500),
                            NotificationType = "WAREHOUSE_PING"
                        }, cancellationToken);
                }
                catch
                {
                    // Ignore SignalR failure
                }
            }
        }

        var summaryParts = new List<string>
        {
            $"Đã chốt đánh giá thực địa {request.RequestCode}: Mức nguy hiểm {request.UrgencyLevel}/4 ({request.DisasterType}, {request.AffectedPeopleCount} người)."
        };

        if (manualAllocationCode is not null)
        {
            summaryParts.Add($"Đã giữ chỗ bổ sung {manualAllocatedUnits} đơn vị ({manualAllocationCode}) và lập sẵn phiếu xuất kho.");
        }
        else if (validAddedItems.Count > 0 && input.AutoAllocateAndCreateVoucher)
        {
            summaryParts.Add("Đã thêm mặt hàng vào yêu cầu nhưng hiện các kho không đủ tồn khả dụng để giữ chỗ thêm.");
        }
        else if (validAddedItems.Count > 0)
        {
            summaryParts.Add($"Đã ghi nhận thêm {addedLabels.Count} loại vật tư vào yêu cầu (chưa giữ chỗ kho).");
        }

        if (shortageMessages.Count > 0)
        {
            summaryParts.Add($"Cảnh báo thiếu tồn: {string.Join(", ", shortageMessages)}.");
        }

        return new CallbackVerificationResult(true, string.Join(" ", summaryParts));
    }

    private static string NormalizeText(string input)
    {
        var normalized = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(ch == 'đ' ? 'd' : ch == 'Đ' ? 'd' : char.ToLowerInvariant(ch));
            }
        }
        return sb.ToString();
    }

    private static string Truncate(string value, int maxLength)
        => value.Length <= maxLength ? value : value[..maxLength];

    private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6371.0;
        var dLat = (lat2 - lat1) * Math.PI / 180.0;
        var dLon = (lon2 - lon1) * Math.PI / 180.0;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
            + Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0)
            * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return r * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
}
