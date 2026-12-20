import 'package:geolocator/geolocator.dart';

class LocationPoint {
  final double latitude;
  final double longitude;
  final String label;
  final bool isFromGps;

  const LocationPoint({
    required this.latitude,
    required this.longitude,
    required this.label,
    required this.isFromGps,
  });
}

class LocationPreset {
  final String label;
  final double latitude;
  final double longitude;

  const LocationPreset(this.label, this.latitude, this.longitude);
}

class DeviceLocationService {
  static const List<LocationPreset> presets = [
    LocationPreset('Đà Nẵng (Miền Trung)', 16.054400, 108.202200),
    LocationPreset('Quảng Trị (Bắc Trung Bộ)', 16.816300, 107.100300),
    LocationPreset('Hà Nội (Miền Bắc)', 21.028500, 105.854200),
    LocationPreset('Cao Bằng (Miền núi phía Bắc)', 22.665700, 106.257900),
    LocationPreset('TP. Hồ Chí Minh (Miền Nam)', 10.823100, 106.629700),
    LocationPreset('Cần Thơ (Tây Nam Bộ)', 10.045200, 105.746900),
  ];

  static Future<LocationPoint> detectCurrentOrFallback() async {
    try {
      final serviceEnabled = await Geolocator.isLocationServiceEnabled();
      if (!serviceEnabled) {
        return const LocationPoint(
          latitude: 16.054400,
          longitude: 108.202200,
          label: 'GPS đang tắt — dùng tọa độ Đà Nẵng mặc định',
          isFromGps: false,
        );
      }

      var permission = await Geolocator.checkPermission();
      if (permission == LocationPermission.denied) {
        permission = await Geolocator.requestPermission();
      }

      if (permission == LocationPermission.denied ||
          permission == LocationPermission.deniedForever) {
        return const LocationPoint(
          latitude: 16.054400,
          longitude: 108.202200,
          label: 'Chưa cấp quyền GPS — dùng tọa độ Đà Nẵng mặc định',
          isFromGps: false,
        );
      }

      final pos = await Geolocator.getCurrentPosition(
        locationSettings: const LocationSettings(
          accuracy: LocationAccuracy.high,
          timeLimit: Duration(seconds: 8),
        ),
      );
      return LocationPoint(
        latitude: double.parse(pos.latitude.toStringAsFixed(6)),
        longitude: double.parse(pos.longitude.toStringAsFixed(6)),
        label: 'GPS thiết bị (${pos.latitude.toStringAsFixed(4)}, ${pos.longitude.toStringAsFixed(4)})',
        isFromGps: true,
      );
    } catch (_) {
      return const LocationPoint(
        latitude: 16.054400,
        longitude: 108.202200,
        label: 'Không đọc được GPS — dùng tọa độ Đà Nẵng mặc định',
        isFromGps: false,
      );
    }
  }
}
