import 'dart:convert';
import 'package:flutter/foundation.dart';
import 'package:http/http.dart' as http;
import 'package:shared_preferences/shared_preferences.dart';
import '../models/emergency_models.dart';
import '../models/ops_models.dart';

class AidFlowApiService {
  static const _keyBaseUrl = 'aidflow_base_url';
  static const _keyHotline = 'aidflow_hotline';
  static const _keyProfileName = 'aidflow_profile_name';
  static const _keyProfilePhone = 'aidflow_profile_phone';
  static const _keyProfileNote = 'aidflow_profile_note';
  static const _keyProfileSaved = 'aidflow_profile_saved';

  static String get defaultBaseUrl {
    if (kIsWeb) {
      return 'http://localhost:5253';
    }
    return 'http://192.168.101.57:5253';
  }

  String _baseUrl = defaultBaseUrl;
  String _hotlineNumber = '112';
  String _profileName = '';
  String _profilePhone = '';
  String _profileNote = '';
  bool _hasSavedProfile = false;

  String get baseUrl => _baseUrl;
  String get hotlineNumber => _hotlineNumber;
  String get profileName => _profileName;
  String get profilePhone => _profilePhone;
  String get profileNote => _profileNote;
  bool get hasSavedProfile => _hasSavedProfile;

  Future<void> init() async {
    final prefs = await SharedPreferences.getInstance();
    _baseUrl = prefs.getString(_keyBaseUrl) ?? defaultBaseUrl;
    _hotlineNumber = prefs.getString(_keyHotline) ?? '112';
    _profileName = prefs.getString(_keyProfileName) ?? '';
    _profilePhone = prefs.getString(_keyProfilePhone) ?? '';
    _profileNote = prefs.getString(_keyProfileNote) ?? '';
    _hasSavedProfile = prefs.getBool(_keyProfileSaved) ??
        (_profilePhone.isNotEmpty || _profileName.isNotEmpty);
  }

  Future<void> saveEmergencyProfile({
    required String name,
    required String phone,
    String note = '',
  }) async {
    final cleanName = name.trim();
    final cleanPhone = phone.trim();
    final cleanNote = note.trim();
    final hasSaved = cleanPhone.isNotEmpty || cleanName.isNotEmpty;

    final prefs = await SharedPreferences.getInstance();
    await prefs.setString(_keyProfileName, cleanName);
    await prefs.setString(_keyProfilePhone, cleanPhone);
    await prefs.setString(_keyProfileNote, cleanNote);
    await prefs.setBool(_keyProfileSaved, hasSaved);

    _profileName = cleanName;
    _profilePhone = cleanPhone;
    _profileNote = cleanNote;
    _hasSavedProfile = hasSaved;
  }

  Future<void> clearEmergencyProfile() async {
    final prefs = await SharedPreferences.getInstance();
    await prefs.remove(_keyProfileName);
    await prefs.remove(_keyProfilePhone);
    await prefs.remove(_keyProfileNote);
    await prefs.remove(_keyProfileSaved);

    _profileName = '';
    _profilePhone = '';
    _profileNote = '';
    _hasSavedProfile = false;
  }

  Future<void> saveSettings(String url, String hotline) async {
    final cleanUrl = url.trim().replaceAll(RegExp(r'/+$'), '');
    final cleanHotline = hotline.trim().isEmpty ? '112' : hotline.trim();
    final prefs = await SharedPreferences.getInstance();
    await prefs.setString(_keyBaseUrl, cleanUrl);
    await prefs.setString(_keyHotline, cleanHotline);
    _baseUrl = cleanUrl;
    _hotlineNumber = cleanHotline;
  }

  Uri _uri(String path, [Map<String, String>? query]) {
    return Uri.parse('$_baseUrl$path').replace(queryParameters: query);
  }

  Future<EmergencyStatus> getStatus() async {
    final res = await http
        .get(_uri('/api/emergency/status'))
        .timeout(const Duration(seconds: 10));
    if (res.statusCode != 200) {
      throw Exception('Máy chủ trả về HTTP ${res.statusCode}');
    }
    final data = jsonDecode(res.body) as Map<String, dynamic>;
    final parsed = EmergencyStatus.fromJson(data);
    if (parsed.hotlineNumber.isNotEmpty) {
      _hotlineNumber = parsed.hotlineNumber;
    }
    return parsed;
  }

