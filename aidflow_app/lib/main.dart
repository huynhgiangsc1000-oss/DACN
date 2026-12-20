import 'package:flutter/material.dart';
import 'screens/delivery_screen.dart';
import 'screens/history_settings_screen.dart';
import 'screens/hotline_screen.dart';
import 'screens/sos_screen.dart';
import 'screens/warehouses_screen.dart';
import 'services/api_service.dart';
import 'services/location_service.dart';
import 'widgets/emergency_profile_sheet.dart';

void main() async {
  WidgetsFlutterBinding.ensureInitialized();
  final api = AidFlowApiService();
  await api.init();
  runApp(AidFlowEmergencyApp(api: api));
}

class AidFlowEmergencyApp extends StatelessWidget {
  final AidFlowApiService api;

  const AidFlowEmergencyApp({super.key, required this.api});

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'AidFlow SOS',
      debugShowCheckedModeBanner: false,
      theme: ThemeData(
        colorSchemeSeed: Colors.red.shade700,
        useMaterial3: true,
      ),
      home: HomeShell(api: api),
    );
  }
}

class HomeShell extends StatefulWidget {
  final AidFlowApiService api;

  const HomeShell({super.key, required this.api});

  @override
  State<HomeShell> createState() => _HomeShellState();
}

class _HomeShellState extends State<HomeShell> {
  int _tabIndex = 0;
  int _profileVersion = 0;
  LocationPoint _location = const LocationPoint(
    latitude: 16.054400,
    longitude: 108.202200,
    label: 'Đang lấy vị trí GPS...',
    isFromGps: false,
  );
  bool _loadingLocation = true;

  Future<void> _openProfileSheet() async {
    final changed = await showEmergencyProfileSheet(context, widget.api);
    if (changed == true && mounted) {
      setState(() => _profileVersion++);
      final msg = widget.api.hasSavedProfile
          ? 'Đã lưu hồ sơ SOS: ${widget.api.profileName} (${widget.api.profilePhone}).'
          : 'Đã xóa hồ sơ — đang dùng chế độ khách vãng lai.';
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(msg)),
      );
    }
  }

  @override
  void initState() {
    super.initState();
    _refreshLocation();
    _syncServerHotline();
  }

  Future<void> _syncServerHotline() async {
    try {
      await widget.api.getStatus();
      if (mounted) setState(() {});
    } catch (_) {
      // Hiển thị lỗi khi người dùng thao tác hoặc kiểm tra trong tab Lịch sử & Cài đặt
    }
  }

  Future<void> _refreshLocation() async {
    setState(() => _loadingLocation = true);
    final loc = await DeviceLocationService.detectCurrentOrFallback();
    if (!mounted) return;
    setState(() {
      _location = loc;
      _loadingLocation = false;
    });

    if (loc.isFromGps) {
      final resolved =
          await widget.api.resolveLocationLabel(loc.latitude, loc.longitude);
      if (mounted &&
          resolved != null &&
          resolved.isNotEmpty &&
          _location.latitude == loc.latitude &&
          _location.longitude == loc.longitude) {
        setState(() {
          _location = LocationPoint(
            latitude: loc.latitude,
            longitude: loc.longitude,
            label:
                'GPS: $resolved (${loc.latitude.toStringAsFixed(4)}, ${loc.longitude.toStringAsFixed(4)})',
            isFromGps: true,
          );
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final pages = [
      SosScreen(
        api: widget.api,
        location: _location,
        loadingLocation: _loadingLocation,
        onRefreshLocation: _refreshLocation,
        onSelectLocation: (loc) => setState(() => _location = loc),
        profileVersion: _profileVersion,
        onOpenProfile: _openProfileSheet,
        onProfileChanged: () {
          if (mounted) setState(() => _profileVersion++);
        },
      ),
      HotlineScreen(
        api: widget.api,
        location: _location,
        profileVersion: _profileVersion,
      ),
      WarehouseOpsScreen(
        api: widget.api,
        location: _location,
        onRefreshLocation: _refreshLocation,
        onSelectLocation: (loc) => setState(() => _location = loc),
      ),
      DeliveryOpsScreen(api: widget.api),
      HistorySettingsScreen(
        api: widget.api,
        onSettingsSaved: () => setState(() {}),
      ),
    ];

    return Scaffold(
      appBar: AppBar(
        title: const Text('AidFlow SOS · Cứu trợ tự động'),
        backgroundColor: Colors.red.shade700,
        foregroundColor: Colors.white,
        actions: [
          TextButton.icon(
            onPressed: _openProfileSheet,
            style: TextButton.styleFrom(
              foregroundColor: Colors.white,
            ),
            icon: Icon(
              widget.api.hasSavedProfile
                  ? Icons.verified_user
                  : Icons.person_add_alt_1,
              size: 18,
            ),
            label: Text(
              widget.api.hasSavedProfile && widget.api.profilePhone.isNotEmpty
                  ? widget.api.profilePhone
                  : 'Cài SĐT',
              style: const TextStyle(fontSize: 12, fontWeight: FontWeight.w600),
            ),
          ),
        ],
      ),
      body: IndexedStack(
        index: _tabIndex,
        children: pages,
      ),
      bottomNavigationBar: NavigationBar(
        selectedIndex: _tabIndex,
        onDestinationSelected: (idx) => setState(() => _tabIndex = idx),
        destinations: const [
          NavigationDestination(
            icon: Icon(Icons.sos_outlined),
            selectedIcon: Icon(Icons.sos),
            label: 'Khẩn cấp',
          ),
          NavigationDestination(
            icon: Icon(Icons.phone_in_talk_outlined),
            selectedIcon: Icon(Icons.phone_in_talk),
            label: 'Hotline',
          ),
          NavigationDestination(
            icon: Icon(Icons.warehouse_outlined),
            selectedIcon: Icon(Icons.warehouse),
            label: 'Thủ kho',
          ),
          NavigationDestination(
            icon: Icon(Icons.local_shipping_outlined),
            selectedIcon: Icon(Icons.local_shipping),
            label: 'Giao hàng',
          ),
          NavigationDestination(
            icon: Icon(Icons.history_outlined),
            selectedIcon: Icon(Icons.history),
            label: 'Lịch sử',
          ),
        ],
      ),
    );
  }
}
