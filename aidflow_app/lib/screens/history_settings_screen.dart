import 'package:flutter/material.dart';
import '../models/emergency_models.dart';
import '../services/api_service.dart';
import '../widgets/dispatch_result_sheet.dart';

class HistorySettingsScreen extends StatefulWidget {
  final AidFlowApiService api;
  final VoidCallback onSettingsSaved;

  const HistorySettingsScreen({
    super.key,
    required this.api,
    required this.onSettingsSaved,
  });

  @override
  State<HistorySettingsScreen> createState() => _HistorySettingsScreenState();
}

class _HistorySettingsScreenState extends State<HistorySettingsScreen> {
  late TextEditingController _urlCtrl;
  late TextEditingController _hotlineCtrl;
  late Future<List<EmergencyRequestSummary>> _requestsFuture;
  String? _connectionStatus;
  bool _testing = false;

  @override
  void initState() {
    super.initState();
    _urlCtrl = TextEditingController(text: widget.api.baseUrl);
    _hotlineCtrl = TextEditingController(text: widget.api.hotlineNumber);
    _requestsFuture = widget.api.getRecentRequests();
  }

  @override
  void dispose() {
    _urlCtrl.dispose();
    _hotlineCtrl.dispose();
    super.dispose();
  }

  Future<void> _saveAndTest() async {
    setState(() {
      _testing = true;
      _connectionStatus = null;
    });
    await widget.api.saveSettings(_urlCtrl.text, _hotlineCtrl.text);
    widget.onSettingsSaved();

    try {
      final status = await widget.api.getStatus();
      setState(() {
        _connectionStatus =
            'Kết nối thành công! Kho: ${status.totalWarehouses} · Khả dụng: ${status.totalAvailableUnits} · Dự trữ: ${status.totalSafetyReserveUnits}';
        _requestsFuture = widget.api.getRecentRequests();
      });
    } catch (e) {
      setState(() {
        _connectionStatus = 'Không kết nối được: $e';
      });
    } finally {
      if (mounted) setState(() => _testing = false);
    }
  }

  Future<void> _openDetail(int requestId) async {
    try {
      final detail = await widget.api.getRequestDetail(requestId);
      if (mounted) {
        await showDispatchResultSheet(context, detail);
      }
    } catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text('Không tải được chi tiết: $e')),
        );
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    return RefreshIndicator(
      onRefresh: () async {
        setState(() {
          _requestsFuture = widget.api.getRecentRequests();
        });
        await _requestsFuture;
      },
      child: ListView(
        padding: const EdgeInsets.all(14),
        children: [
          Card(
            child: Padding(
              padding: const EdgeInsets.all(14),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    'Cấu hình kết nối AidFlow Server',
                    style: Theme.of(context).textTheme.titleSmall?.copyWith(
                          fontWeight: FontWeight.bold,
                        ),
                  ),
                  const SizedBox(height: 10),
                  TextField(
                    controller: _urlCtrl,
                    decoration: const InputDecoration(
                      labelText: 'Địa chỉ API Server',
                      hintText: 'http://172.20.10.6:5253',
                      border: OutlineInputBorder(),
                      isDense: true,
                    ),
                  ),
                  const SizedBox(height: 8),
                  Wrap(
                    spacing: 6,
                    children: [
                      ActionChip(
                        label: const Text('IP máy (192.168.101.57)'),
                        onPressed: () =>
                            _urlCtrl.text = 'http://192.168.101.57:5253',
                      ),
                      ActionChip(
                        label: const Text('Localhost (Web)'),
                        onPressed: () => _urlCtrl.text = 'http://localhost:5253',
                      ),
                      ActionChip(
                        label: const Text('Android Emulator (10.0.2.2)'),
                        onPressed: () => _urlCtrl.text = 'http://10.0.2.2:5253',
                      ),
                    ],
                  ),
                  const SizedBox(height: 8),
                  TextField(
                    controller: _hotlineCtrl,
                    keyboardType: TextInputType.phone,
                    decoration: const InputDecoration(
                      labelText: 'Số Hotline khẩn cấp',
                      border: OutlineInputBorder(),
                      isDense: true,
                    ),
                  ),
                  const SizedBox(height: 10),
                  SizedBox(
                    width: double.infinity,
                    child: FilledButton.icon(
                      onPressed: _testing ? null : _saveAndTest,
                      icon: const Icon(Icons.save),
                      label: Text(_testing
                          ? 'Đang kiểm tra kết nối...'
                          : 'Lưu & Kiểm tra kết nối'),
                    ),
                  ),
                  if (_connectionStatus != null) ...[
                    const SizedBox(height: 8),
                    Text(
                      _connectionStatus!,
                      style: TextStyle(
                        fontSize: 12,
                        fontWeight: FontWeight.w600,
                        color: _connectionStatus!.startsWith('Kết nối thành công')
                            ? Colors.green.shade700
                            : Colors.red.shade700,
                      ),
                    ),
                  ],
                ],
              ),
            ),
          ),
          const SizedBox(height: 14),
          Text(
            'Lịch sử yêu cầu & điều phối gần đây',
            style: Theme.of(context).textTheme.titleSmall?.copyWith(
                  fontWeight: FontWeight.bold,
                ),
          ),
          const SizedBox(height: 8),
          FutureBuilder<List<EmergencyRequestSummary>>(
            future: _requestsFuture,
            builder: (context, snapshot) {
              if (snapshot.connectionState == ConnectionState.waiting) {
                return const Center(
                  child: Padding(
                    padding: EdgeInsets.all(20),
                    child: CircularProgressIndicator(),
                  ),
                );
              }
              if (snapshot.hasError) {
                return Text('Lỗi tải lịch sử: ${snapshot.error}');
              }
              final items = snapshot.data ?? const [];
              if (items.isEmpty) {
                return const Text('Chưa có yêu cầu nào.');
              }
              return Column(
                children: items.map((item) {
                  return Card(
                    margin: const EdgeInsets.only(bottom: 8),
                    child: ListTile(
                      onTap: () => _openDetail(item.requestId),
                      leading: CircleAvatar(
                        backgroundColor: item.urgencyLevel >= 4
                            ? Colors.red
                            : item.urgencyLevel == 3
                                ? Colors.orange
                                : Colors.blue,
                        foregroundColor: Colors.white,
                        child: Text('${item.urgencyLevel}'),
                      ),
                      title: Text(
                        '${item.requestCode} · ${item.disasterType}',
                        style: const TextStyle(fontWeight: FontWeight.w600),
                      ),
                      subtitle: Text(
                        '${item.areaName} · ${item.affectedPeopleCount} người · ${item.status}',
                      ),
                      trailing: const Icon(Icons.chevron_right),
                    ),
                  );
                }).toList(),
              );
            },
          ),
        ],
      ),
    );
  }
}
