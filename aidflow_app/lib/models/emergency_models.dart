class EmergencyStatus {
  final String status;
  final String hotlineNumber;
  final int totalWarehouses;
  final int totalAvailableUnits;
  final int totalSafetyReserveUnits;
  final int totalRequests;

  const EmergencyStatus({
    required this.status,
    required this.hotlineNumber,
    required this.totalWarehouses,
    required this.totalAvailableUnits,
    required this.totalSafetyReserveUnits,
    required this.totalRequests,
  });

  factory EmergencyStatus.fromJson(Map<String, dynamic> json) {
    return EmergencyStatus(
      status: json['status']?.toString() ?? 'ok',
      hotlineNumber: json['hotlineNumber']?.toString() ?? '112',
      totalWarehouses: (json['totalWarehouses'] as num?)?.toInt() ?? 0,
      totalAvailableUnits: (json['totalAvailableUnits'] as num?)?.toInt() ?? 0,
      totalSafetyReserveUnits:
          (json['totalSafetyReserveUnits'] as num?)?.toInt() ?? 0,
      totalRequests: (json['totalRequests'] as num?)?.toInt() ?? 0,
    );
  }
}

class AiEquipmentItem {
  final int? supplyItemId;
  final String name;
  final String category;
  final String priority;
  final int recommendedQty;
  final String unit;
  final int inStockQty;
  final int safetyReserveQty;
  final int shortageQty;
  final String status;
  final String reason;

  const AiEquipmentItem({
    required this.supplyItemId,
    required this.name,
    required this.category,
    required this.priority,
    required this.recommendedQty,
    required this.unit,
    required this.inStockQty,
    required this.safetyReserveQty,
    required this.shortageQty,
    required this.status,
    required this.reason,
  });

  factory AiEquipmentItem.fromJson(Map<String, dynamic> json) {
    return AiEquipmentItem(
      supplyItemId: (json['supplyItemId'] as num?)?.toInt(),
      name: json['name']?.toString() ?? '',
      category: json['category']?.toString() ?? '',
      priority: json['priority']?.toString() ?? '',
      recommendedQty: (json['recommendedQty'] as num?)?.toInt() ?? 0,
      unit: json['unit']?.toString() ?? '',
      inStockQty: (json['inStockQty'] as num?)?.toInt() ?? 0,
      safetyReserveQty: (json['safetyReserveQty'] as num?)?.toInt() ?? 0,
      shortageQty: (json['shortageQty'] as num?)?.toInt() ?? 0,
      status: json['status']?.toString() ?? '',
      reason: json['reason']?.toString() ?? '',
    );
  }
}

class AllocatedItem {
  final int supplyItemId;
  final String itemName;
  final String unit;
  final String batchCode;
  final int allocatedQty;
  final int fromSafetyReserveQty;

  const AllocatedItem({
    required this.supplyItemId,
    required this.itemName,
    required this.unit,
    required this.batchCode,
    required this.allocatedQty,
    required this.fromSafetyReserveQty,
  });

  factory AllocatedItem.fromJson(Map<String, dynamic> json) {
    return AllocatedItem(
      supplyItemId: (json['supplyItemId'] as num?)?.toInt() ?? 0,
      itemName: json['itemName']?.toString() ?? '',
      unit: json['unit']?.toString() ?? '',
      batchCode: json['batchCode']?.toString() ?? '',
      allocatedQty: (json['allocatedQty'] as num?)?.toInt() ?? 0,
      fromSafetyReserveQty:
          (json['fromSafetyReserveQty'] as num?)?.toInt() ?? 0,
    );
  }
}

class DispatchedWarehouse {
  final int warehouseId;
  final String warehouseCode;
  final String warehouseName;
  final String address;
  final double latitude;
  final double longitude;
  final double distanceKm;
  final String googleMapsDirUrl;
  final List<AllocatedItem> items;
  final String? managerName;
  final String? managerPhone;

  const DispatchedWarehouse({
    required this.warehouseId,
    required this.warehouseCode,
    required this.warehouseName,
    required this.address,
    required this.latitude,
    required this.longitude,
    required this.distanceKm,
    required this.googleMapsDirUrl,
    required this.items,
    this.managerName,
    this.managerPhone,
  });