  Future<List<NearbyWarehouse>> getNearbyWarehouses({
    double? lat,
    double? lng,
  }) async {
    final query = (lat != null && lng != null)
        ? {'lat': lat.toString(), 'lng': lng.toString()}
        : null;
    final res = await http
        .get(_uri('/api/emergency/warehouses', query))
        .timeout(const Duration(seconds: 10));
    if (res.statusCode != 200) {
      throw Exception('Không tải được danh sách kho (HTTP ${res.statusCode})');
    }
    final list = jsonDecode(res.body) as List<dynamic>;
    return list
        .map((e) => NearbyWarehouse.fromJson(e as Map<String, dynamic>))
        .toList();
  }

  Future<EmergencyDispatchResult> sendSos({
    required double? latitude,
    required double? longitude,
    required String contactName,
    required String contactPhone,
    required String disasterType,
    required String description,
    required int affectedPeopleCount,
    String? addressDetail,
  }) async {
    return _postEmergency(
      '/api/emergency/sos',
      channel: 'APP_SOS',
      latitude: latitude,
      longitude: longitude,
      contactName: contactName,
      contactPhone: contactPhone,
      disasterType: disasterType,
      description: description,
      affectedPeopleCount: affectedPeopleCount,
      addressDetail: addressDetail,
    );
  }

  Future<EmergencyDispatchResult> sendHotline({
    required String channel,
    required double? latitude,
    required double? longitude,
    required String contactName,
    required String contactPhone,
    required String disasterType,
    required String description,
    required int affectedPeopleCount,
    String? addressDetail,
  }) async {
    return _postEmergency(
      '/api/emergency/hotline',
      channel: channel,
      latitude: latitude,
      longitude: longitude,
      contactName: contactName,
      contactPhone: contactPhone,
      disasterType: disasterType,
      description: description,
      affectedPeopleCount: affectedPeopleCount,
      addressDetail: addressDetail,
    );
  }

  Future<EmergencyDispatchResult> _postEmergency(
    String path, {
    required String channel,
    required double? latitude,
    required double? longitude,
    required String contactName,
    required String contactPhone,
    required String disasterType,
    required String description,
    required int affectedPeopleCount,
    String? addressDetail,
  }) async {
    final body = jsonEncode({
      'channel': channel,
      'contactName': contactName,
      'contactPhone': contactPhone,
      'latitude': latitude,
      'longitude': longitude,
      'addressDetail': addressDetail,
      'disasterType': disasterType,
      'description': description,
      'affectedPeopleCount': affectedPeopleCount,
    });

    final res = await http
        .post(
          _uri(path),
          headers: {'Content-Type': 'application/json'},
          body: body,
        )
        .timeout(const Duration(seconds: 25));

    if (res.statusCode != 200) {
      throw Exception('Lỗi điều phối khẩn cấp (HTTP ${res.statusCode}): ${res.body}');
    }
    return EmergencyDispatchResult.fromJson(
      jsonDecode(res.body) as Map<String, dynamic>,
    );
  }

  Future<List<EmergencyRequestSummary>> getRecentRequests() async {
    final res = await http
        .get(_uri('/api/emergency/requests', {'take': '25'}))
        .timeout(const Duration(seconds: 10));
    if (res.statusCode != 200) {
      throw Exception('Không tải được lịch sử (HTTP ${res.statusCode})');
    }
    final list = jsonDecode(res.body) as List<dynamic>;
    return list
        .map((e) => EmergencyRequestSummary.fromJson(e as Map<String, dynamic>))
        .toList();
  }

  Future<EmergencyDispatchResult> getRequestDetail(int requestId) async {
    final res = await http
        .get(_uri('/api/emergency/requests/$requestId'))
        .timeout(const Duration(seconds: 10));
    if (res.statusCode != 200) {
      throw Exception('Không tải được chi tiết (HTTP ${res.statusCode})');
    }
    return EmergencyDispatchResult.fromJson(
      jsonDecode(res.body) as Map<String, dynamic>,
    );
  }

  Future<WarehouseQueueData> getWarehouseQueue() async {
    final res = await http
        .get(_uri('/api/ops/warehouse/queue'))
        .timeout(const Duration(seconds: 10));
    if (res.statusCode != 200) {
      throw Exception('Lỗi tải hàng chờ kho (HTTP ${res.statusCode})');
    }
    return WarehouseQueueData.fromJson(
      jsonDecode(res.body) as Map<String, dynamic>,
    );
  }

  Future<String> createVouchers(int allocationId) async {
    final res = await http
        .post(_uri('/api/ops/warehouse/allocations/$allocationId/create-vouchers'))
        .timeout(const Duration(seconds: 15));
    return _readMessageOrThrow(res);
  }

  Future<String> confirmIssueVoucher(
    int voucherId, {
    List<Map<String, int>>? items,
  }) async {
    final res = await http
        .post(
          _uri('/api/ops/warehouse/vouchers/$voucherId/confirm-issue'),
          headers: {'Content-Type': 'application/json'},
          body: jsonEncode(items == null ? {} : {'items': items}),
        )
        .timeout(const Duration(seconds: 15));
    return _readMessageOrThrow(res);
  }

