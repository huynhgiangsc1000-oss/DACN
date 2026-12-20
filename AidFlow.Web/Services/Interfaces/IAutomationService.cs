namespace AidFlow.Web.Services.Interfaces;

public record SlaBreachItemDto(
    int RequestId,
    string RequestCode,
    string AreaName,
    string DisasterType,
    byte UrgencyLevel,
    string Status,
    int ElapsedMinutes,
    int SlaLimitMinutes,
    int OverdueMinutes,
    DateTime CreatedAt);

public record WarehouseTransferProposalDto(
    int TransferId,
    string TransferCode,
    int FromWarehouseId,
    string FromWarehouseCode,
    string FromWarehouseName,
    int ToWarehouseId,
    string ToWarehouseCode,
    string ToWarehouseName,
    int SupplyItemId,
    string ItemCode,
    string ItemName,
    string Unit,
    int Quantity,
    string Reason,
    decimal DistanceKm,
    string Status,
    DateTime CreatedAt,
    DateTime? ExecutedAt);

public record HotspotRequestSummaryDto(
    int RequestId,
    string RequestCode,
    string AreaName,
    string DisasterType,
    int AffectedPeopleCount,
    byte UrgencyLevel,
    string Status,
    DateTime CreatedAt,
    bool IsPotentialDuplicate);

public record HotspotClusterDto(
    string ClusterKey,
    string CenterAreaName,
    decimal CenterLat,
    decimal CenterLng,
    int RequestCount,
    int TotalAffectedPeople,
    byte MaxUrgencyLevel,
    double RadiusKm,
    List<HotspotRequestSummaryDto> Requests,
    string ConsolidationSuggestion);

public record AutomationOverviewDto(
    DateTime GeneratedAt,
    int SlaBreachCount,
    int ProposedTransferCount,
    int HotspotClusterCount,
    List<SlaBreachItemDto> SlaBreaches,
    List<WarehouseTransferProposalDto> TransferProposals,
    List<HotspotClusterDto> HotspotClusters);

public record AutomationScanResultDto(
    DateTime ScannedAt,
    int NewSlaAlertsCreated,
    int NewTransferProposalsCreated,
    int ActiveSlaBreachCount,
    int ActiveHotspotCount,
    string Summary);

public record AutomationActionResultDto(
    bool Success,
    string Message,
    WarehouseTransferProposalDto? Proposal = null);

public interface IAutomationService
{
    Task<AutomationOverviewDto> GetOverviewAsync(CancellationToken cancellationToken = default);

    Task<AutomationScanResultDto> RunAutomationScanAsync(CancellationToken cancellationToken = default);

    Task<AutomationActionResultDto> ExecuteTransferAsync(int transferId, int? actorUserId, CancellationToken cancellationToken = default);

    Task<AutomationActionResultDto> CancelTransferAsync(int transferId, int? actorUserId, CancellationToken cancellationToken = default);
}