  factory DispatchedWarehouse.fromJson(Map<String, dynamic> json) {
    final rawItems = (json['items'] as List<dynamic>?) ?? const [];
    return DispatchedWarehouse(
      warehouseId: (json['warehouseId'] as num?)?.toInt() ?? 0,
      warehouseCode: json['warehouseCode']?.toString() ?? '',
      warehouseName: json['warehouseName']?.toString() ?? '',
      address: json['address']?.toString() ?? '',
      latitude: (json['latitude'] as num?)?.toDouble() ?? 0,
      longitude: (json['longitude'] as num?)?.toDouble() ?? 0,
      distanceKm: (json['distanceKm'] as num?)?.toDouble() ?? 0,
      googleMapsDirUrl: json['googleMapsDirUrl']?.toString() ?? '',
      items: rawItems
          .map((e) => AllocatedItem.fromJson(e as Map<String, dynamic>))
          .toList(),
      managerName: json['managerName']?.toString(),
      managerPhone: json['managerPhone']?.toString(),
    );
  }
}

class UnfulfilledItem {
  final String itemName;
  final String unit;
  final int neededQty;
  final int missingQty;
  final String reason;

  const UnfulfilledItem({
    required this.itemName,
    required this.unit,
    required this.neededQty,
    required this.missingQty,
    required this.reason,
  });

  factory UnfulfilledItem.fromJson(Map<String, dynamic> json) {
    return UnfulfilledItem(
      itemName: json['itemName']?.toString() ?? '',
      unit: json['unit']?.toString() ?? '',
      neededQty: (json['neededQty'] as num?)?.toInt() ?? 0,
      missingQty: (json['missingQty'] as num?)?.toInt() ?? 0,
      reason: json['reason']?.toString() ?? '',
    );
  }
}

class EmergencyDispatchResult {
  final int requestId;
  final String requestCode;
  final String channel;
  final String status;
  final String areaName;
  final double latitude;
  final double longitude;
  final int dangerLevel;
  final String dangerLabel;
  final int riskScore;
  final String aiSource;
  final String aiSuggestion;
  final String aiRationale;
  final String safetyReserveAdvice;
  final String? allocationCode;
  final DateTime createdAt;
  final List<AiEquipmentItem> requiredEquipment;
  final List<DispatchedWarehouse> dispatchedWarehouses;
  final List<UnfulfilledItem> unfulfilledItems;
  final String? hotspotWarning;
  final int autoTransferProposalsCreated;

  const EmergencyDispatchResult({
    required this.requestId,
    required this.requestCode,
    required this.channel,
    required this.status,
    required this.areaName,
    required this.latitude,
    required this.longitude,
    required this.dangerLevel,
    required this.dangerLabel,
    required this.riskScore,
    required this.aiSource,
    required this.aiSuggestion,
    required this.aiRationale,
    required this.safetyReserveAdvice,
    required this.allocationCode,
    required this.createdAt,
    required this.requiredEquipment,
    required this.dispatchedWarehouses,
    required this.unfulfilledItems,
    this.hotspotWarning,
    this.autoTransferProposalsCreated = 0,
  });

  factory EmergencyDispatchResult.fromJson(Map<String, dynamic> json) {
    final rawEq = (json['requiredEquipment'] as List<dynamic>?) ?? const [];
    final rawWh =
        (json['dispatchedWarehouses'] as List<dynamic>?) ?? const [];
    final rawUnf = (json['unfulfilledItems'] as List<dynamic>?) ?? const [];
    return EmergencyDispatchResult(
      requestId: (json['requestId'] as num?)?.toInt() ?? 0,
      requestCode: json['requestCode']?.toString() ?? '',
      channel: json['channel']?.toString() ?? 'APP_SOS',
      status: json['status']?.toString() ?? '',
      areaName: json['areaName']?.toString() ?? '',
      latitude: (json['latitude'] as num?)?.toDouble() ?? 0,
      longitude: (json['longitude'] as num?)?.toDouble() ?? 0,
      dangerLevel: (json['dangerLevel'] as num?)?.toInt() ?? 3,
      dangerLabel: json['dangerLabel']?.toString() ?? 'Cao',
      riskScore: (json['riskScore'] as num?)?.toInt() ?? 60,
      aiSource: json['aiSource']?.toString() ?? '',
      aiSuggestion: json['aiSuggestion']?.toString() ?? '',
      aiRationale: json['aiRationale']?.toString() ?? '',
      safetyReserveAdvice: json['safetyReserveAdvice']?.toString() ?? '',
      allocationCode: json['allocationCode']?.toString(),
      createdAt: DateTime.tryParse(json['createdAt']?.toString() ?? '') ??
          DateTime.now(),
      requiredEquipment: rawEq
          .map((e) => AiEquipmentItem.fromJson(e as Map<String, dynamic>))
          .toList(),
      dispatchedWarehouses: rawWh
          .map((e) => DispatchedWarehouse.fromJson(e as Map<String, dynamic>))
          .toList(),
      unfulfilledItems: rawUnf
          .map((e) => UnfulfilledItem.fromJson(e as Map<String, dynamic>))
          .toList(),
      hotspotWarning: json['hotspotWarning']?.toString(),
      autoTransferProposalsCreated:
          (json['autoTransferProposalsCreated'] as num?)?.toInt() ?? 0,
    );
  }
}

