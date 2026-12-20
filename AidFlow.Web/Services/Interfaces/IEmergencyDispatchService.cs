namespace AidFlow.Web.Services.Interfaces;

public record EmergencyTriggerRequest(
    string? Channel,
    string? ContactName,
    string? ContactPhone,
    decimal? Latitude,
    decimal? Longitude,
    string? AddressDetail,
    string? DisasterType,
    string? Description,
    int AffectedPeopleCount = 10);

public record AiEquipmentItemDto(
    int? SupplyItemId,
    string Name,
    string Category,
    string Priority,
    int RecommendedQty,
    string Unit,
    int InStockQty,
    int SafetyReserveQty,
    int ShortageQty,
    string Status,
    string Reason);

public record AllocatedItemDto(
    int SupplyItemId,
    string ItemName,
    string Unit,
    string BatchCode,
    int AllocatedQty,
    int FromSafetyReserveQty);

public record DispatchedWarehouseDto(
    int WarehouseId,
    string WarehouseCode,
    string WarehouseName,
    string Address,
    decimal Latitude,
    decimal Longitude,
    double DistanceKm,
    string GoogleMapsDirUrl,
    List<AllocatedItemDto> Items,
    string? ManagerName = null,
    string? ManagerPhone = null);

public record UnfulfilledItemDto(
    string ItemName,
    string Unit,
    int NeededQty,
    int MissingQty,
    string Reason);

public record EmergencyDispatchResponse(
    int RequestId,
    string RequestCode,
    string Channel,
    string Status,
    string AreaName,
    decimal Latitude,
    decimal Longitude,
    int DangerLevel,
    string DangerLabel,
    int RiskScore,
    string AiSource,
    string AiSuggestion,
    string AiRationale,
    string SafetyReserveAdvice,
    string? AllocationCode,
    DateTime CreatedAt,
    List<AiEquipmentItemDto> RequiredEquipment,
    List<DispatchedWarehouseDto> DispatchedWarehouses,
    List<UnfulfilledItemDto> UnfulfilledItems,
    string? HotspotWarning = null,
    int AutoTransferProposalsCreated = 0);

public record WarehouseStockItemDto(
    string ItemCode,
    string ItemName,
    string Unit,
    int AvailableQty,
    int SafetyReserveQty);

public record NearbyWarehouseDto(
    int WarehouseId,
    string WarehouseCode,
    string WarehouseName,
    string AreaName,
    string Address,
    decimal Latitude,
    decimal Longitude,
    double? DistanceKm,
    int TotalAvailable,
    int TotalSafetyReserve,
    string GoogleMapsUrl,
    List<WarehouseStockItemDto> Items);

public record EmergencyRequestSummaryDto(
    int RequestId,
    string RequestCode,
    string AreaName,
    string DisasterType,
    int AffectedPeopleCount,
    byte UrgencyLevel,
    string Status,
    decimal? Latitude,
    decimal? Longitude,
    DateTime CreatedAt,
    string ContactPhone = "");

public record ResolvedLocationDto(
    int AreaId,
    string AreaCode,
    string AreaName,
    string Province,
    string DisplayAddress,
    decimal Latitude,
    decimal Longitude,
    string Source);

public record CallbackVerificationInput(
    int RequestId,
    string Outcome,
    string? DisasterType,
    int? AffectedPeopleCount,
    string? Notes);

public record CallbackVerificationResult(
    bool Success,
    string Message);

public record ManualSupplyAdditionItem(
    int SupplyItemId,
    int Quantity);

public record ManualFieldAssessmentInput(
    int RequestId,
    byte UrgencyLevel,
    string? DisasterType,
    int? AffectedPeopleCount,
    string? Notes,
    bool AutoAllocateAndCreateVoucher,
    List<ManualSupplyAdditionItem> Items);

public interface IEmergencyDispatchService
{
    Task<EmergencyDispatchResponse> TriggerEmergencyAsync(
        EmergencyTriggerRequest input,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<List<NearbyWarehouseDto>> GetNearbyWarehousesAsync(
        decimal? lat,
        decimal? lng,
        CancellationToken cancellationToken = default);

    Task<List<EmergencyRequestSummaryDto>> GetRecentRequestsAsync(
        int take = 20,
        CancellationToken cancellationToken = default);

    Task<EmergencyDispatchResponse?> GetRequestDispatchDetailAsync(
        int requestId,
        CancellationToken cancellationToken = default);

    Task<ResolvedLocationDto> ResolveLocationAsync(
        decimal? lat,
        decimal? lng,
        CancellationToken cancellationToken = default);

    Task<CallbackVerificationResult> ProcessCallbackUpdateAsync(
        CallbackVerificationInput input,
        int actorUserId,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<CallbackVerificationResult> ProcessManualFieldAssessmentAsync(
        ManualFieldAssessmentInput input,
        int actorUserId,
        string? ipAddress,
        CancellationToken cancellationToken = default);
}
