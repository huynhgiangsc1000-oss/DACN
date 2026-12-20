import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';
import '../services/api_service.dart';
import '../services/location_service.dart';
import '../widgets/dispatch_result_sheet.dart';

class HotlineScreen extends StatefulWidget {
  final AidFlowApiService api;
  final LocationPoint location;
  final int profileVersion;

  const HotlineScreen({
    super.key,
    required this.api,
    required this.location,
    this.profileVersion = 0,
  });

  @override
  State<HotlineScreen> createState() => _HotlineScreenState();
}

class _HotlineScreenState extends State<HotlineScreen> {
  String _channel = 'HOTLINE_CALL';
  late final TextEditingController _callerPhoneCtrl;
  late final TextEditingController _callerNameCtrl;
  final _transcriptCtrl = TextEditingController(
    text: 'Alo tổng đài 112, khu vực bị ngập sâu cô lập hoàn toàn, có người già và trẻ em cần áo phao, nước uống và bộ sơ cứu gấp!',
  );
  int _peopleCount = 60;
  bool _submitting = false;

  @override
  void initState() {
    super.initState();
    _callerPhoneCtrl = TextEditingController(
      text: widget.api.hasSavedProfile && widget.api.profilePhone.isNotEmpty
          ? widget.api.profilePhone
          : '0912345678',
    );
    _callerNameCtrl = TextEditingController(
      text: widget.api.hasSavedProfile && widget.api.profileName.isNotEmpty
          ? widget.api.profileName
          : 'Người gọi tổng đài',
    );
  }

