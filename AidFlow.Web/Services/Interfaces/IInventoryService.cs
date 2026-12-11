using AidFlow.Web.Models.ViewModels;

namespace AidFlow.Web.Services.Interfaces;

public interface IInventoryService
{
    Task<InventoryIndexViewModel> GetInventoryDashboardAsync(
        int? warehouseId,
        int? supplyItemId,
        string? alertFilter,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> ImportAsync(
        ImportInventoryViewModel model,
        int performedBy,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<AdjustInventoryViewModel?> BuildAdjustViewModelAsync(int batchId, CancellationToken cancellationToken = default);

    Task<ServiceResult> AdjustAsync(
        AdjustInventoryViewModel model,
        int performedBy,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<MarkBatchStatusViewModel?> BuildMarkStatusViewModelAsync(int batchId, string? defaultActionType, CancellationToken cancellationToken = default);

    Task<ServiceResult> MarkDamagedOrExpiredAsync(
        MarkBatchStatusViewModel model,
        int performedBy,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<InventoryTransactionsViewModel> GetTransactionsAsync(
        int? warehouseId,
        int? supplyItemId,
        string? transactionType,
        CancellationToken cancellationToken = default);
}
