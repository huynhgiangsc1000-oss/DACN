class AllocationLine {
  final int allocationItemId;
  final int supplyItemId;
  final String itemName;
  final String unit;
  final String batchCode;
  final int warehouseId;
  final String warehouseName;
  final int allocatedQty;
  final int issuedQty;

  const AllocationLine({
    required this.allocationItemId,
    required this.supplyItemId,
    required this.itemName,
    required this.unit,
    required this.batchCode,
    required this.warehouseId,
    required this.warehouseName,
    required this.allocatedQty,
    required this.issuedQty,
  });

  factory AllocationLine.fromJson(Map<String, dynamic> json) {
    return AllocationLine(
      allocationItemId: (json['allocationItemId'] as num?)?.toInt() ?? 0,
      supplyItemId: (json['supplyItemId'] as num?)?.toInt() ?? 0,
      itemName: json['itemName']?.toString() ?? '',
      unit: json['unit']?.toString() ?? '',
      batchCode: json['batchCode']?.toString() ?? '',
      warehouseId: (json['warehouseId'] as num?)?.toInt() ?? 0,
      warehouseName: json['warehouseName']?.toString() ?? '',
      allocatedQty: (json['allocatedQty'] as num?)?.toInt() ?? 0,
      issuedQty: (json['issuedQty'] as num?)?.toInt() ?? 0,
    );
  }
}

class PendingAllocation {
  final int allocationId;
  final String allocationCode;
  final int requestId;
  final String requestCode;
  final String areaName;
  final String disasterType;
  final int urgencyLevel;
  final String? note;
  final List<AllocationLine> items;

  const PendingAllocation({
    required this.allocationId,
    required this.allocationCode,
    required this.requestId,
    required this.requestCode,
    required this.areaName,
    required this.disasterType,
    required this.urgencyLevel,
    required this.note,
    required this.items,
  });

  factory PendingAllocation.fromJson(Map<String, dynamic> json) {
    final raw = (json['items'] as List<dynamic>?) ?? const [];
    return PendingAllocation(
      allocationId: (json['allocationId'] as num?)?.toInt() ?? 0,
      allocationCode: json['allocationCode']?.toString() ?? '',
      requestId: (json['requestId'] as num?)?.toInt() ?? 0,
      requestCode: json['requestCode']?.toString() ?? '',
      areaName: json['areaName']?.toString() ?? '',
      disasterType: json['disasterType']?.toString() ?? '',
      urgencyLevel: (json['urgencyLevel'] as num?)?.toInt() ?? 2,
      note: json['note']?.toString(),
      items: raw
          .map((e) => AllocationLine.fromJson(e as Map<String, dynamic>))
          .toList(),
    );
  }
}

class IssueVoucherItem {
  final int issueItemId;
  final int supplyItemId;
  final String itemName;
  final String unit;
  final String batchCode;
  final int plannedQty;
  final int actualIssuedQty;

  const IssueVoucherItem({
    required this.issueItemId,
    required this.supplyItemId,
    required this.itemName,
    required this.unit,
    required this.batchCode,
    required this.plannedQty,
    required this.actualIssuedQty,
  });

  factory IssueVoucherItem.fromJson(Map<String, dynamic> json) {
    return IssueVoucherItem(
      issueItemId: (json['issueItemId'] as num?)?.toInt() ?? 0,
      supplyItemId: (json['supplyItemId'] as num?)?.toInt() ?? 0,
      itemName: json['itemName']?.toString() ?? '',
      unit: json['unit']?.toString() ?? '',
      batchCode: json['batchCode']?.toString() ?? '',
      plannedQty: (json['plannedQty'] as num?)?.toInt() ?? 0,
      actualIssuedQty: (json['actualIssuedQty'] as num?)?.toInt() ?? 0,
    );
  }
}