  @override
  void didUpdateWidget(covariant HotlineScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.profileVersion != widget.profileVersion &&
        widget.api.hasSavedProfile) {
      if (widget.api.profilePhone.isNotEmpty) {
        _callerPhoneCtrl.text = widget.api.profilePhone;
      }
      if (widget.api.profileName.isNotEmpty) {
        _callerNameCtrl.text = widget.api.profileName;
      }
    }
  }

  static const _scenarios = [
    (
      label: 'Lũ cô lập (60 người)',
      disaster: 'Bão lũ ngập sâu',
      people: 60,
      text: 'Khu vực ngập sâu cô lập hoàn toàn, mất điện, thiếu nước sạch, có người già và trẻ em cần áo phao và xuồng cứu hộ gấp.',
    ),
    (
      label: 'Sạt lở vùi lấp (45 người)',
      disaster: 'Sạt lở đất',
      people: 45,
      text: 'Sạt lở đất vùi lấp đường giao thông, chia cắt hoàn toàn, nhiều nhà sập và có người bị thương cần bộ cứu nạn và y tế khẩn cấp.',
    ),
    (
      label: 'Hỏa hoạn khu dân cư (80 người)',
      disaster: 'Hỏa hoạn',
      people: 80,
      text: 'Cháy lớn tại khu dân cư, nhiều khói độc, có người bị thương và mất chỗ ở cần mặt nạ lọc khói, y tế và lương thực khẩn.',
    ),
  ];

  @override
  void dispose() {
    _callerPhoneCtrl.dispose();
    _callerNameCtrl.dispose();
    _transcriptCtrl.dispose();
    super.dispose();
  }

  Future<void> _dialRealHotline() async {
    final uri = Uri(scheme: 'tel', path: widget.api.hotlineNumber);
    if (!await launchUrl(uri)) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            content: Text(
              'Thiết bị không hỗ trợ quay số trực tiếp tới ${widget.api.hotlineNumber}. Hãy dùng chức năng Tiếp nhận tự động ngay bên dưới.',
            ),
          ),
        );
      }
    }
  }

  Future<void> _submitAutomatedHotline() async {
    if (_submitting) return;
    setState(() => _submitting = true);
    try {
      final result = await widget.api.sendHotline(
        channel: _channel,
        latitude: widget.location.latitude,
        longitude: widget.location.longitude,
        contactName: _callerNameCtrl.text,
        contactPhone: _callerPhoneCtrl.text,
        disasterType: '',
        description: _transcriptCtrl.text,
        affectedPeopleCount: _peopleCount,
      );
      if (mounted) {
        await showDispatchResultSheet(context, result);
      }
    } catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            backgroundColor: Colors.red.shade700,
            content: Text('Lỗi tiếp nhận Hotline: $e'),
          ),
        );
      }
    } finally {
      if (mounted) setState(() => _submitting = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Card(
          color: Colors.red.shade700,
          child: Padding(
            padding: const EdgeInsets.all(16),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    const Icon(Icons.support_agent, color: Colors.white, size: 34),
                    const SizedBox(width: 12),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            'Tổng đài khẩn cấp ${widget.api.hotlineNumber}',
                            style: const TextStyle(
                              color: Colors.white,
                              fontSize: 18,
                              fontWeight: FontWeight.bold,
                            ),
                          ),
                          const Text(
                            'Gọi trực tiếp hoặc tiếp nhận cuộc gọi/SMS tự động định tuyến kho gần nhất',
                            style: TextStyle(color: Colors.white70, fontSize: 12),
                          ),
                        ],
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 12),
                SizedBox(
                  width: double.infinity,
                  child: FilledButton.icon(
                    onPressed: _dialRealHotline,
                    style: FilledButton.styleFrom(
                      backgroundColor: Colors.white,
                      foregroundColor: Colors.red.shade700,
                    ),
                    icon: const Icon(Icons.call),
                    label: Text('Bấm gọi ${widget.api.hotlineNumber} ngay'),
                  ),
                ),
              ],
            ),
          ),
        ),
        const SizedBox(height: 16),

        Text(
          'Tiếp nhận & xử lý Hotline tự động (Cuộc gọi / SMS)',
          style: Theme.of(context).textTheme.titleSmall?.copyWith(
                fontWeight: FontWeight.bold,
              ),
        ),
        const SizedBox(height: 8),

        SegmentedButton<String>(
          segments: const [
            ButtonSegment(
              value: 'HOTLINE_CALL',
              icon: Icon(Icons.phone_callback),
              label: Text('Cuộc gọi đến'),
            ),
            ButtonSegment(
              value: 'HOTLINE_SMS',
              icon: Icon(Icons.sms),
              label: Text('Tin nhắn SMS'),
            ),
          ],
          selected: {_channel},
          onSelectionChanged: (set) => setState(() => _channel = set.first),
        ),
        const SizedBox(height: 12),

        const Text('Chọn nhanh kịch bản mẫu:', style: TextStyle(fontSize: 12, color: Colors.grey)),
        const SizedBox(height: 6),
        Wrap(
          spacing: 8,
          runSpacing: 6,
          children: _scenarios.map((s) {
            return ActionChip(
              label: Text(s.label, style: const TextStyle(fontSize: 12)),
              onPressed: () {
                setState(() {
                  _peopleCount = s.people;
                  _transcriptCtrl.text = s.text;
                });
              },
            );
          }).toList(),
        ),
        const SizedBox(height: 12),

        TextField(
          controller: _callerPhoneCtrl,
          keyboardType: TextInputType.phone,
          decoration: const InputDecoration(
            labelText: 'Số điện thoại gọi đến Hotline',
            prefixIcon: Icon(Icons.phone),
            border: OutlineInputBorder(),
            isDense: true,
          ),
        ),
        const SizedBox(height: 10),
        TextField(
          controller: _callerNameCtrl,
          decoration: const InputDecoration(
            labelText: 'Tên người gọi / đầu mối',
            prefixIcon: Icon(Icons.person_outline),
            border: OutlineInputBorder(),
            isDense: true,
          ),
        ),
        const SizedBox(height: 10),
        Row(
          children: [
            const Text('Số người cần cứu trợ: '),
            Text(
              '$_peopleCount người',
              style: const TextStyle(fontWeight: FontWeight.bold, color: Colors.red),
            ),
          ],
        ),
        Slider(
          value: _peopleCount.toDouble(),
          min: 1,
          max: 300,
          divisions: 60,
          onChanged: (v) => setState(() => _peopleCount = v.round()),
        ),
        TextField(
          controller: _transcriptCtrl,
          maxLines: 3,
          decoration: const InputDecoration(
            labelText: 'Nội dung cuộc gọi / SMS gửi về tổng đài',
            border: OutlineInputBorder(),
          ),
        ),
        const SizedBox(height: 10),
        Text(
          'Vị trí tiếp nhận: ${widget.location.label}',
          style: Theme.of(context).textTheme.bodySmall,
        ),
        const SizedBox(height: 14),
        SizedBox(
          width: double.infinity,
          child: FilledButton.icon(
            onPressed: _submitting ? null : _submitAutomatedHotline,
            style: FilledButton.styleFrom(
              backgroundColor: Colors.deepOrange.shade700,
              padding: const EdgeInsets.symmetric(vertical: 14),
            ),
            icon: _submitting
                ? const SizedBox(
                    width: 18,
                    height: 18,
                    child: CircularProgressIndicator(
                      strokeWidth: 2,
                      color: Colors.white,
                    ),
                  )
                : const Icon(Icons.auto_awesome),
            label: Text(
              _submitting
                  ? 'Đang phân tích AI & tự động xuất kho...'
                  : 'Tiếp nhận Hotline → AI phân tích & Điều kho ngay',
            ),
          ),
        ),
      ],
    );
  }
}
