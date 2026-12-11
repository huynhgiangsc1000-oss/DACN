using AidFlow.Web.Models.Entities;
using AidFlow.Web.Models.ViewModels;

namespace AidFlow.Web.Services.Interfaces;

public record ServiceResult(bool Succeeded, string? ErrorMessage, int? EntityId = null);

public interface IReliefRequestService
{
    Task<List<ReliefRequest>> GetRequestsAsync(
        int? requesterIdFilter,
        string? status,
        string? keyword,
        bool onlyPotentialDuplicate,
        CancellationToken cancellationToken = default);

    Task<ReliefRequestDetailsViewModel?> GetRequestDetailsAsync(
        int requestId,
        int currentUserId,
        bool isRequesterOnly,
        bool isVerifier,
        bool isCoordinator,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> CreateRequestAsync(
        CreateReliefRequestViewModel model,
        int requesterId,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> ResubmitRequestAsync(
        CreateReliefRequestViewModel model,
        int currentUserId,
        bool isAdmin,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<List<ReliefRequest>> GetPendingVerificationQueueAsync(CancellationToken cancellationToken = default);

    Task<List<RequestVerification>> GetRecentVerificationsAsync(int take = 15, CancellationToken cancellationToken = default);

    Task<VerifyRequestViewModel?> BuildVerifyViewModelAsync(int requestId, CancellationToken cancellationToken = default);

    Task<ServiceResult> SubmitVerificationAsync(
        VerifyRequestViewModel model,
        int verifierId,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<List<ReliefRequest>> GetPendingApprovalQueueAsync(CancellationToken cancellationToken = default);

    Task<List<RequestApproval>> GetRecentApprovalsAsync(int take = 15, CancellationToken cancellationToken = default);

    Task<ApproveRequestViewModel?> BuildApproveViewModelAsync(int requestId, CancellationToken cancellationToken = default);

    Task<ServiceResult> SubmitApprovalAsync(
        ApproveRequestViewModel model,
        int approverId,
        string? ipAddress,
        CancellationToken cancellationToken = default);
}