class IssueVoucher {
  final int voucherId;
  final String voucherCode;
  final int allocationId;
  final String allocationCode;
  final String requestCode;
  final String areaName;
  final int warehouseId;
  final String warehouseName;
  final String status;
  final List<IssueVoucherItem> items;

  const IssueVoucher({
    required this.voucherId,
    required this.voucherCode,
    required this.allocationId,
    required this.allocationCode,
    required this.requestCode,
    required this.areaName,
    required this.warehouseId,
    required this.warehouseName,
    required this.status,
    required this.items,
  });

  factory IssueVoucher.fromJson(Map<String, dynamic> json) {
    final raw = (json['items'] as List<dynamic>?) ?? const [];
    return IssueVoucher(
      voucherId: (json['voucherId'] as num?)?.toInt() ?? 0,
      voucherCode: json['voucherCode']?.toString() ?? '',
      allocationId: (json['allocationId'] as num?)?.toInt() ?? 0,
      allocationCode: json['allocationCode']?.toString() ?? '',
      requestCode: json['requestCode']?.toString() ?? '',
      areaName: json['areaName']?.toString() ?? '',
      warehouseId: (json['warehouseId'] as num?)?.toInt() ?? 0,
      warehouseName: json['warehouseName']?.toString() ?? '',
      status: json['status']?.toString() ?? '',
      items: raw
          .map((e) => IssueVoucherItem.fromJson(e as Map<String, dynamic>))
          .toList(),
    );
  }
}

class WarehouseQueueData {
  final List<PendingAllocation> pendingAllocations;
  final List<IssueVoucher> openVouchers;

  const WarehouseQueueData({
    required this.pendingAllocations,
    required this.openVouchers,
  });

  factory WarehouseQueueData.fromJson(Map<String, dynamic> json) {
    final allocs = (json['pendingAllocations'] as List<dynamic>?) ?? const [];
    final vouchers = (json['openVouchers'] as List<dynamic>?) ?? const [];
    return WarehouseQueueData(
      pendingAllocations: allocs
          .map((e) => PendingAllocation.fromJson(e as Map<String, dynamic>))
          .toList(),
      openVouchers: vouchers
          .map((e) => IssueVoucher.fromJson(e as Map<String, dynamic>))
          .toList(),
    );
  }
}

class ReadyVoucherItem {
  final int supplyItemId;
  final String itemName;
  final String unit;
  final int actualIssuedQty;

  const ReadyVoucherItem({
    required this.supplyItemId,
    required this.itemName,
    required this.unit,
    required this.actualIssuedQty,
  });

  factory ReadyVoucherItem.fromJson(Map<String, dynamic> json) {
    return ReadyVoucherItem(
      supplyItemId: (json['supplyItemId'] as num?)?.toInt() ?? 0,
      itemName: json['itemName']?.toString() ?? '',
      unit: json['unit']?.toString() ?? '',
      actualIssuedQty: (json['actualIssuedQty'] as num?)?.toInt() ?? 0,
    );
  }
}

class ReadyVoucherForDelivery {
  final int voucherId;
  final String voucherCode;
  final String warehouseName;
  final int requestId;
  final String requestCode;
  final String areaName;
  final String addressDetail;
  final String contactName;
  final String contactPhone;
  final String disasterType;
  final int urgencyLevel;
  final String googleMapsDirUrl;
  final List<ReadyVoucherItem> items;

  const ReadyVoucherForDelivery({
    required this.voucherId,
    required this.voucherCode,
    required this.warehouseName,
    required this.requestId,
    required this.requestCode,
    required this.areaName,
    required this.addressDetail,
    required this.contactName,
    required this.contactPhone,
    required this.disasterType,
    required this.urgencyLevel,
    required this.googleMapsDirUrl,
    required this.items,
  });

