namespace AidFlow.Web.Services.Interfaces;

public record AllocationAutoResult(
    bool Success,
    string Message,
    int PlansCreated = 0,
    int UnitsAllocated = 0,
    int VouchersCreated = 0,
    bool FairShareApplied = false);

public interface IAllocationAutomationService
{
    Task<AllocationAutoResult> AutoAllocateRequestAsync(
        int requestId,
        int coordinatorId,
        bool autoConfirm,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<AllocationAutoResult> ConfirmDraftAsync(
        int allocationId,
        int coordinatorId,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<AllocationAutoResult> CancelDraftAsync(
        int allocationId,
        int coordinatorId,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<AllocationAutoResult> BatchPriorityFairShareAllocateAsync(
        int coordinatorId,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<int> EnsureIssueVouchersCreatedAsync(
        int allocationId,
        int actorUserId,
        CancellationToken cancellationToken = default);
}
