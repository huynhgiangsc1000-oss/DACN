import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';
import '../services/api_service.dart';
import '../services/location_service.dart';
import '../widgets/dispatch_result_sheet.dart';

class SosScreen extends StatefulWidget {
  final AidFlowApiService api;
  final LocationPoint location;
  final bool loadingLocation;
  final VoidCallback onRefreshLocation;
  final ValueChanged<LocationPoint> onSelectLocation;
  final int profileVersion;
  final VoidCallback? onOpenProfile;
  final VoidCallback? onProfileChanged;

  const SosScreen({
    super.key,
    required this.api,
    required this.location,
    required this.loadingLocation,
    required this.onRefreshLocation,
    required this.onSelectLocation,
    this.profileVersion = 0,
    this.onOpenProfile,
    this.onProfileChanged,
  });

  @override
  State<SosScreen> createState() => _SosScreenState();
}

class _SosScreenState extends State<SosScreen> {
  late final TextEditingController _nameCtrl;
  late final TextEditingController _phoneCtrl;
  final _descCtrl = TextEditingController();
  int _peopleCount = 5;
  bool _peopleCountUnknown = true;
  String _disasterType = 'Chưa rõ sự cố (SOS nhanh)';
  bool _sending = false;
  bool _sendGpsWithHotlineCall = true;

  @override
  void initState() {
    super.initState();
    _nameCtrl = TextEditingController(
      text: widget.api.hasSavedProfile ? widget.api.profileName : '',
    );
    _phoneCtrl = TextEditingController(
      text: widget.api.hasSavedProfile ? widget.api.profilePhone : '',
    );
  }