  factory ReadyVoucherForDelivery.fromJson(Map<String, dynamic> json) {
    final raw = (json['items'] as List<dynamic>?) ?? const [];
    return ReadyVoucherForDelivery(
      voucherId: (json['voucherId'] as num?)?.toInt() ?? 0,
      voucherCode: json['voucherCode']?.toString() ?? '',
      warehouseName: json['warehouseName']?.toString() ?? '',
      requestId: (json['requestId'] as num?)?.toInt() ?? 0,
      requestCode: json['requestCode']?.toString() ?? '',
      areaName: json['areaName']?.toString() ?? '',
      addressDetail: json['addressDetail']?.toString() ?? '',
      contactName: json['contactName']?.toString() ?? '',
      contactPhone: json['contactPhone']?.toString() ?? '',
      disasterType: json['disasterType']?.toString() ?? '',
      urgencyLevel: (json['urgencyLevel'] as num?)?.toInt() ?? 2,
      googleMapsDirUrl: json['googleMapsDirUrl']?.toString() ?? '',
      items: raw
          .map((e) => ReadyVoucherItem.fromJson(e as Map<String, dynamic>))
          .toList(),
    );
  }
}

class DeliveryLineDto {
  final int deliveryItemId;
  final int supplyItemId;
  final String itemName;
  final String unit;
  final String batchCode;
  final int issuedQty;
  final int deliveredQty;
  final int damagedQty;
  final int? receivedQty;

  const DeliveryLineDto({
    required this.deliveryItemId,
    required this.supplyItemId,
    required this.itemName,
    required this.unit,
    required this.batchCode,
    required this.issuedQty,
    required this.deliveredQty,
    required this.damagedQty,
    required this.receivedQty,
  });

  factory DeliveryLineDto.fromJson(Map<String, dynamic> json) {
    return DeliveryLineDto(
      deliveryItemId: (json['deliveryItemId'] as num?)?.toInt() ?? 0,
      supplyItemId: (json['supplyItemId'] as num?)?.toInt() ?? 0,
      itemName: json['itemName']?.toString() ?? '',
      unit: json['unit']?.toString() ?? '',
      batchCode: json['batchCode']?.toString() ?? '',
      issuedQty: (json['issuedQty'] as num?)?.toInt() ?? 0,
      deliveredQty: (json['deliveredQty'] as num?)?.toInt() ?? 0,
      damagedQty: (json['damagedQty'] as num?)?.toInt() ?? 0,
      receivedQty: (json['receivedQty'] as num?)?.toInt(),
    );
  }
}

class DeliveryOrderDto {
  final int deliveryOrderId;
  final String deliveryCode;
  final String status;
  final bool confirmedByRequester;
  final String? failureOrPartialReason;
  final String voucherCode;
  final String warehouseName;
  final int requestId;
  final String requestCode;
  final String areaName;
  final String addressDetail;
  final String contactName;
  final String contactPhone;
  final int urgencyLevel;
  final String googleMapsDirUrl;
  final List<DeliveryLineDto> items;

  const DeliveryOrderDto({
    required this.deliveryOrderId,
    required this.deliveryCode,
    required this.status,
    required this.confirmedByRequester,
    required this.failureOrPartialReason,
    required this.voucherCode,
    required this.warehouseName,
    required this.requestId,
    required this.requestCode,
    required this.areaName,
    required this.addressDetail,
    required this.contactName,
    required this.contactPhone,
    required this.urgencyLevel,
    required this.googleMapsDirUrl,
    required this.items,
  });

