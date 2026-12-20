using AidFlow.Web.Data;
using AidFlow.Web.Models.Entities;
using AidFlow.Web.Models.ViewModels;
using AidFlow.Web.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace AidFlow.Web.Services.Implementations;

public class ReliefRequestService : IReliefRequestService
{
    private readonly AidFlowDbContext _context;
    private readonly IAuditLogService _auditLogService;

    public ReliefRequestService(AidFlowDbContext context, IAuditLogService auditLogService)
    {
        _context = context;
        _auditLogService = auditLogService;
    }

    public async Task<List<ReliefRequest>> GetRequestsAsync(
        int? requesterIdFilter,
        string? status,
        string? keyword,
        bool onlyPotentialDuplicate,
        CancellationToken cancellationToken = default)
    {
        var query = _context.ReliefRequests
            .AsNoTracking()
            .Include(r => r.Area)
            .Include(r => r.Requester)
            .Include(r => r.DuplicateOfRequest)
            .AsQueryable();

        if (requesterIdFilter.HasValue)
        {
            query = query.Where(r => r.RequesterId == requesterIdFilter.Value);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(r => r.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = keyword.Trim();
            query = query.Where(r =>
                r.RequestCode.Contains(term) ||
                r.ContactName.Contains(term) ||
                r.ContactPhone.Contains(term) ||
                r.DisasterType.Contains(term));
        }

        if (onlyPotentialDuplicate)
        {
            query = query.Where(r => r.IsPotentialDuplicate);
        }

        return await query
            .OrderByDescending(r => r.UrgencyLevel)
            .ThenByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<ReliefRequestDetailsViewModel?> GetRequestDetailsAsync(
        int requestId,
        int currentUserId,
        bool isRequesterOnly,
        bool isVerifier,
        bool isCoordinator,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var request = await _context.ReliefRequests
            .AsNoTracking()
            .AsSplitQuery()
            .Include(r => r.Area)
            .Include(r => r.Requester)
            .Include(r => r.DuplicateOfRequest)
            .Include(r => r.ReliefRequestItems)
                .ThenInclude(i => i.SupplyItem)
            .Include(r => r.RequestVerifications)
                .ThenInclude(v => v.Verifier)
            .Include(r => r.RequestApprovals)
                .ThenInclude(a => a.Approver)
            .Include(r => r.AiAdvisoryLogs)
                .ThenInclude(log => log.ReviewedByNavigation)
            .Include(r => r.AllocationPlans)
                .ThenInclude(a => a.AllocationItems)
                    .ThenInclude(i => i.Batch)
                        .ThenInclude(b => b.Warehouse)
                            .ThenInclude(w => w.ManagerUser)
            .Include(r => r.AllocationPlans)
                .ThenInclude(a => a.AllocationItems)
                    .ThenInclude(i => i.SupplyItem)
            .Include(r => r.AllocationPlans)
                .ThenInclude(a => a.StockIssueVouchers)
            .FirstOrDefaultAsync(r => r.RequestId == requestId, cancellationToken);

        if (request is null)
        {
            return null;
        }

        if (isRequesterOnly && request.RequesterId != currentUserId)
        {
            return null;
        }

        var availableSupplyItems = new List<ManualSupplyOptionViewModel>();
        if (!isRequesterOnly && request.Status is not ("COMPLETED" or "CANCELLED" or "REJECTED"))
        {
            var activeItems = await _context.SupplyItems
                .AsNoTracking()
                .Where(s => s.IsActive)
                .OrderBy(s => s.ItemName)
                .Select(s => new { s.SupplyItemId, s.ItemName, s.Unit })
                .ToListAsync(cancellationToken);

            var stockByItem = await _context.VwAvailableInventoryByWarehouses
                .AsNoTracking()
                .GroupBy(v => v.SupplyItemId)
                .Select(g => new
                {
                    SupplyItemId = g.Key,
                    TotalAvailable = g.Sum(x => x.TotalAvailable ?? 0),
                    TotalSafetyReserve = g.Sum(x => x.TotalSafetyReserve ?? 0)
                })
                .ToDictionaryAsync(x => x.SupplyItemId, cancellationToken);

            availableSupplyItems = activeItems
                .Select(s =>
                {
                    stockByItem.TryGetValue(s.SupplyItemId, out var st);
                    return new ManualSupplyOptionViewModel
                    {
                        SupplyItemId = s.SupplyItemId,
                        ItemName = s.ItemName,
                        Unit = s.Unit,
                        TotalAvailable = st?.TotalAvailable ?? 0,
                        TotalSafetyReserve = st?.TotalSafetyReserve ?? 0
                    };
                })
                .ToList();
        }

        return new ReliefRequestDetailsViewModel
        {
            Request = request,
            Timeline = BuildTimeline(request.Status),
            CanEditAsRequester = request.Status == "NEED_MORE_INFO" && (request.RequesterId == currentUserId || isAdmin),
            CanVerify = (isVerifier || isAdmin) && (request.Status == "PENDING_VERIFICATION" || request.Status == "NEED_MORE_INFO"),
            CanApprove = (isCoordinator || isAdmin) && request.Status == "VERIFIED",
            AvailableSupplyItems = availableSupplyItems
        };
    }

    public async Task<ServiceResult> CreateRequestAsync(
        CreateReliefRequestViewModel model,
        int requesterId,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        var validItems = model.Items
            .Where(i => i.SupplyItemId > 0 && i.RequestedQty > 0)
            .ToList();

        if (validItems.Count == 0)
        {
            return new ServiceResult(false, "Phải có ít nhất 1 mặt hàng cứu trợ hợp lệ.");
        }

        var normalizedPhone = model.ContactPhone.Trim();
        var recentCutoff = DateTime.UtcNow.AddDays(-7);

        // Kiểm tra trùng lặp gần đây cùng AreaId hoặc ContactPhone
        var duplicateCandidate = await _context.ReliefRequests
            .AsNoTracking()
            .Where(r => r.CreatedAt >= recentCutoff
                && r.Status != "REJECTED"
                && r.Status != "CANCELLED"
                && (r.AreaId == model.AreaId || r.ContactPhone == normalizedPhone))
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new { r.RequestId })
            .FirstOrDefaultAsync(cancellationToken);

        var requestCode = await GenerateUniqueRequestCodeAsync(cancellationToken);

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        var area = await _context.Areas
            .AsNoTracking()
            .Where(a => a.AreaId == model.AreaId)
            .Select(a => new { a.Latitude, a.Longitude })
            .FirstOrDefaultAsync(cancellationToken);

        var request = new ReliefRequest
        {
            RequestCode = requestCode,
            RequesterId = requesterId,
            AreaId = model.AreaId,
            ContactName = model.ContactName.Trim(),
            ContactPhone = normalizedPhone,
            AddressDetail = model.AddressDetail.Trim(),
            Latitude = model.Latitude ?? area?.Latitude,
            Longitude = model.Longitude ?? area?.Longitude,
            DisasterType = model.DisasterType.Trim(),
            Description = model.Description.Trim(),
            AffectedPeopleCount = model.AffectedPeopleCount,
            UrgencyLevel = model.UrgencyLevel,
            Status = "PENDING_VERIFICATION",
            IsPotentialDuplicate = duplicateCandidate is not null,
            DuplicateOfRequestId = duplicateCandidate?.RequestId,
            CreatedAt = DateTime.UtcNow
        };

        foreach (var item in validItems)
        {
            request.ReliefRequestItems.Add(new ReliefRequestItem
            {
                SupplyItemId = item.SupplyItemId,
                RequestedQty = item.RequestedQty,
                Note = string.IsNullOrWhiteSpace(item.Note) ? null : item.Note.Trim()
            });
        }

        _context.ReliefRequests.Add(request);
        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            requesterId,
            "CREATE",
            "ReliefRequests",
            request.RequestId.ToString(),
            oldData: null,
            newData: new { request.RequestCode, request.AreaId, request.AffectedPeopleCount, request.IsPotentialDuplicate },
            reason: "Tiếp nhận yêu cầu cứu trợ mới",
            ipAddress: ipAddress,
            cancellationToken: cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return new ServiceResult(true, null, request.RequestId);
    }

    public async Task<ServiceResult> ResubmitRequestAsync(
        CreateReliefRequestViewModel model,
        int currentUserId,
        bool isAdmin,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        if (!model.RequestId.HasValue)
        {
            return new ServiceResult(false, "Thiếu mã yêu cầu.");
        }

        var request = await _context.ReliefRequests
            .Include(r => r.ReliefRequestItems)
            .FirstOrDefaultAsync(r => r.RequestId == model.RequestId.Value, cancellationToken);

        if (request is null)
        {
            return new ServiceResult(false, "Không tìm thấy yêu cầu cứu trợ.");
        }

        if (request.RequesterId != currentUserId && !isAdmin)
        {
            return new ServiceResult(false, "Bạn không có quyền chỉnh sửa yêu cầu này.");
        }

        if (request.Status != "NEED_MORE_INFO")
        {
            return new ServiceResult(false, "Chỉ được cập nhật khi yêu cầu đang ở trạng thái Cần bổ sung thông tin.");
        }

        var validItems = model.Items.Where(i => i.SupplyItemId > 0 && i.RequestedQty > 0).ToList();
        if (validItems.Count == 0)
        {
            return new ServiceResult(false, "Phải có ít nhất 1 mặt hàng cứu trợ.");
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        var oldSnapshot = new { request.Status, request.AffectedPeopleCount, request.Description };

        var area = await _context.Areas
            .AsNoTracking()
            .Where(a => a.AreaId == model.AreaId)
            .Select(a => new { a.Latitude, a.Longitude })
            .FirstOrDefaultAsync(cancellationToken);

        request.AreaId = model.AreaId;
        request.ContactName = model.ContactName.Trim();
        request.ContactPhone = model.ContactPhone.Trim();
        request.AddressDetail = model.AddressDetail.Trim();
        request.Latitude = model.Latitude ?? area?.Latitude ?? request.Latitude;
        request.Longitude = model.Longitude ?? area?.Longitude ?? request.Longitude;
        request.DisasterType = model.DisasterType.Trim();
        request.AffectedPeopleCount = model.AffectedPeopleCount;
        request.UrgencyLevel = model.UrgencyLevel;
        request.Description = model.Description.Trim();
        request.Status = "PENDING_VERIFICATION";
        request.UpdatedAt = DateTime.UtcNow;

        _context.ReliefRequestItems.RemoveRange(request.ReliefRequestItems);
        await _context.SaveChangesAsync(cancellationToken);

        foreach (var item in validItems)
        {
            _context.ReliefRequestItems.Add(new ReliefRequestItem
            {
                RequestId = request.RequestId,
                SupplyItemId = item.SupplyItemId,
                RequestedQty = item.RequestedQty,
                Note = string.IsNullOrWhiteSpace(item.Note) ? null : item.Note.Trim()
            });
        }

        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            currentUserId,
            "RESUBMIT",
            "ReliefRequests",
            request.RequestId.ToString(),
            oldData: oldSnapshot,
            newData: new { request.Status, request.AffectedPeopleCount },
            reason: "Người gửi bổ sung thông tin và gửi xác minh lại",
            ipAddress: ipAddress,
            cancellationToken: cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new ServiceResult(true, null, request.RequestId);
    }

    public async Task<List<ReliefRequest>> GetPendingVerificationQueueAsync(CancellationToken cancellationToken = default)
    {
        return await _context.ReliefRequests
            .AsNoTracking()
            .Include(r => r.Area)
            .Include(r => r.Requester)
            .Include(r => r.DuplicateOfRequest)
            .Where(r => r.Status == "PENDING_VERIFICATION" || r.Status == "NEED_MORE_INFO")
            .OrderByDescending(r => r.UrgencyLevel)
            .ThenBy(r => r.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<RequestVerification>> GetRecentVerificationsAsync(int take = 15, CancellationToken cancellationToken = default)
    {
        return await _context.RequestVerifications
            .AsNoTracking()
            .Include(v => v.Request)
            .Include(v => v.Verifier)
            .OrderByDescending(v => v.VerifiedAt)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    public async Task<VerifyRequestViewModel?> BuildVerifyViewModelAsync(int requestId, CancellationToken cancellationToken = default)
    {
        var request = await _context.ReliefRequests
            .AsNoTracking()
            .Include(r => r.Area)
            .Include(r => r.Requester)
            .Include(r => r.DuplicateOfRequest)
            .Include(r => r.ReliefRequestItems)
                .ThenInclude(i => i.SupplyItem)
            .Include(r => r.RequestVerifications)
                .ThenInclude(v => v.Verifier)
            .FirstOrDefaultAsync(r => r.RequestId == requestId, cancellationToken);

        if (request is null)
        {
            return null;
        }

        return new VerifyRequestViewModel
        {
            RequestId = request.RequestId,
            Request = request,
            SuggestedPriority = request.UrgencyLevel,
            Items = request.ReliefRequestItems.Select(i => new VerificationItemInputModel
            {
                RequestItemId = i.RequestItemId,
                SupplyItemId = i.SupplyItemId,
                ItemCode = i.SupplyItem.ItemCode,
                ItemName = i.SupplyItem.ItemName,
                Unit = i.SupplyItem.Unit,
                RequestedQty = i.RequestedQty,
                VerifiedQty = i.VerifiedQty ?? i.RequestedQty
            }).ToList()
        };
    }

    public async Task<ServiceResult> SubmitVerificationAsync(
        VerifyRequestViewModel model,
        int verifierId,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        var request = await _context.ReliefRequests
            .Include(r => r.ReliefRequestItems)
            .FirstOrDefaultAsync(r => r.RequestId == model.RequestId, cancellationToken);

        if (request is null)
        {
            return new ServiceResult(false, "Không tìm thấy yêu cầu cứu trợ.");
        }

        if (request.Status != "PENDING_VERIFICATION" && request.Status != "NEED_MORE_INFO")
        {
            return new ServiceResult(false, "Yêu cầu không ở trạng thái chờ xác minh.");
        }

        var nextStatus = model.VerificationResult switch
        {
            "VALID" => "VERIFIED",
            "INVALID" => "REJECTED",
            "NEED_MORE_INFO" => "NEED_MORE_INFO",
            _ => string.Empty
        };

        if (string.IsNullOrEmpty(nextStatus))
        {
            return new ServiceResult(false, "Kết quả xác minh không hợp lệ.");
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        var oldStatus = request.Status;
        var oldUrgency = request.UrgencyLevel;

        foreach (var itemInput in model.Items)
        {
            var entityItem = request.ReliefRequestItems.FirstOrDefault(i => i.RequestItemId == itemInput.RequestItemId);
            if (entityItem is not null)
            {
                entityItem.VerifiedQty = Math.Max(0, itemInput.VerifiedQty);
            }
        }

        var verification = new RequestVerification
        {
            RequestId = request.RequestId,
            VerifierId = verifierId,
            VerificationResult = model.VerificationResult,
            SuggestedPriority = model.SuggestedPriority,
            Notes = model.Notes.Trim(),
            VerifiedAt = DateTime.UtcNow
        };
        _context.RequestVerifications.Add(verification);

        request.Status = nextStatus;
        if (model.VerificationResult == "VALID")
        {
            request.UrgencyLevel = model.SuggestedPriority;
        }
        request.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        await _auditLogService.LogAsync(
            verifierId,
            "VERIFY",
            "ReliefRequests",
            request.RequestId.ToString(),
            oldData: new { Status = oldStatus, UrgencyLevel = oldUrgency },
            newData: new { request.Status, request.UrgencyLevel, model.VerificationResult, model.SuggestedPriority },
            reason: model.Notes.Trim(),
            ipAddress: ipAddress,
            cancellationToken: cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new ServiceResult(true, null, request.RequestId);
    }

    public async Task<List<ReliefRequest>> GetPendingApprovalQueueAsync(CancellationToken cancellationToken = default)
    {
        return await _context.ReliefRequests
            .AsNoTracking()
            .Include(r => r.Area)
            .Include(r => r.Requester)
            .Include(r => r.RequestVerifications)
            .Where(r => r.Status == "VERIFIED")
            .OrderByDescending(r => r.UrgencyLevel)
            .ThenBy(r => r.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<RequestApproval>> GetRecentApprovalsAsync(int take = 15, CancellationToken cancellationToken = default)
    {
        return await _context.RequestApprovals
            .AsNoTracking()
            .Include(a => a.Request)
            .Include(a => a.Approver)
            .OrderByDescending(a => a.ApprovedAt)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    public async Task<ApproveRequestViewModel?> BuildApproveViewModelAsync(int requestId, CancellationToken cancellationToken = default)
    {
        var request = await _context.ReliefRequests
            .AsNoTracking()
            .Include(r => r.Area)
            .Include(r => r.Requester)
            .Include(r => r.ReliefRequestItems)
                .ThenInclude(i => i.SupplyItem)
            .Include(r => r.RequestVerifications)
                .ThenInclude(v => v.Verifier)
            .Include(r => r.RequestApprovals)
                .ThenInclude(a => a.Approver)
            .FirstOrDefaultAsync(r => r.RequestId == requestId, cancellationToken);

        if (request is null)
        {
            return null;
        }

        var itemIds = request.ReliefRequestItems.Select(i => i.SupplyItemId).Distinct().ToList();
        var availableByItem = await _context.VwAvailableInventoryByWarehouses
            .AsNoTracking()
            .Where(v => itemIds.Contains(v.SupplyItemId))
            .GroupBy(v => v.SupplyItemId)
            .Select(g => new { SupplyItemId = g.Key, TotalAvailable = g.Sum(x => x.TotalAvailable ?? 0) })
            .ToDictionaryAsync(x => x.SupplyItemId, x => x.TotalAvailable, cancellationToken);

        return new ApproveRequestViewModel
        {
            RequestId = request.RequestId,
            Request = request,
            LatestVerification = request.RequestVerifications.OrderByDescending(v => v.VerifiedAt).FirstOrDefault(),
            ItemComparisons = request.ReliefRequestItems.Select(i => new ApprovalItemComparisonViewModel
            {
                ItemCode = i.SupplyItem.ItemCode,
                ItemName = i.SupplyItem.ItemName,
                Unit = i.SupplyItem.Unit,
                RequestedQty = i.RequestedQty,
                VerifiedQty = i.VerifiedQty,
                TotalAvailableInSystem = availableByItem.GetValueOrDefault(i.SupplyItemId, 0)
            }).ToList()
        };
    }

    public async Task<ServiceResult> SubmitApprovalAsync(
        ApproveRequestViewModel model,
        int approverId,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        var request = await _context.ReliefRequests
            .FirstOrDefaultAsync(r => r.RequestId == model.RequestId, cancellationToken);

        if (request is null)
        {
            return new ServiceResult(false, "Không tìm thấy yêu cầu cứu trợ.");
        }

        if (request.Status != "VERIFIED")
        {
            return new ServiceResult(false, "Chỉ yêu cầu đã xác minh (VERIFIED) mới được phê duyệt (QĐ03).");
        }

        if (model.Decision is not ("APPROVED" or "REJECTED" or "NEED_MORE_INFO"))
        {
            return new ServiceResult(false, "Quyết định phê duyệt không hợp lệ.");
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

        var oldStatus = request.Status;

        var approval = new RequestApproval
        {
            RequestId = request.RequestId,
            ApproverId = approverId,
            Decision = model.Decision,
            Reason = model.Reason.Trim(),
            ApprovedAt = DateTime.UtcNow
        };
        _context.RequestApprovals.Add(approval);

        request.Status = model.Decision;
        request.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync(cancellationToken);

        var auditAction = model.Decision switch
        {
            "APPROVED" => "APPROVE",
            "REJECTED" => "REJECT",
            _ => "NEED_MORE_INFO"
        };

        await _auditLogService.LogAsync(
            approverId,
            auditAction,
            "ReliefRequests",
            request.RequestId.ToString(),
            oldData: new { Status = oldStatus },
            newData: new { request.Status, model.Decision },
            reason: model.Reason.Trim(),
            ipAddress: ipAddress,
            cancellationToken: cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new ServiceResult(true, null, request.RequestId);
    }

    private async Task<string> GenerateUniqueRequestCodeAsync(CancellationToken cancellationToken)
    {
        var datePrefix = $"REQ-{DateTime.UtcNow:yyyyMMdd}-";
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var suffix = Random.Shared.Next(1000, 9999);
            var candidate = $"{datePrefix}{suffix}";
            var exists = await _context.ReliefRequests
                .AsNoTracking()
                .AnyAsync(r => r.RequestCode == candidate, cancellationToken);
            if (!exists)
            {
                return candidate;
            }
        }

        return $"REQ-{DateTime.UtcNow:yyyyMMddHHmmss}";
    }

    private static List<TimelineStepViewModel> BuildTimeline(string currentStatus)
    {
        var mainStages = new[]
        {
            ("PENDING_VERIFICATION", "Tiếp nhận & Chờ xác minh"),
            ("VERIFIED", "Đã xác minh"),
            ("APPROVED", "Đã phê duyệt"),
            ("ALLOCATED", "Đã phân bổ"),
            ("DELIVERING", "Đang vận chuyển"),
            ("COMPLETED", "Hoàn thành")
        };

        var currentIndex = currentStatus switch
        {
            "DRAFT" or "PENDING_VERIFICATION" or "NEED_MORE_INFO" => 0,
            "VERIFIED" => 1,
            "APPROVED" => 2,
            "ALLOCATED" => 3,
            "DELIVERING" or "PARTIAL_DELIVERED" => 4,
            "COMPLETED" => 5,
            _ => -1
        };

        var steps = new List<TimelineStepViewModel>();
        for (var i = 0; i < mainStages.Length; i++)
        {
            steps.Add(new TimelineStepViewModel
            {
                Code = mainStages[i].Item1,
                Title = mainStages[i].Item2,
                IsCompleted = currentIndex > i || (currentStatus == "COMPLETED" && i == 5),
                IsCurrent = currentIndex == i && currentStatus != "COMPLETED"
            });
        }

        return steps;
    }
}
