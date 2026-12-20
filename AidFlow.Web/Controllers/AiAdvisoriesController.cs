using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using AidFlow.Web.Data;
using AidFlow.Web.Helpers;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Controllers;

[Authorize(Roles = "VERIFIER,COORDINATOR,ADMIN")]
public class AiAdvisoriesController : Controller
{
    private static readonly HashSet<string> AllowedTypes = new(StringComparer.Ordinal)
    {
        "DANGER_EQUIPMENT", "CLASSIFY", "SUMMARIZE", "PRIORITY", "ALLOCATION", "DUPLICATE_CHECK"
    };

    private readonly AidFlowDbContext _context;
    private readonly IAiAdvisoryService _aiAdvisoryService;
    private readonly IAuditLogService _auditLogService;

    public AiAdvisoriesController(
        AidFlowDbContext context,
        IAiAdvisoryService aiAdvisoryService,
        IAuditLogService auditLogService)
    {
        _context = context;
        _aiAdvisoryService = aiAdvisoryService;
        _auditLogService = auditLogService;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Suggest(int requestId, string advisoryType, CancellationToken cancellationToken)
    {
        if (!AllowedTypes.Contains(advisoryType))
        {
            return BadRequest();
        }

        var request = await _context.ReliefRequests
            .AsNoTracking()
            .Include(r => r.Area)
            .Include(r => r.ReliefRequestItems)
                .ThenInclude(i => i.SupplyItem)
            .SingleOrDefaultAsync(r => r.RequestId == requestId, cancellationToken);
        if (request is null)
        {
            return NotFound();
        }

        var sanitizedDescription = Regex.Replace(request.Description, @"[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}", "[email]");
        sanitizedDescription = Regex.Replace(sanitizedDescription, @"(?<!\d)(?:\+?84|0)\d[\d .-]{7,12}(?!\d)", "[phone]");
        if (sanitizedDescription.Length > 4_000)
        {
            sanitizedDescription = sanitizedDescription[..4_000];
        }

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

        var recentCutoff = DateTime.UtcNow.AddDays(-7);
        var similarRecentCount = await _context.ReliefRequests
            .AsNoTracking()
            .CountAsync(r => r.RequestId != request.RequestId
                && r.CreatedAt >= recentCutoff
                && r.Status != "REJECTED"
                && r.Status != "CANCELLED"
                && (r.AreaId == request.AreaId || r.ContactPhone == request.ContactPhone),
                cancellationToken);

        var requestedItems = request.ReliefRequestItems
            .Select(i => new AiRequestedItemInfo(i.SupplyItem.ItemName, i.SupplyItem.Unit, i.RequestedQty, i.VerifiedQty))
            .ToList();

        var analysisInput = new AiAnalysisInput(
            advisoryType,
            request.RequestCode,
            request.Area.AreaName,
            request.DisasterType,
            sanitizedDescription,
            request.AffectedPeopleCount,
            request.UrgencyLevel,
            request.IsPotentialDuplicate,
            similarRecentCount,
            requestedItems,
            warehouseStocks);

        var result = await _aiAdvisoryService.AnalyzeAsync(analysisInput, cancellationToken);

        var log = new AiAdvisoryLog
        {
            RequestId = requestId,
            AdvisoryType = advisoryType,
            InputPromptSummary = $"{request.DisasterType}; {request.RequestCode}; {request.AffectedPeopleCount} người; loại {advisoryType}",
            SuggestedResultJson = result.ResultJson,
            ConfidenceScore = result.ConfidenceScore,
            CreatedAt = DateTime.UtcNow
        };
        _context.AiAdvisoryLogs.Add(log);
        await _context.SaveChangesAsync(cancellationToken);

        TempData["SuccessMessage"] = "Đã hoàn tất phân tích AI. Gợi ý chỉ mang tính tham khảo, quyết định thuộc về người có thẩm quyền (QĐ13).";
        return RedirectToAction("Details", "ReliefRequests", new { id = requestId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Review(long id, bool accepted, CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        var log = await _context.AiAdvisoryLogs.SingleOrDefaultAsync(l => l.AiLogId == id, cancellationToken);
        if (log is null)
        {
            return NotFound();
        }
        if (log.IsAcceptedByHuman.HasValue)
        {
            await transaction.RollbackAsync(cancellationToken);
            TempData["ErrorMessage"] = "Gợi ý này đã được ghi nhận quyết định của người dùng.";
            return RedirectToAction("Details", "ReliefRequests", new { id = log.RequestId });
        }

        var appliedUrgency = false;
        byte? oldUrgency = null;
        byte? newUrgency = null;
        var addedEquipmentCount = 0;
        var outOfCatalogCount = 0;
        var addedItemNames = new List<string>();

        if (accepted && log.AdvisoryType is "PRIORITY" or "DANGER_EQUIPMENT" && log.RequestId.HasValue)
        {
            var priority = TryReadSuggestedPriority(log.SuggestedResultJson);
            var request = await _context.ReliefRequests
                .Include(r => r.ReliefRequestItems)
                .SingleAsync(r => r.RequestId == log.RequestId.Value, cancellationToken);

            var canEditRequest = request.Status is "PENDING_VERIFICATION" or "NEED_MORE_INFO" or "VERIFIED";

            if (priority.HasValue)
            {
                if (canEditRequest)
                {
                    oldUrgency = request.UrgencyLevel;
                    request.UrgencyLevel = (byte)priority.Value;
                    newUrgency = request.UrgencyLevel;
                    request.UpdatedAt = DateTime.UtcNow;
                    appliedUrgency = true;
                }
                else if (log.AdvisoryType == "PRIORITY")
                {
                    await transaction.RollbackAsync(cancellationToken);
                    TempData["ErrorMessage"] = "Không thể áp dụng mức ưu tiên sau khi yêu cầu đã được phê duyệt hoặc phân bổ.";
                    return RedirectToAction("Details", "ReliefRequests", new { id = log.RequestId });
                }
            }
            else if (log.AdvisoryType == "PRIORITY")
            {
                await transaction.RollbackAsync(cancellationToken);
                TempData["ErrorMessage"] = "Gợi ý không có mức ưu tiên hợp lệ để áp dụng.";
                return RedirectToAction("Details", "ReliefRequests", new { id = log.RequestId });
            }

            if (log.AdvisoryType == "DANGER_EQUIPMENT" && canEditRequest)
            {
                (addedEquipmentCount, outOfCatalogCount, addedItemNames) =
                    await TryAddSuggestedEquipmentAsync(request, log, cancellationToken);
                if (addedEquipmentCount > 0)
                {
                    request.UpdatedAt = DateTime.UtcNow;
                }
            }
        }

        log.IsAcceptedByHuman = accepted;
        log.ReviewedBy = User.GetUserId();
        log.ReviewedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);

        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        await _auditLogService.LogAsync(
            User.GetUserId(), accepted ? "ACCEPT_AI_ADVICE" : "REJECT_AI_ADVICE",
            "AiAdvisoryLogs", log.AiLogId.ToString(),
            newData: new { log.IsAcceptedByHuman, log.ReviewedAt },
            ipAddress: ipAddress,
            cancellationToken: cancellationToken);

        if (appliedUrgency && log.RequestId.HasValue)
        {
            await _auditLogService.LogAsync(
                User.GetUserId(), "APPLY_AI_PRIORITY", "ReliefRequests", log.RequestId.Value.ToString(),
                oldData: new { UrgencyLevel = oldUrgency },
                newData: new { UrgencyLevel = newUrgency },
                reason: $"Áp dụng gợi ý AI #{log.AiLogId}",
                ipAddress: ipAddress,
                cancellationToken: cancellationToken);
        }

        if (addedEquipmentCount > 0 && log.RequestId.HasValue)
        {
            await _auditLogService.LogAsync(
                User.GetUserId(), "APPLY_AI_EQUIPMENT", "ReliefRequests", log.RequestId.Value.ToString(),
                newData: new { AddedItems = addedItemNames },
                reason: $"Bổ sung {addedEquipmentCount} mặt hàng từ gợi ý AI #{log.AiLogId}",
                ipAddress: ipAddress,
                cancellationToken: cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        if (!accepted)
        {
            TempData["SuccessMessage"] = "Đã ghi nhận bỏ qua gợi ý.";
        }
        else if (appliedUrgency || addedEquipmentCount > 0)
        {
            var parts = new List<string>();
            if (appliedUrgency)
            {
                parts.Add($"cập nhật mức ưu tiên ({newUrgency}/4)");
            }
            if (addedEquipmentCount > 0)
            {
                parts.Add($"bổ sung {addedEquipmentCount} mặt hàng vào danh sách đề xuất ({string.Join(", ", addedItemNames)})");
            }
            var msg = "Đã áp dụng gợi ý AI: " + string.Join(" và ", parts) + ".";
            if (outOfCatalogCount > 0)
            {
                msg += $" ({outOfCatalogCount} thiết bị chuyên dụng ngoài Danh mục hàng cần tạo trong Danh mục hàng nếu muốn xuất kho.)";
            }
            TempData["SuccessMessage"] = msg;
        }
        else
        {
            TempData["SuccessMessage"] = "Đã ghi nhận áp dụng gợi ý.";
        }

        if (accepted && log.AdvisoryType == "ALLOCATION" && log.RequestId.HasValue
            && await _context.ReliefRequests.AnyAsync(
                r => r.RequestId == log.RequestId.Value && (r.Status == "APPROVED" || r.Status == "ALLOCATED"),
                cancellationToken))
        {
            return RedirectToAction("Create", "Allocations", new { requestId = log.RequestId });
        }
        return RedirectToAction("Details", "ReliefRequests", new { id = log.RequestId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApplyEquipment(long id, CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);

        var log = await _context.AiAdvisoryLogs.SingleOrDefaultAsync(l => l.AiLogId == id, cancellationToken);
        if (log is null || log.AdvisoryType != "DANGER_EQUIPMENT" || !log.RequestId.HasValue)
        {
            return NotFound();
        }

        var request = await _context.ReliefRequests
            .Include(r => r.ReliefRequestItems)
            .SingleAsync(r => r.RequestId == log.RequestId.Value, cancellationToken);

        if (request.Status is not ("PENDING_VERIFICATION" or "NEED_MORE_INFO" or "VERIFIED"))
        {
            await transaction.RollbackAsync(cancellationToken);
            TempData["ErrorMessage"] = "Chỉ có thể bổ sung mặt hàng khi yêu cầu chưa được phê duyệt hoặc phân bổ.";
            return RedirectToAction("Details", "ReliefRequests", new { id = log.RequestId });
        }

        var (addedCount, outOfCatalogCount, addedNames) =
            await TryAddSuggestedEquipmentAsync(request, log, cancellationToken);

        if (addedCount > 0)
        {
            request.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);
            await _auditLogService.LogAsync(
                User.GetUserId(), "APPLY_AI_EQUIPMENT", "ReliefRequests", request.RequestId.ToString(),
                newData: new { AddedItems = addedNames },
                reason: $"Bổ sung {addedCount} mặt hàng từ phân tích AI #{log.AiLogId}",
                ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken: cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            var msg = $"Đã bổ sung {addedCount} mặt hàng vào danh sách đề xuất ({string.Join(", ", addedNames)}).";
            if (outOfCatalogCount > 0)
            {
                msg += $" Còn {outOfCatalogCount} thiết bị chuyên dụng ngoài Danh mục hàng chưa tự thêm được.";
            }
            TempData["SuccessMessage"] = msg;
        }
        else
        {
            await transaction.RollbackAsync(cancellationToken);
            TempData["SuccessMessage"] = outOfCatalogCount > 0
                ? $"Các mặt hàng trong Danh mục hàng đã có sẵn trên yêu cầu. Còn {outOfCatalogCount} thiết bị chuyên dụng nằm ngoài Danh mục hàng (hãy thêm vào Danh mục hàng nếu muốn xuất kho)."
                : "Tất cả mặt hàng gợi ý đã có sẵn trong danh sách mặt hàng đề xuất.";
        }

        return RedirectToAction("Details", "ReliefRequests", new { id = log.RequestId });
    }

    private async Task<(int AddedCount, int OutOfCatalogCount, List<string> AddedNames)> TryAddSuggestedEquipmentAsync(
        ReliefRequest request,
        AiAdvisoryLog log,
        CancellationToken cancellationToken)
    {
        var addedCount = 0;
        var outOfCatalogCount = 0;
        var addedNames = new List<string>();

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(log.SuggestedResultJson);
        }
        catch (JsonException)
        {
            return (0, 0, addedNames);
        }

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("requiredEquipment", out var eqArray)
                || eqArray.ValueKind != JsonValueKind.Array)
            {
                return (0, 0, addedNames);
            }

            var activeItems = await _context.SupplyItems
                .AsNoTracking()
                .Where(s => s.IsActive)
                .Select(s => new { s.SupplyItemId, s.ItemName })
                .ToListAsync(cancellationToken);

            var byId = activeItems.ToDictionary(s => s.SupplyItemId);
            var byName = activeItems.ToDictionary(s => s.ItemName.Trim(), StringComparer.OrdinalIgnoreCase);
            var existingIds = request.ReliefRequestItems.Select(i => i.SupplyItemId).ToHashSet();

            foreach (var eq in eqArray.EnumerateArray())
            {
                var qty = eq.TryGetProperty("recommendedQty", out var qProp) && qProp.TryGetInt32(out var qVal) ? qVal : 0;
                if (qty <= 0)
                {
                    continue;
                }

                int? resolvedId = null;
                string? resolvedName = null;

                if (eq.TryGetProperty("supplyItemId", out var idProp)
                    && idProp.ValueKind == JsonValueKind.Number
                    && idProp.TryGetInt32(out var idVal)
                    && byId.TryGetValue(idVal, out var foundById))
                {
                    resolvedId = foundById.SupplyItemId;
                    resolvedName = foundById.ItemName;
                }
                else if (eq.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
                {
                    var name = nameProp.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(name) && byName.TryGetValue(name, out var foundByName))
                    {
                        resolvedId = foundByName.SupplyItemId;
                        resolvedName = foundByName.ItemName;
                    }
                }

                if (!resolvedId.HasValue || resolvedName is null)
                {
                    outOfCatalogCount++;
                    continue;
                }

                if (!existingIds.Add(resolvedId.Value))
                {
                    continue;
                }

                request.ReliefRequestItems.Add(new ReliefRequestItem
                {
                    RequestId = request.RequestId,
                    SupplyItemId = resolvedId.Value,
                    RequestedQty = qty,
                    Note = $"Bổ sung từ gợi ý AI #{log.AiLogId}"
                });
                addedCount++;
                addedNames.Add($"{resolvedName} ({qty})");
            }
        }

        return (addedCount, outOfCatalogCount, addedNames);
    }

    private static int? TryReadSuggestedPriority(string resultJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(resultJson);
            var root = doc.RootElement;

            if (TryExtractLevel(root, out var directLevel))
            {
                return directLevel;
            }

            if (root.TryGetProperty("suggestion", out var suggestionElement)
                && suggestionElement.ValueKind == JsonValueKind.String)
            {
                using var nested = JsonDocument.Parse(suggestionElement.GetString()!);
                if (TryExtractLevel(nested.RootElement, out var nestedLevel))
                {
                    return nestedLevel;
                }
            }

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryExtractLevel(JsonElement element, out int level)
    {
        level = 0;
        if ((element.TryGetProperty("urgencyLevel", out var prop) || element.TryGetProperty("dangerLevel", out prop))
            && prop.TryGetInt32(out var val)
            && val is >= 1 and <= 4)
        {
            level = val;
            return true;
        }
        return false;
    }
}