  factory DeliveryOrderDto.fromJson(Map<String, dynamic> json) {
    final raw = (json['items'] as List<dynamic>?) ?? const [];
    return DeliveryOrderDto(
      deliveryOrderId: (json['deliveryOrderId'] as num?)?.toInt() ?? 0,
      deliveryCode: json['deliveryCode']?.toString() ?? '',
      status: json['status']?.toString() ?? '',
      confirmedByRequester: json['confirmedByRequester'] == true,
      failureOrPartialReason: json['failureOrPartialReason']?.toString(),
      voucherCode: json['voucherCode']?.toString() ?? '',
      warehouseName: json['warehouseName']?.toString() ?? '',
      requestId: (json['requestId'] as num?)?.toInt() ?? 0,
      requestCode: json['requestCode']?.toString() ?? '',
      areaName: json['areaName']?.toString() ?? '',
      addressDetail: json['addressDetail']?.toString() ?? '',
      contactName: json['contactName']?.toString() ?? '',
      contactPhone: json['contactPhone']?.toString() ?? '',
      urgencyLevel: (json['urgencyLevel'] as num?)?.toInt() ?? 2,
      googleMapsDirUrl: json['googleMapsDirUrl']?.toString() ?? '',
      items: raw
          .map((e) => DeliveryLineDto.fromJson(e as Map<String, dynamic>))
          .toList(),
    );
  }
}

class DeliveryBoardData {
  final List<ReadyVoucherForDelivery> readyVouchers;
  final List<DeliveryOrderDto> activeDeliveries;

  const DeliveryBoardData({
    required this.readyVouchers,
    required this.activeDeliveries,
  });

  factory DeliveryBoardData.fromJson(Map<String, dynamic> json) {
    final ready = (json['readyVouchers'] as List<dynamic>?) ?? const [];
    final active = (json['activeDeliveries'] as List<dynamic>?) ?? const [];
    return DeliveryBoardData(
      readyVouchers: ready
          .map((e) => ReadyVoucherForDelivery.fromJson(e as Map<String, dynamic>))
          .toList(),
      activeDeliveries: active
          .map((e) => DeliveryOrderDto.fromJson(e as Map<String, dynamic>))
          .toList(),
    );
  }
}

class SlaBreachItem {
  final int requestId;
  final String requestCode;
  final String areaName;
  final String disasterType;
  final int urgencyLevel;
  final String status;
  final int elapsedMinutes;
  final int slaLimitMinutes;
  final int overdueMinutes;
  final DateTime createdAt;

  const SlaBreachItem({
    required this.requestId,
    required this.requestCode,
    required this.areaName,
    required this.disasterType,
    required this.urgencyLevel,
    required this.status,
    required this.elapsedMinutes,
    required this.slaLimitMinutes,
    required this.overdueMinutes,
    required this.createdAt,
  });

  factory SlaBreachItem.fromJson(Map<String, dynamic> json) {
    return SlaBreachItem(
      requestId: (json['requestId'] as num?)?.toInt() ?? 0,
      requestCode: json['requestCode']?.toString() ?? '',
      areaName: json['areaName']?.toString() ?? '',
      disasterType: json['disasterType']?.toString() ?? '',
      urgencyLevel: (json['urgencyLevel'] as num?)?.toInt() ?? 2,
      status: json['status']?.toString() ?? '',
      elapsedMinutes: (json['elapsedMinutes'] as num?)?.toInt() ?? 0,
      slaLimitMinutes: (json['slaLimitMinutes'] as num?)?.toInt() ?? 0,
      overdueMinutes: (json['overdueMinutes'] as num?)?.toInt() ?? 0,
      createdAt: DateTime.tryParse(json['createdAt']?.toString() ?? '') ??
          DateTime.now(),
    );
  }
}

class WarehouseTransferProposal {
  final int transferId;
  final String transferCode;
  final int fromWarehouseId;
  final String fromWarehouseCode;
  final String fromWarehouseName;
  final int toWarehouseId;
  final String toWarehouseCode;
  final String toWarehouseName;
  final int supplyItemId;
  final String itemCode;
  final String itemName;
  final String unit;
  final int quantity;
  final String reason;
  final double distanceKm;
  final String status;
  final DateTime createdAt;
  final DateTime? executedAt;