  @override
  void didUpdateWidget(covariant SosScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.profileVersion != widget.profileVersion) {
      _nameCtrl.text = widget.api.hasSavedProfile ? widget.api.profileName : '';
      _phoneCtrl.text = widget.api.hasSavedProfile ? widget.api.profilePhone : '';
    }
  }

  static const _disasterChips = [
    'Chưa rõ sự cố (SOS nhanh)',
    'Bão lũ ngập sâu',
    'Sạt lở đất',
    'Hỏa hoạn',
    'Cần cứu hộ y tế',
  ];

  static const _defaultDescriptions = {
    'Chưa rõ sự cố (SOS nhanh)': '',
    'Bão lũ ngập sâu':
        'Nước lũ dâng cao cô lập nhiều hộ dân, mất điện và thiếu nước sạch, cần hỗ trợ khẩn cấp.',
    'Sạt lở đất':
        'Sạt lở đất vùi lấp đường giao thông, chia cắt khu dân cư, có nguy cơ sập nhà cần cứu nạn khẩn cấp.',
    'Hỏa hoạn':
        'Cháy lớn tại khu dân cư, nhiều khói độc, có người bị mắc kẹt và bỏng cần PCCC và mặt nạ lọc khói gấp.',
    'Cần cứu hộ y tế':
        'Có nhiều người bị thương nặng cần cấp cứu, hỗ trợ oxy y tế và cáng vận chuyển khẩn cấp.',
  };

  @override
  void dispose() {
    _nameCtrl.dispose();
    _phoneCtrl.dispose();
    _descCtrl.dispose();
    super.dispose();
  }

  Future<void> _rememberProfileIfEntered() async {
    final phone = _phoneCtrl.text.trim();
    final digits = phone.replaceAll(RegExp(r'\D'), '');
    if (digits.length < 8) return;

    final name = _nameCtrl.text.trim();
    final needsUpdate = !widget.api.hasSavedProfile ||
        phone != widget.api.profilePhone ||
        (name.isNotEmpty && name != widget.api.profileName);

    if (needsUpdate) {
      await widget.api.saveEmergencyProfile(
        name: name.isEmpty ? 'Người dân cần cứu trợ' : name,
        phone: phone,
        note: widget.api.profileNote,
      );
      widget.onProfileChanged?.call();
    }
  }

  ({String contactName, String description}) _buildDispatchTextPayload({
    String? hotlinePrefix,
  }) {
    final rawName = _nameCtrl.text.trim().isEmpty
        ? 'Người dân cần cứu trợ'
        : _nameCtrl.text.trim();
    final rawDesc = _descCtrl.text.trim();
    final note = widget.api.profileNote.trim();
    final isBlindSos =
        hotlinePrefix == null &&
        _disasterType == 'Chưa rõ sự cố (SOS nhanh)' &&
        rawDesc.isEmpty;

    if (isBlindSos) {
      final contactWithNote = note.isEmpty ? rawName : '$rawName ($note)';
      return (
        contactName: contactWithNote.length <= 150
            ? contactWithNote
            : contactWithNote.substring(0, 150),
        description: '',
      );
    }

    final parts = <String>[];
    if (hotlinePrefix != null && hotlinePrefix.isNotEmpty) {
      parts.add(hotlinePrefix);
    }
    if (rawDesc.isNotEmpty) {
      parts.add(rawDesc);
    }
    if (note.isNotEmpty && !rawDesc.contains(note)) {
      parts.add('[Hồ sơ y tế/gia đình: $note]');
    }
    return (contactName: rawName, description: parts.join(' '));
  }

  Future<void> _callHotline() async {
    if (widget.location.isFromGps) {
      widget.onRefreshLocation();
    }

    await _rememberProfileIfEntered();
    final payload = _buildDispatchTextPayload(
      hotlinePrefix: '[Gọi Hotline ${widget.api.hotlineNumber} kèm GPS từ App]',
    );

    if (_sendGpsWithHotlineCall) {
      try {
        final dispatchResult = await widget.api.sendHotline(
          channel: 'HOTLINE_CALL',
          latitude: widget.location.latitude,
          longitude: widget.location.longitude,
          contactName: payload.contactName,
          contactPhone: _phoneCtrl.text,
          disasterType: _disasterType == 'Chưa rõ sự cố (SOS nhanh)' ? '' : _disasterType,
          description: payload.description,
          affectedPeopleCount: _peopleCountUnknown ? 0 : _peopleCount,
        );
        if (mounted) {
          ScaffoldMessenger.of(context).showSnackBar(
            SnackBar(
              backgroundColor: Colors.green.shade700,
              content: Text(
                'Đã tự động gửi tọa độ GPS kèm cuộc gọi Hotline (${dispatchResult.requestCode}).',
              ),
            ),
          );
        }
      } catch (e) {
        if (mounted) {
          ScaffoldMessenger.of(context).showSnackBar(
            SnackBar(
              backgroundColor: Colors.orange.shade800,
              content: Text('Không gửi được GPS kèm cuộc gọi: $e'),
            ),
          );
        }
      }
    }

    final uri = Uri(scheme: 'tel', path: widget.api.hotlineNumber);
    if (!await launchUrl(uri)) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            content: Text(
              'Không mở được trình gọi điện trên thiết bị này (Hotline: ${widget.api.hotlineNumber}). Hãy dùng tab Hotline để gửi tín hiệu tự động.',
            ),
          ),
        );
      }
    }
  }

  Future<void> _triggerSos() async {
    if (_sending) return;
    setState(() => _sending = true);
    if (widget.location.isFromGps) {
      widget.onRefreshLocation();
    }
    await _rememberProfileIfEntered();
    final payload = _buildDispatchTextPayload();
    try {
      final result = await widget.api.sendSos(
        latitude: widget.location.latitude,
        longitude: widget.location.longitude,
        contactName: payload.contactName,
        contactPhone: _phoneCtrl.text,
        disasterType: _disasterType == 'Chưa rõ sự cố (SOS nhanh)' ? '' : _disasterType,
        description: payload.description,
        affectedPeopleCount: _peopleCountUnknown ? 0 : _peopleCount,
      );
      if (mounted) {
        await showDispatchResultSheet(context, result);
      }
    } catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            backgroundColor: Colors.red.shade700,
            content: Text('Không gửi được SOS: $e'),
          ),
        );
      }
    } finally {
      if (mounted) setState(() => _sending = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        // Location Banner
        Card(
          elevation: 0,
          color: widget.location.isFromGps
              ? Colors.green.shade50
              : Colors.blue.shade50,
          child: Padding(
            padding: const EdgeInsets.all(12),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    Icon(
                      widget.location.isFromGps
                          ? Icons.gps_fixed
                          : Icons.location_on_outlined,
                      color: widget.location.isFromGps
                          ? Colors.green.shade700
                          : Colors.blue.shade700,
                    ),
                    const SizedBox(width: 8),
                    Expanded(
                      child: Text(
                        widget.loadingLocation
                            ? 'Đang định vị GPS thiết bị...'
                            : widget.location.label,
                        style: const TextStyle(fontWeight: FontWeight.w600),
                      ),
                    ),
                    IconButton(
                      onPressed: widget.loadingLocation
                          ? null
                          : widget.onRefreshLocation,
                      icon: const Icon(Icons.refresh),
                      tooltip: 'Lấy lại GPS',
                    ),
                  ],
                ),
                const SizedBox(height: 6),
                SingleChildScrollView(
                  scrollDirection: Axis.horizontal,
                  child: Row(
                    children: DeviceLocationService.presets.map((p) {
                      return Padding(
                        padding: const EdgeInsets.only(right: 6),
                        child: ActionChip(
                          label: Text(p.label, style: const TextStyle(fontSize: 12)),
                          onPressed: () => widget.onSelectLocation(
                            LocationPoint(
                              latitude: p.latitude,
                              longitude: p.longitude,
                              label: 'Điểm chọn: ${p.label} (${p.latitude.toStringAsFixed(4)}, ${p.longitude.toStringAsFixed(4)})',
                              isFromGps: false,
                            ),
                          ),
                        ),
                      );
                    }).toList(),
                  ),
                ),
              ],
            ),
          ),
        ),
        const SizedBox(height: 8),

        // Compact Emergency Profile Banner
        Card(
          elevation: 0,
          color: widget.api.hasSavedProfile
              ? Colors.green.shade50
              : Colors.amber.shade50,
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(10),
            side: BorderSide(
              color: widget.api.hasSavedProfile
                  ? Colors.green.shade200
                  : Colors.amber.shade300,
            ),
          ),
          child: Padding(
            padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
            child: Row(
              children: [
                Icon(
                  widget.api.hasSavedProfile
                      ? Icons.verified_user
                      : Icons.person_outline,
                  size: 18,
                  color: widget.api.hasSavedProfile
                      ? Colors.green.shade700
                      : Colors.orange.shade800,
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        widget.api.hasSavedProfile
                            ? 'Hồ sơ SOS: ${widget.api.profileName.isEmpty ? "Người dân" : widget.api.profileName} · ${widget.api.profilePhone}'
                            : 'Chưa lưu SĐT — vẫn bấm SOS 1 chạm gửi GPS ngay',
                        style: const TextStyle(
                          fontSize: 12,
                          fontWeight: FontWeight.w600,
                        ),
                      ),
                      if (widget.api.hasSavedProfile &&
                          widget.api.profileNote.isNotEmpty)
                        Text(
                          'Ghi chú: ${widget.api.profileNote}',
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                          style: const TextStyle(fontSize: 11),
                        ),
                    ],
                  ),
                ),
                TextButton(
                  onPressed: widget.onOpenProfile,
                  style: TextButton.styleFrom(
                    visualDensity: VisualDensity.compact,
                    padding: const EdgeInsets.symmetric(horizontal: 8),
                  ),
                  child: Text(
                    widget.api.hasSavedProfile ? 'Đổi' : 'Cài SĐT 1 lần',
                    style: const TextStyle(fontWeight: FontWeight.bold),
                  ),
                ),
              ],
            ),
          ),
        ),
        const SizedBox(height: 12),

        // Big SOS Button
        Center(
          child: SizedBox(
            width: 210,
            height: 210,
            child: ElevatedButton(
              onPressed: _sending ? null : _triggerSos,
              style: ElevatedButton.styleFrom(
                shape: const CircleBorder(),
                backgroundColor: Colors.red.shade700,
                foregroundColor: Colors.white,
                elevation: 8,
              ),
              child: _sending
                  ? const Column(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
                        CircularProgressIndicator(color: Colors.white),
                        SizedBox(height: 10),
                        Text('AI đang phân tích\n& điều phối kho...',
                            textAlign: TextAlign.center),
                      ],
                    )
                  : const Column(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
                        Icon(Icons.sos, size: 58),
                        SizedBox(height: 6),
                        Text(
                          'KHẨN CẤP',
                          style: TextStyle(
                            fontSize: 22,
                            fontWeight: FontWeight.bold,
                            letterSpacing: 1.2,
                          ),
                        ),
                        Text(
                          'Báo vị trí & tự động điều kho',
                          textAlign: TextAlign.center,
                          style: TextStyle(fontSize: 12),
                        ),
                      ],
                    ),
            ),
          ),
        ),
        const SizedBox(height: 12),

        // Quick Hotline Dial Button + Auto GPS Switch
        OutlinedButton.icon(
          onPressed: _callHotline,
          style: OutlinedButton.styleFrom(
            foregroundColor: Colors.red.shade700,
            side: BorderSide(color: Colors.red.shade700),
            padding: const EdgeInsets.symmetric(vertical: 12),
          ),
          icon: const Icon(Icons.phone_in_talk),
          label: Text('GỌI HOTLINE KHẨN CẤP (${widget.api.hotlineNumber})'),
        ),
        SwitchListTile.adaptive(
          contentPadding: EdgeInsets.zero,
          dense: true,
          value: _sendGpsWithHotlineCall,
          onChanged: (v) => setState(() => _sendGpsWithHotlineCall = v),
          title: const Text(
            'Tự động gửi kèm GPS khi gọi Hotline',
            style: TextStyle(fontSize: 13, fontWeight: FontWeight.w600),
          ),
          subtitle: const Text(
            'Vừa quay số tổng đài, vừa đẩy vị trí GPS để AI điều kho ngay',
            style: TextStyle(fontSize: 11),
          ),
        ),
        const SizedBox(height: 8),

        Text(
          'Loại sự cố khẩn cấp',
          style: Theme.of(context).textTheme.titleSmall?.copyWith(
                fontWeight: FontWeight.bold,
              ),
        ),
        const SizedBox(height: 6),
        Wrap(
          spacing: 8,
          runSpacing: 6,
          children: _disasterChips.map((chip) {
            return ChoiceChip(
              label: Text(chip),
              selected: _disasterType == chip,
              onSelected: (_) => setState(() {
                _disasterType = chip;
                final currentDesc = _descCtrl.text.trim();
                final isDefault = currentDesc.isEmpty ||
                    _defaultDescriptions.values.contains(currentDesc);
                if (isDefault && _defaultDescriptions.containsKey(chip)) {
                  _descCtrl.text = _defaultDescriptions[chip]!;
                }
              }),
            );
          }).toList(),
        ),
        const SizedBox(height: 14),

        Row(
          children: [
            Expanded(
              child: Text.rich(
                TextSpan(
                  text: 'Số người bị ảnh hưởng: ',
                  style: Theme.of(context).textTheme.titleSmall,
                  children: [
                    TextSpan(
                      text: _peopleCountUnknown
                          ? 'Chưa xác định (dự phòng 1 hộ ~ 5 người)'
                          : '$_peopleCount người',
                      style: const TextStyle(
                        fontWeight: FontWeight.bold,
                        color: Colors.red,
                      ),
                    ),
                  ],
                ),
              ),
            ),
            const SizedBox(width: 8),
            FilterChip(
              label: const Text('Chưa rõ'),
              selected: _peopleCountUnknown,
              onSelected: (selected) => setState(() {
                _peopleCountUnknown = selected;
              }),
            ),
          ],
        ),
        Slider(
          value: _peopleCount.toDouble(),
          min: 1,
          max: 300,
          divisions: 60,
          label: '$_peopleCount người',
          onChanged: (v) => setState(() {
            _peopleCountUnknown = false;
            _peopleCount = v.round();
          }),
        ),

        TextField(
          controller: _phoneCtrl,
          keyboardType: TextInputType.phone,
          decoration: const InputDecoration(
            labelText: 'Số điện thoại liên hệ',
            hintText: 'VD: 0901234567 (để trống nếu không kịp nhập)',
            prefixIcon: Icon(Icons.phone),
            border: OutlineInputBorder(),
            isDense: true,
          ),
        ),
        const SizedBox(height: 10),
        TextField(
          controller: _nameCtrl,
          decoration: const InputDecoration(
            labelText: 'Người liên hệ',
            hintText: 'Mặc định: Người dân cần cứu trợ',
            prefixIcon: Icon(Icons.person),
            border: OutlineInputBorder(),
            isDense: true,
          ),
        ),
        const SizedBox(height: 10),
        TextField(
          controller: _descCtrl,
          maxLines: 3,
          decoration: const InputDecoration(
            labelText: 'Mô tả tình huống (tùy chọn)',
            hintText:
                'Không bắt buộc — bấm SOS ngay để gửi GPS & gói sơ ứng đa năng, hoặc mô tả thêm nếu kịp...',
            border: OutlineInputBorder(),
          ),
        ),
      ],
    );
  }
}