  Future<DeliveryBoardData> getDeliveryBoard() async {
    final res = await http
        .get(_uri('/api/ops/delivery/board'))
        .timeout(const Duration(seconds: 10));
    if (res.statusCode != 200) {
      throw Exception('Lỗi tải bảng giao hàng (HTTP ${res.statusCode})');
    }
    return DeliveryBoardData.fromJson(
      jsonDecode(res.body) as Map<String, dynamic>,
    );
  }

  Future<String> claimVoucherForDelivery(int voucherId) async {
    final res = await http
        .post(_uri('/api/ops/delivery/vouchers/$voucherId/claim'))
        .timeout(const Duration(seconds: 15));
    return _readMessageOrThrow(res);
  }

  Future<String> startDelivery(int deliveryOrderId) async {
    final res = await http
        .post(_uri('/api/ops/delivery/$deliveryOrderId/start'))
        .timeout(const Duration(seconds: 15));
    return _readMessageOrThrow(res);
  }

  Future<String> completeDelivery(
    int deliveryOrderId, {
    required String status,
    String? reason,
    required List<Map<String, int>> items,
  }) async {
    final res = await http
        .post(
          _uri('/api/ops/delivery/$deliveryOrderId/complete'),
          headers: {'Content-Type': 'application/json'},
          body: jsonEncode({
            'status': status,
            'reason': reason,
            'items': items,
          }),
        )
        .timeout(const Duration(seconds: 15));
    return _readMessageOrThrow(res);
  }

  Future<String> confirmHandover(
    int deliveryOrderId, {
    String? reason,
    required List<Map<String, int>> items,
  }) async {
    final res = await http
        .post(
          _uri('/api/ops/delivery/$deliveryOrderId/handover'),
          headers: {'Content-Type': 'application/json'},
          body: jsonEncode({
            'reason': reason,
            'items': items,
          }),
        )
        .timeout(const Duration(seconds: 15));
    return _readMessageOrThrow(res);
  }

  Future<AutomationOverview> getAutomationOverview() async {
    final res = await http
        .get(_uri('/api/automation/overview'))
        .timeout(const Duration(seconds: 10));
    if (res.statusCode != 200) {
      throw Exception('Không tải được dữ liệu tự động hóa (HTTP ${res.statusCode})');
    }
    return AutomationOverview.fromJson(
      jsonDecode(res.body) as Map<String, dynamic>,
    );
  }

  Future<AutomationScanResult> scanAutomationNow() async {
    final res = await http
        .post(_uri('/api/automation/scan-now'))
        .timeout(const Duration(seconds: 15));
    if (res.statusCode != 200) {
      throw Exception('Quét tự động hóa thất bại (HTTP ${res.statusCode})');
    }
    return AutomationScanResult.fromJson(
      jsonDecode(res.body) as Map<String, dynamic>,
    );
  }

  Future<String> executeTransfer(int transferId) async {
    final res = await http
        .post(_uri('/api/automation/transfers/$transferId/execute'))
        .timeout(const Duration(seconds: 15));
    return _readMessageOrThrow(res);
  }

  Future<String> cancelTransfer(int transferId) async {
    final res = await http
        .post(_uri('/api/automation/transfers/$transferId/cancel'))
        .timeout(const Duration(seconds: 15));
    return _readMessageOrThrow(res);
  }

  Future<String?> resolveLocationLabel(double lat, double lng) async {
    try {
      final res = await http
          .get(_uri('/api/emergency/resolve-location', {
            'lat': lat.toString(),
            'lng': lng.toString(),
          }))
          .timeout(const Duration(seconds: 3));
      if (res.statusCode != 200 || res.body.isEmpty) return null;
      final data = jsonDecode(res.body) as Map<String, dynamic>;
      final display = data['displayAddress']?.toString().trim();
      final area = data['areaName']?.toString().trim();
      if (display != null && display.isNotEmpty) return display;
      if (area != null && area.isNotEmpty) return area;
      return null;
    } catch (_) {
      return null;
    }
  }

  String _readMessageOrThrow(http.Response res) {
    final decoded = res.body.isNotEmpty ? jsonDecode(res.body) : {};
    final msg = decoded is Map<String, dynamic>
        ? decoded['message']?.toString() ?? res.body
        : res.body;
    if (res.statusCode < 200 || res.statusCode >= 300) {
      throw Exception(msg.isNotEmpty ? msg : 'HTTP ${res.statusCode}');
    }
    return msg;
  }
}