  const WarehouseTransferProposal({
    required this.transferId,
    required this.transferCode,
    required this.fromWarehouseId,
    required this.fromWarehouseCode,
    required this.fromWarehouseName,
    required this.toWarehouseId,
    required this.toWarehouseCode,
    required this.toWarehouseName,
    required this.supplyItemId,
    required this.itemCode,
    required this.itemName,
    required this.unit,
    required this.quantity,
    required this.reason,
    required this.distanceKm,
    required this.status,
    required this.createdAt,
    required this.executedAt,
  });

  factory WarehouseTransferProposal.fromJson(Map<String, dynamic> json) {
    return WarehouseTransferProposal(
      transferId: (json['transferId'] as num?)?.toInt() ?? 0,
      transferCode: json['transferCode']?.toString() ?? '',
      fromWarehouseId: (json['fromWarehouseId'] as num?)?.toInt() ?? 0,
      fromWarehouseCode: json['fromWarehouseCode']?.toString() ?? '',
      fromWarehouseName: json['fromWarehouseName']?.toString() ?? '',
      toWarehouseId: (json['toWarehouseId'] as num?)?.toInt() ?? 0,
      toWarehouseCode: json['toWarehouseCode']?.toString() ?? '',
      toWarehouseName: json['toWarehouseName']?.toString() ?? '',
      supplyItemId: (json['supplyItemId'] as num?)?.toInt() ?? 0,
      itemCode: json['itemCode']?.toString() ?? '',
      itemName: json['itemName']?.toString() ?? '',
      unit: json['unit']?.toString() ?? '',
      quantity: (json['quantity'] as num?)?.toInt() ?? 0,
      reason: json['reason']?.toString() ?? '',
      distanceKm: (json['distanceKm'] as num?)?.toDouble() ?? 0,
      status: json['status']?.toString() ?? 'PROPOSED',
      createdAt: DateTime.tryParse(json['createdAt']?.toString() ?? '') ??
          DateTime.now(),
      executedAt: json['executedAt'] != null
          ? DateTime.tryParse(json['executedAt'].toString())
          : null,
    );
  }
}

class HotspotRequestSummary {
  final int requestId;
  final String requestCode;
  final String areaName;
  final String disasterType;
  final int affectedPeopleCount;
  final int urgencyLevel;
  final String status;

  const HotspotRequestSummary({
    required this.requestId,
    required this.requestCode,
    required this.areaName,
    required this.disasterType,
    required this.affectedPeopleCount,
    required this.urgencyLevel,
    required this.status,
  });

  factory HotspotRequestSummary.fromJson(Map<String, dynamic> json) {
    return HotspotRequestSummary(
      requestId: (json['requestId'] as num?)?.toInt() ?? 0,
      requestCode: json['requestCode']?.toString() ?? '',
      areaName: json['areaName']?.toString() ?? '',
      disasterType: json['disasterType']?.toString() ?? '',
      affectedPeopleCount: (json['affectedPeopleCount'] as num?)?.toInt() ?? 0,
      urgencyLevel: (json['urgencyLevel'] as num?)?.toInt() ?? 2,
      status: json['status']?.toString() ?? '',
    );
  }
}

class HotspotCluster {
  final String clusterKey;
  final String centerAreaName;
  final double centerLat;
  final double centerLng;
  final int requestCount;
  final int totalAffectedPeople;
  final int maxUrgencyLevel;
  final double radiusKm;
  final List<HotspotRequestSummary> requests;
  final String consolidationSuggestion;

  const HotspotCluster({
    required this.clusterKey,
    required this.centerAreaName,
    required this.centerLat,
    required this.centerLng,
    required this.requestCount,
    required this.totalAffectedPeople,
    required this.maxUrgencyLevel,
    required this.radiusKm,
    required this.requests,
    required this.consolidationSuggestion,
  });

