namespace AidFlow.Web.Services.Interfaces;

public record AiStockSnapshotItem(
    int SupplyItemId,
    string ItemCode,
    string ItemName,
    string Unit,
    int TotalAvailable,
    int TotalSafetyReserve,
    int MinStockAlert);

public record AiRequestedItemInfo(
    string ItemName,
    string Unit,
    int RequestedQty,
    int? VerifiedQty);

public record AiAnalysisInput(
    string AdvisoryType,
    string RequestCode,
    string AreaName,
    string DisasterType,
    string SanitizedDescription,
    int AffectedPeopleCount,
    byte CurrentUrgencyLevel,
    bool IsPotentialDuplicate,
    int SimilarRecentCount,
    IReadOnlyList<AiRequestedItemInfo> RequestedItems,
    IReadOnlyList<AiStockSnapshotItem> WarehouseStocks);

public record AiAnalysisResult(
    string ResultJson,
    decimal ConfidenceScore);

public interface IAiAdvisoryService
{
    Task<AiAnalysisResult> AnalyzeAsync(AiAnalysisInput input, CancellationToken cancellationToken = default);
}
