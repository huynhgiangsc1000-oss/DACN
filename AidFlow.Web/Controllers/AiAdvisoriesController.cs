using System.Data;
using System.Net.Http;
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
        "CLASSIFY", "SUMMARIZE", "PRIORITY", "ALLOCATION", "DUPLICATE_CHECK"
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
            .Include(r => r.ReliefRequestItems)
                .ThenInclude(i => i.SupplyItem)
            .SingleOrDefaultAsync(r => r.RequestId == requestId, cancellationToken);
        if (request is null)
        {
            return NotFound();
        }

        var needs = request.ReliefRequestItems.Select(i =>
            $"{i.SupplyItem.ItemName}: yêu cầu {i.RequestedQty}, đã xác minh {i.VerifiedQty?.ToString() ?? "chưa xác minh"}");
        var sanitizedDescription = Regex.Replace(request.Description, @"[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}", "[email]");
        sanitizedDescription = Regex.Replace(sanitizedDescription, @"(?<!\d)(?:\+?84|0)\d[\d .-]{7,12}(?!\d)", "[phone]");
        if (sanitizedDescription.Length > 4_000)
        {
            sanitizedDescription = sanitizedDescription[..4_000];
        }
        var context = $"Loại thiên tai: {request.DisasterType}. "
            + $"Mô tả thiệt hại: {sanitizedDescription}. "
            + $"Mức ưu tiên hiện tại: {request.UrgencyLevel}. "
            + $"Nhu cầu: {string.Join("; ", needs)}.";

        if (advisoryType == "ALLOCATION")
        {
            var supplyItemIds = request.ReliefRequestItems.Select(i => i.SupplyItemId).ToArray();
            var available = await _context.InventoryBatches
                .AsNoTracking()
                .Where(b => supplyItemIds.Contains(b.SupplyItemId)
                    && b.AvailableQty > 0
                    && (b.ExpiryDate == null || b.ExpiryDate >= DateOnly.FromDateTime(DateTime.Today)))
                .Select(b => new { b.SupplyItem.ItemName, b.AvailableQty })
                .ToListAsync(cancellationToken);
            context += $" Tồn kho khả dụng theo mặt hàng: {string.Join("; ", available.Select(i => $"{i.ItemName}: {i.AvailableQty}"))}.";
        }

        try
        {
            var suggestion = await _aiAdvisoryService.GetAdviceAsync(advisoryType, context, cancellationToken);
            var log = new AiAdvisoryLog
            {
                RequestId = requestId,
                AdvisoryType = advisoryType,
                InputPromptSummary = $"{request.DisasterType}; yêu cầu {request.RequestCode}; loại gợi ý {advisoryType}",
                SuggestedResultJson = JsonSerializer.Serialize(new { suggestion }),
                CreatedAt = DateTime.UtcNow
            };
            _context.AiAdvisoryLogs.Add(log);
            await _context.SaveChangesAsync(cancellationToken);
            TempData["SuccessMessage"] = "Đã lưu gợi ý AI. Gợi ý chỉ mang tính tham khảo, quyết định thuộc về người có thẩm quyền (QĐ13).";
        }
        catch (InvalidOperationException exception)
        {
            TempData["ErrorMessage"] = exception.Message;
        }
        catch (HttpRequestException)
        {
            TempData["ErrorMessage"] = "Không gọi được dịch vụ AI. Kiểm tra cấu hình nhà cung cấp và thử lại.";
        }
        catch (JsonException)
        {
            TempData["ErrorMessage"] = "Phản hồi từ dịch vụ AI không đúng định dạng.";
        }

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
            TempData["ErrorMessage"] = "Gợi ý này đã được ghi nhận quyết định của người dùng.";
            return RedirectToAction("Details", "ReliefRequests", new { id = log.RequestId });
        }

        var appliedUrgency = false;
        byte? oldUrgency = null;
        byte? newUrgency = null;
        if (accepted && log.AdvisoryType == "PRIORITY" && log.RequestId.HasValue)
        {
            var priority = TryReadSuggestedPriority(log.SuggestedResultJson);
            if (!priority.HasValue)
            {
                TempData["ErrorMessage"] = "Gợi ý không có mức ưu tiên hợp lệ để áp dụng.";
                return RedirectToAction("Details", "ReliefRequests", new { id = log.RequestId });
            }

            var request = await _context.ReliefRequests
                .SingleAsync(r => r.RequestId == log.RequestId.Value, cancellationToken);
            if (request.Status is not ("PENDING_VERIFICATION" or "NEED_MORE_INFO" or "VERIFIED"))
            {
                TempData["ErrorMessage"] = "Không thể áp dụng mức ưu tiên sau khi yêu cầu đã được phê duyệt hoặc phân bổ.";
                return RedirectToAction("Details", "ReliefRequests", new { id = log.RequestId });
            }

            oldUrgency = request.UrgencyLevel;
            request.UrgencyLevel = (byte)priority.Value;
            newUrgency = request.UrgencyLevel;
            request.UpdatedAt = DateTime.UtcNow;
            appliedUrgency = true;
        }

        log.IsAcceptedByHuman = accepted;
        log.ReviewedBy = User.GetUserId();
        log.ReviewedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        await _auditLogService.LogAsync(
            User.GetUserId(), accepted ? "ACCEPT_AI_ADVICE" : "REJECT_AI_ADVICE",
            "AiAdvisoryLogs", log.AiLogId.ToString(),
            newData: new { log.IsAcceptedByHuman, log.ReviewedAt },
            ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken: cancellationToken);
        if (appliedUrgency && log.RequestId.HasValue)
        {
            await _auditLogService.LogAsync(
                User.GetUserId(), "APPLY_AI_PRIORITY", "ReliefRequests", log.RequestId.Value.ToString(),
                oldData: new { UrgencyLevel = oldUrgency },
                newData: new { UrgencyLevel = newUrgency },
                reason: $"Áp dụng gợi ý AI #{log.AiLogId}",
                ipAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
                cancellationToken: cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);

        TempData["SuccessMessage"] = appliedUrgency
            ? "Đã áp dụng mức ưu tiên do người dùng xác nhận."
            : accepted
                ? "Đã ghi nhận áp dụng gợi ý."
                : "Đã ghi nhận bỏ qua gợi ý.";
        if (accepted && log.AdvisoryType == "ALLOCATION" && log.RequestId.HasValue
            && await _context.ReliefRequests.AnyAsync(
                r => r.RequestId == log.RequestId.Value && (r.Status == "APPROVED" || r.Status == "ALLOCATED"),
                cancellationToken))
        {
            return RedirectToAction("Create", "Allocations", new { requestId = log.RequestId });
        }
        return RedirectToAction("Details", "ReliefRequests", new { id = log.RequestId });
    }

    private static int? TryReadSuggestedPriority(string resultJson)
    {
        try
        {
            using var wrapper = JsonDocument.Parse(resultJson);
            if (!wrapper.RootElement.TryGetProperty("suggestion", out var suggestionElement)
                || suggestionElement.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            using var suggestion = JsonDocument.Parse(suggestionElement.GetString()!);
            if (!suggestion.RootElement.TryGetProperty("urgencyLevel", out var priorityElement)
                || !priorityElement.TryGetInt32(out var priority)
                || priority is < 1 or > 4)
            {
                return null;
            }

            return priority;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