class WarehouseStockItem {
  final String itemCode;
  final String itemName;
  final String unit;
  final int availableQty;
  final int safetyReserveQty;

  const WarehouseStockItem({
    required this.itemCode,
    required this.itemName,
    required this.unit,
    required this.availableQty,
    required this.safetyReserveQty,
  });

  factory WarehouseStockItem.fromJson(Map<String, dynamic> json) {
    return WarehouseStockItem(
      itemCode: json['itemCode']?.toString() ?? '',
      itemName: json['itemName']?.toString() ?? '',
      unit: json['unit']?.toString() ?? '',
      availableQty: (json['availableQty'] as num?)?.toInt() ?? 0,
      safetyReserveQty: (json['safetyReserveQty'] as num?)?.toInt() ?? 0,
    );
  }
}

class NearbyWarehouse {
  final int warehouseId;
  final String warehouseCode;
  final String warehouseName;
  final String areaName;
  final String address;
  final double latitude;
  final double longitude;
  final double? distanceKm;
  final int totalAvailable;
  final int totalSafetyReserve;
  final String googleMapsUrl;
  final List<WarehouseStockItem> items;

  const NearbyWarehouse({
    required this.warehouseId,
    required this.warehouseCode,
    required this.warehouseName,
    required this.areaName,
    required this.address,
    required this.latitude,
    required this.longitude,
    required this.distanceKm,
    required this.totalAvailable,
    required this.totalSafetyReserve,
    required this.googleMapsUrl,
    required this.items,
  });

  factory NearbyWarehouse.fromJson(Map<String, dynamic> json) {
    final rawItems = (json['items'] as List<dynamic>?) ?? const [];
    return NearbyWarehouse(
      warehouseId: (json['warehouseId'] as num?)?.toInt() ?? 0,
      warehouseCode: json['warehouseCode']?.toString() ?? '',
      warehouseName: json['warehouseName']?.toString() ?? '',
      areaName: json['areaName']?.toString() ?? '',
      address: json['address']?.toString() ?? '',
      latitude: (json['latitude'] as num?)?.toDouble() ?? 0,
      longitude: (json['longitude'] as num?)?.toDouble() ?? 0,
      distanceKm: (json['distanceKm'] as num?)?.toDouble(),
      totalAvailable: (json['totalAvailable'] as num?)?.toInt() ?? 0,
      totalSafetyReserve: (json['totalSafetyReserve'] as num?)?.toInt() ?? 0,
      googleMapsUrl: json['googleMapsUrl']?.toString() ?? '',
      items: rawItems
          .map((e) => WarehouseStockItem.fromJson(e as Map<String, dynamic>))
          .toList(),
    );
  }
}

class EmergencyRequestSummary {
  final int requestId;
  final String requestCode;
  final String areaName;
  final String disasterType;
  final int affectedPeopleCount;
  final int urgencyLevel;
  final String status;
  final double? latitude;
  final double? longitude;
  final DateTime createdAt;

  const EmergencyRequestSummary({
    required this.requestId,
    required this.requestCode,
    required this.areaName,
    required this.disasterType,
    required this.affectedPeopleCount,
    required this.urgencyLevel,
    required this.status,
    required this.latitude,
    required this.longitude,
    required this.createdAt,
  });

  factory EmergencyRequestSummary.fromJson(Map<String, dynamic> json) {
    return EmergencyRequestSummary(
      requestId: (json['requestId'] as num?)?.toInt() ?? 0,
      requestCode: json['requestCode']?.toString() ?? '',
      areaName: json['areaName']?.toString() ?? '',
      disasterType: json['disasterType']?.toString() ?? '',
      affectedPeopleCount: (json['affectedPeopleCount'] as num?)?.toInt() ?? 0,
      urgencyLevel: (json['urgencyLevel'] as num?)?.toInt() ?? 2,
      status: json['status']?.toString() ?? '',
      latitude: (json['latitude'] as num?)?.toDouble(),
      longitude: (json['longitude'] as num?)?.toDouble(),
      createdAt: DateTime.tryParse(json['createdAt']?.toString() ?? '') ??
          DateTime.now(),
    );
  }
}