  factory HotspotCluster.fromJson(Map<String, dynamic> json) {
    final rawReqs = (json['requests'] as List<dynamic>?) ?? const [];
    return HotspotCluster(
      clusterKey: json['clusterKey']?.toString() ?? '',
      centerAreaName: json['centerAreaName']?.toString() ?? '',
      centerLat: (json['centerLat'] as num?)?.toDouble() ?? 0,
      centerLng: (json['centerLng'] as num?)?.toDouble() ?? 0,
      requestCount: (json['requestCount'] as num?)?.toInt() ?? 0,
      totalAffectedPeople: (json['totalAffectedPeople'] as num?)?.toInt() ?? 0,
      maxUrgencyLevel: (json['maxUrgencyLevel'] as num?)?.toInt() ?? 2,
      radiusKm: (json['radiusKm'] as num?)?.toDouble() ?? 2.0,
      requests: rawReqs
          .map((e) => HotspotRequestSummary.fromJson(e as Map<String, dynamic>))
          .toList(),
      consolidationSuggestion:
          json['consolidationSuggestion']?.toString() ?? '',
    );
  }
}

class AutomationOverview {
  final DateTime generatedAt;
  final int slaBreachCount;
  final int proposedTransferCount;
  final int hotspotClusterCount;
  final List<SlaBreachItem> slaBreaches;
  final List<WarehouseTransferProposal> transferProposals;
  final List<HotspotCluster> hotspotClusters;

  const AutomationOverview({
    required this.generatedAt,
    required this.slaBreachCount,
    required this.proposedTransferCount,
    required this.hotspotClusterCount,
    required this.slaBreaches,
    required this.transferProposals,
    required this.hotspotClusters,
  });

  factory AutomationOverview.fromJson(Map<String, dynamic> json) {
    final rawSla = (json['slaBreaches'] as List<dynamic>?) ?? const [];
    final rawTransfers =
        (json['transferProposals'] as List<dynamic>?) ?? const [];
    final rawHotspots = (json['hotspotClusters'] as List<dynamic>?) ?? const [];
    return AutomationOverview(
      generatedAt: DateTime.tryParse(json['generatedAt']?.toString() ?? '') ??
          DateTime.now(),
      slaBreachCount: (json['slaBreachCount'] as num?)?.toInt() ?? 0,
      proposedTransferCount:
          (json['proposedTransferCount'] as num?)?.toInt() ?? 0,
      hotspotClusterCount: (json['hotspotClusterCount'] as num?)?.toInt() ?? 0,
      slaBreaches: rawSla
          .map((e) => SlaBreachItem.fromJson(e as Map<String, dynamic>))
          .toList(),
      transferProposals: rawTransfers
          .map((e) =>
              WarehouseTransferProposal.fromJson(e as Map<String, dynamic>))
          .toList(),
      hotspotClusters: rawHotspots
          .map((e) => HotspotCluster.fromJson(e as Map<String, dynamic>))
          .toList(),
    );
  }
}

class AutomationScanResult {
  final DateTime scannedAt;
  final int newSlaAlertsCreated;
  final int newTransferProposalsCreated;
  final int activeSlaBreachCount;
  final int activeHotspotCount;
  final String summary;

  const AutomationScanResult({
    required this.scannedAt,
    required this.newSlaAlertsCreated,
    required this.newTransferProposalsCreated,
    required this.activeSlaBreachCount,
    required this.activeHotspotCount,
    required this.summary,
  });

  factory AutomationScanResult.fromJson(Map<String, dynamic> json) {
    return AutomationScanResult(
      scannedAt: DateTime.tryParse(json['scannedAt']?.toString() ?? '') ??
          DateTime.now(),
      newSlaAlertsCreated: (json['newSlaAlertsCreated'] as num?)?.toInt() ?? 0,
      newTransferProposalsCreated:
          (json['newTransferProposalsCreated'] as num?)?.toInt() ?? 0,
      activeSlaBreachCount:
          (json['activeSlaBreachCount'] as num?)?.toInt() ?? 0,
      activeHotspotCount: (json['activeHotspotCount'] as num?)?.toInt() ?? 0,
      summary: json['summary']?.toString() ?? '',
    );
  }
}
