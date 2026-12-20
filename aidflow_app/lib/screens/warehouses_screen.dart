import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';
import '../models/emergency_models.dart';
import '../models/ops_models.dart';
import '../services/api_service.dart';
import '../services/location_service.dart';

class WarehouseOpsScreen extends StatefulWidget {
  final AidFlowApiService api;
  final LocationPoint location;
  final VoidCallback onRefreshLocation;
  final ValueChanged<LocationPoint> onSelectLocation;

  const WarehouseOpsScreen({
    super.key,
    required this.api,
    required this.location,
    required this.onRefreshLocation,
    required this.onSelectLocation,
  });

  @override
  State<WarehouseOpsScreen> createState() => _WarehouseOpsScreenState();
}

class _WarehouseOpsScreenState extends State<WarehouseOpsScreen> {
  String _subTab = 'NEAREST';
  late Future<List<NearbyWarehouse>> _warehousesFuture;
  Future<WarehouseQueueData>? _queueFuture;
  Future<AutomationOverview>? _automationFuture;
  bool _busy = false;

  @override
  void initState() {
    super.initState();
    _loadWarehouses();
  }

  @override
  void didUpdateWidget(covariant WarehouseOpsScreen oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.location.latitude != widget.location.latitude ||
        oldWidget.location.longitude != widget.location.longitude) {
      _loadWarehouses();
    }
  }

  void _loadWarehouses() {
    _warehousesFuture = widget.api.getNearbyWarehouses(
      lat: widget.location.latitude,
      lng: widget.location.longitude,
    );
  }

  void _loadQueue() {
    _queueFuture = widget.api.getWarehouseQueue();
  }

  void _loadAutomation() {
    _automationFuture = widget.api.getAutomationOverview();
  }

  void _loadAll() {
    _loadWarehouses();
    if (_subTab == 'ISSUE') {
      _loadQueue();
    } else if (_subTab == 'AUTO') {
      _loadAutomation();
    }
  }

  Future<void> _openMaps(String url) async {
    final uri = Uri.tryParse(url);
    if (uri != null) {
      await launchUrl(uri, mode: LaunchMode.externalApplication);
    }
  }

  Future<void> _runAction(Future<String> Function() fn) async {
    if (_busy) return;
    setState(() => _busy = true);
    try {
      final msg = await fn();
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(backgroundColor: Colors.green.shade700, content: Text(msg)),
        );
        setState(_loadAll);
      }
    } catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(backgroundColor: Colors.red.shade700, content: Text('$e')),
        );
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _openCustomIssueDialog(IssueVoucher voucher) async {
    final controllers = {
      for (final item in voucher.items)
        item.issueItemId: TextEditingController(text: '${item.plannedQty}'),
    };

    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text('Xuất kho ${voucher.voucherCode}'),
        content: SingleChildScrollView(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: voucher.items.map((item) {
              return Padding(
                padding: const EdgeInsets.only(bottom: 10),
                child: TextField(
                  controller: controllers[item.issueItemId],
                  keyboardType: TextInputType.number,
                  decoration: InputDecoration(
                    labelText: '${item.itemName} (Kế hoạch: ${item.plannedQty} ${item.unit})',
                    helperText: 'Lô ${item.batchCode}',
                    border: const OutlineInputBorder(),
                    isDense: true,
                  ),
                ),
              );
            }).toList(),
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(ctx).pop(false),
            child: const Text('Hủy'),
          ),
          FilledButton(
            onPressed: () => Navigator.of(ctx).pop(true),
            child: const Text('Xác nhận xuất kho'),
          ),
        ],
      ),
    );

    if (confirmed == true) {
      final itemsPayload = voucher.items.map((item) {
        final parsed =
            int.tryParse(controllers[item.issueItemId]!.text.trim()) ??
                item.plannedQty;
        return {
          'issueItemId': item.issueItemId,
          'actualIssuedQty': parsed,
        };
      }).toList();
      await _runAction(
        () => widget.api.confirmIssueVoucher(voucher.voucherId, items: itemsPayload),
      );
    }

    for (final c in controllers.values) {
      c.dispose();
    }
  }

  @override
  Widget build(BuildContext context) {
    return Column(
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(12, 10, 12, 6),
          child: SegmentedButton<String>(
            segments: const [
              ButtonSegment(
                value: 'NEAREST',
                icon: Icon(Icons.near_me),
                label: Text('Kho gần nhất'),
              ),
              ButtonSegment(
                value: 'ISSUE',
                icon: Icon(Icons.outbox),
                label: Text('Xuất kho'),
              ),
              ButtonSegment(
                value: 'AUTO',
                icon: Icon(Icons.auto_mode),
                label: Text('Tự động'),
              ),
            ],
            selected: {_subTab},
            onSelectionChanged: (set) => setState(() {
              _subTab = set.first;
              if (_subTab == 'ISSUE') {
                _loadQueue();
              } else if (_subTab == 'AUTO') {
                _loadAutomation();
              } else {
                _loadWarehouses();
              }
            }),
          ),
        ),
        Expanded(
          child: _subTab == 'NEAREST'
              ? _buildNearestTab()
              : _subTab == 'ISSUE'
                  ? _buildIssueQueueTab()
                  : _buildAutomationTab(),
        ),
      ],
    );
  }

  Widget _buildNearestTab() {
    return RefreshIndicator(
      onRefresh: () async {
        setState(_loadAll);
        await _warehousesFuture;
      },
      child: ListView(
        padding: const EdgeInsets.all(12),
        children: [
          Card(
            color: Colors.blue.shade50,
            elevation: 0,
            child: Padding(
              padding: const EdgeInsets.all(10),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Row(
                    children: [
                      const Icon(Icons.explore, color: Colors.blue),
                      const SizedBox(width: 8),
                      Expanded(
                        child: Text(
                          'Demo chọn vùng để xếp hạng kho gần nhất:\n${widget.location.label}',
                          style: const TextStyle(
                            fontSize: 12,
                            fontWeight: FontWeight.w600,
                          ),
                        ),
                      ),
                      IconButton(
                        onPressed: widget.onRefreshLocation,
                        icon: const Icon(Icons.gps_fixed),
                        tooltip: 'Lấy GPS thực tế',
                      ),
                    ],
                  ),
                  const SizedBox(height: 6),
                  Wrap(
                    spacing: 6,
                    runSpacing: 4,
                    children: DeviceLocationService.presets.map((p) {
                      return ActionChip(
                        label: Text(p.label, style: const TextStyle(fontSize: 11)),
                        onPressed: () => widget.onSelectLocation(
                          LocationPoint(
                            latitude: p.latitude,
                            longitude: p.longitude,
                            label: '${p.label} (${p.latitude.toStringAsFixed(4)}, ${p.longitude.toStringAsFixed(4)})',
                            isFromGps: false,
                          ),
                        ),
                      );
                    }).toList(),
                  ),
                ],
              ),
            ),
          ),
          const SizedBox(height: 8),
          FutureBuilder<List<NearbyWarehouse>>(
            future: _warehousesFuture,
            builder: (context, snapshot) {
              if (snapshot.connectionState == ConnectionState.waiting) {
                return const Center(
                  child: Padding(
                    padding: EdgeInsets.all(24),
                    child: CircularProgressIndicator(),
                  ),
                );
              }
              if (snapshot.hasError) {
                return Card(
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Text('Lỗi tải danh sách kho: ${snapshot.error}'),
                  ),
                );
              }
              final warehouses = snapshot.data ?? const [];
              if (warehouses.isEmpty) {
                return const Text('Chưa có kho đang hoạt động.');
              }

              return Column(
                children: List.generate(warehouses.length, (index) {
                  final w = warehouses[index];
                  final isNearest = index == 0;
                  return Card(
                    shape: isNearest
                        ? RoundedRectangleBorder(
                            borderRadius: BorderRadius.circular(12),
                            side: BorderSide(color: Colors.green.shade600, width: 2),
                          )
                        : null,
                    margin: const EdgeInsets.only(bottom: 10),
                    child: Padding(
                      padding: const EdgeInsets.all(12),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Row(
                            children: [
                              Icon(
                                Icons.warehouse,
                                color: isNearest ? Colors.green.shade700 : Colors.blue,
                              ),
                              const SizedBox(width: 8),
                              Expanded(
                                child: Text(
                                  w.warehouseName,
                                  style: const TextStyle(
                                    fontSize: 15,
                                    fontWeight: FontWeight.bold,
                                  ),
                                ),
                              ),
                              if (isNearest)
                                Chip(
                                  label: const Text(
                                    '#1 GẦN NHẤT',
                                    style: TextStyle(
                                      color: Colors.white,
                                      fontSize: 10,
                                      fontWeight: FontWeight.bold,
                                    ),
                                  ),
                                  backgroundColor: Colors.green.shade700,
                                  visualDensity: VisualDensity.compact,
                                ),
                              if (w.distanceKm != null) ...[
                                const SizedBox(width: 4),
                                Chip(
                                  label: Text('${w.distanceKm} km'),
                                  backgroundColor: Colors.blue.shade50,
                                  visualDensity: VisualDensity.compact,
                                ),
                              ],
                            ],
                          ),
                          Text(
                            '${w.warehouseCode} · ${w.areaName}\n${w.address}',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                          const SizedBox(height: 6),
                          Row(
                            children: [
                              Text(
                                'Khả dụng: ${w.totalAvailable}',
                                style: const TextStyle(
                                  fontWeight: FontWeight.bold,
                                  color: Colors.green,
                                ),
                              ),
                              const SizedBox(width: 12),
                              Text(
                                'Dự trữ phòng thiếu: ${w.totalSafetyReserve}',
                                style: const TextStyle(
                                  fontWeight: FontWeight.bold,
                                  color: Colors.deepPurple,
                                ),
                              ),
                            ],
                          ),
                          const Divider(height: 14),
                          Wrap(
                            spacing: 6,
                            runSpacing: 6,
                            children: w.items.map((it) {
                              return Chip(
                                label: Text(
                                  '${it.itemName}: ${it.availableQty} (+${it.safetyReserveQty})',
                                  style: const TextStyle(fontSize: 11),
                                ),
                                visualDensity: VisualDensity.compact,
                              );
                            }).toList(),
                          ),
                          const SizedBox(height: 6),
                          OutlinedButton.icon(
                            onPressed: () => _openMaps(w.googleMapsUrl),
                            icon: const Icon(Icons.map_outlined, size: 18),
                            label: const Text('Xem vị trí kho trên Google Maps'),
                          ),
                        ],
                      ),
                    ),
                  );
                }),
              );
            },
          ),
        ],
      ),
    );
  }

  Widget _buildIssueQueueTab() {
    _queueFuture ??= widget.api.getWarehouseQueue();
    return RefreshIndicator(
      onRefresh: () async {
        setState(_loadQueue);
        await _queueFuture;
      },
      child: FutureBuilder<WarehouseQueueData>(
        future: _queueFuture,
        builder: (context, snapshot) {
          if (snapshot.connectionState == ConnectionState.waiting) {
            return const Center(child: CircularProgressIndicator());
          }
          if (snapshot.hasError) {
            return ListView(
              padding: const EdgeInsets.all(20),
              children: [
                Text('Lỗi tải hàng chờ xuất kho: ${snapshot.error}'),
                const SizedBox(height: 10),
                ElevatedButton(
                  onPressed: () => setState(_loadAll),
                  child: const Text('Thử lại'),
                ),
              ],
            );
          }

          final data = snapshot.data!;
          return ListView(
            padding: const EdgeInsets.all(12),
            children: [
              Text(
                'Phương án phân bổ chờ tạo phiếu xuất (${data.pendingAllocations.length})',
                style: Theme.of(context).textTheme.titleSmall?.copyWith(
                      fontWeight: FontWeight.bold,
                    ),
              ),
              const SizedBox(height: 6),
              if (data.pendingAllocations.isEmpty)
                const Card(
                  child: Padding(
                    padding: EdgeInsets.all(14),
                    child: Text('Không có phương án nào đang chờ tạo phiếu xuất.'),
                  ),
                )
              else
                ...data.pendingAllocations.map((alloc) {
                  return Card(
                    margin: const EdgeInsets.only(bottom: 10),
                    child: Padding(
                      padding: const EdgeInsets.all(12),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Row(
                            children: [
                              Expanded(
                                child: Text(
                                  '${alloc.allocationCode} · ${alloc.requestCode}',
                                  style: const TextStyle(fontWeight: FontWeight.bold),
                                ),
                              ),
                              Chip(
                                label: Text('Mức ${alloc.urgencyLevel}'),
                                backgroundColor: alloc.urgencyLevel >= 4
                                    ? Colors.red.shade100
                                    : Colors.orange.shade100,
                                visualDensity: VisualDensity.compact,
                              ),
                            ],
                          ),
                          Text(
                            '${alloc.areaName} · ${alloc.disasterType}',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                          const Divider(height: 12),
                          ...alloc.items.map(
                            (it) => Padding(
                              padding: const EdgeInsets.symmetric(vertical: 2),
                              child: Row(
                                children: [
                                  Expanded(
                                    child: Text(
                                      '${it.itemName} (${it.warehouseName} · ${it.batchCode})',
                                      style: const TextStyle(fontSize: 13),
                                    ),
                                  ),
                                  Text(
                                    '${it.allocatedQty} ${it.unit}',
                                    style: const TextStyle(fontWeight: FontWeight.bold),
                                  ),
                                ],
                              ),
                            ),
                          ),
                          const SizedBox(height: 8),
                          SizedBox(
                            width: double.infinity,
                            child: FilledButton.icon(
                              onPressed: _busy
                                  ? null
                                  : () => _runAction(
                                      () => widget.api.createVouchers(alloc.allocationId),
                                    ),
                              icon: const Icon(Icons.receipt_long),
                              label: const Text('Tạo phiếu xuất kho'),
                            ),
                          ),
                        ],
                      ),
                    ),
                  );
                }),
              const SizedBox(height: 14),
              Text(
                'Phiếu xuất kho (${data.openVouchers.length})',
                style: Theme.of(context).textTheme.titleSmall?.copyWith(
                      fontWeight: FontWeight.bold,
                    ),
              ),
              const SizedBox(height: 6),
              if (data.openVouchers.isEmpty)
                const Card(
                  child: Padding(
                    padding: EdgeInsets.all(14),
                    child: Text('Chưa có phiếu xuất kho nào.'),
                  ),
                )
              else
                ...data.openVouchers.map((v) {
                  final isCreated = v.status == 'CREATED';
                  return Card(
                    margin: const EdgeInsets.only(bottom: 10),
                    child: Padding(
                      padding: const EdgeInsets.all(12),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Row(
                            children: [
                              Expanded(
                                child: Text(
                                  v.voucherCode,
                                  style: const TextStyle(fontWeight: FontWeight.bold),
                                ),
                              ),
                              Chip(
                                label: Text(
                                  isCreated ? 'Chờ xuất kho' : 'Đã xuất kho',
                                  style: TextStyle(
                                    color: isCreated ? Colors.black87 : Colors.white,
                                    fontSize: 11,
                                  ),
                                ),
                                backgroundColor: isCreated
                                    ? Colors.amber.shade200
                                    : Colors.green.shade700,
                                visualDensity: VisualDensity.compact,
                              ),
                            ],
                          ),
                          Text(
                            '${v.warehouseName} → ${v.requestCode} (${v.areaName})',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                          const Divider(height: 12),
                          ...v.items.map(
                            (it) => Padding(
                              padding: const EdgeInsets.symmetric(vertical: 2),
                              child: Row(
                                children: [
                                  Expanded(
                                    child: Text(
                                      '${it.itemName} (${it.batchCode})',
                                      style: const TextStyle(fontSize: 13),
                                    ),
                                  ),
                                  Text(
                                    isCreated
                                        ? 'KH: ${it.plannedQty} ${it.unit}'
                                        : 'Thực xuất: ${it.actualIssuedQty}/${it.plannedQty} ${it.unit}',
                                    style: const TextStyle(fontWeight: FontWeight.bold),
                                  ),
                                ],
                              ),
                            ),
                          ),
                          if (isCreated) ...[
                            const SizedBox(height: 8),
                            Row(
                              children: [
                                Expanded(
                                  child: FilledButton.icon(
                                    onPressed: _busy
                                        ? null
                                        : () => _runAction(
                                            () => widget.api.confirmIssueVoucher(v.voucherId),
                                          ),
                                    style: FilledButton.styleFrom(
                                      backgroundColor: Colors.green.shade700,
                                    ),
                                    icon: const Icon(Icons.check_circle_outline),
                                    label: const Text('Xuất đủ'),
                                  ),
                                ),
                                const SizedBox(width: 8),
                                OutlinedButton(
                                  onPressed: _busy ? null : () => _openCustomIssueDialog(v),
                                  child: const Text('Sửa SL'),
                                ),
                              ],
                            ),
                          ],
                        ],
                      ),
                    ),
                  );
                }),
            ],
          );
        },
      ),
    );
  }

  Widget _buildAutomationTab() {
    _automationFuture ??= widget.api.getAutomationOverview();
    return RefreshIndicator(
      onRefresh: () async {
        setState(_loadAutomation);
        await _automationFuture;
      },
      child: FutureBuilder<AutomationOverview>(
        future: _automationFuture,
        builder: (context, snapshot) {
          if (snapshot.connectionState == ConnectionState.waiting &&
              !snapshot.hasData) {
            return const Center(child: CircularProgressIndicator());
          }
          if (snapshot.hasError) {
            return ListView(
              padding: const EdgeInsets.all(24),
              children: [
                Text('Lỗi tải dữ liệu tự động hóa: ${snapshot.error}'),
                const SizedBox(height: 12),
                FilledButton(
                  onPressed: () => setState(_loadAutomation),
                  child: const Text('Thử lại'),
                ),
              ],
            );
          }

          final data = snapshot.data!;
          return ListView(
            padding: const EdgeInsets.all(12),
            children: [
              Card(
                elevation: 0,
                color: Colors.indigo.shade50,
                child: Padding(
                  padding: const EdgeInsets.all(12),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Row(
                        children: [
                          Icon(Icons.auto_awesome, color: Colors.indigo.shade700),
                          const SizedBox(width: 8),
                          const Expanded(
                            child: Text(
                              'Giám sát SLA, bù kho liên vùng & điểm nóng GPS',
                              style: TextStyle(fontWeight: FontWeight.bold),
                            ),
                          ),
                          FilledButton.icon(
                            onPressed: _busy
                                ? null
                                : () => _runAction(() async {
                                      final res = await widget.api.scanAutomationNow();
                                      return res.summary;
                                    }),
                            icon: const Icon(Icons.radar, size: 18),
                            label: const Text('Quét ngay'),
                          ),
                        ],
                      ),
                      const SizedBox(height: 10),
                      Wrap(
                        spacing: 8,
                        runSpacing: 6,
                        children: [
                          Chip(
                            avatar: const Icon(Icons.timer_off, size: 16, color: Colors.red),
                            label: Text('SLA quá hạn: ${data.slaBreachCount}'),
                          ),
                          Chip(
                            avatar: const Icon(Icons.swap_horiz, size: 16, color: Colors.orange),
                            label: Text('Chờ bù kho: ${data.proposedTransferCount}'),
                          ),
                          Chip(
                            avatar: const Icon(Icons.hub, size: 16, color: Colors.deepOrange),
                            label: Text('Điểm nóng: ${data.hotspotClusterCount}'),
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
              ),
              const SizedBox(height: 12),

              // Section 1: Đề xuất điều chuyển liên kho
              Text(
                'Đề xuất điều chuyển kho tự động (${data.transferProposals.length})',
                style: Theme.of(context).textTheme.titleSmall?.copyWith(
                      fontWeight: FontWeight.bold,
                    ),
              ),
              const SizedBox(height: 6),
              if (data.transferProposals.isEmpty)
                const Card(
                  child: Padding(
                    padding: EdgeInsets.all(12),
                    child: Text('Các kho đều đang đủ định mức tồn & dự trữ.'),
                  ),
                )
              else
                ...data.transferProposals.map((p) {
                  final isProposed = p.status == 'PROPOSED';
                  return Card(
                    margin: const EdgeInsets.only(bottom: 8),
                    child: Padding(
                      padding: const EdgeInsets.all(12),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Row(
                            children: [
                              Expanded(
                                child: Text(
                                  '${p.transferCode} · ${p.itemName}',
                                  style: const TextStyle(fontWeight: FontWeight.bold),
                                ),
                              ),
                              Chip(
                                label: Text(
                                  isProposed
                                      ? 'CHỜ DUYỆT'
                                      : p.status == 'COMPLETED'
                                          ? 'ĐÃ CHUYỂN'
                                          : p.status,
                                  style: const TextStyle(fontSize: 11),
                                ),
                              ),
                            ],
                          ),
                          Text(
                            '${p.fromWarehouseName} → ${p.toWarehouseName} (${p.distanceKm.toStringAsFixed(1)} km)',
                            style: const TextStyle(fontWeight: FontWeight.w600, fontSize: 13),
                          ),
                          const SizedBox(height: 4),
                          Text(
                            'Số lượng: ${p.quantity} ${p.unit} · ${p.reason}',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                          if (isProposed) ...[
                            const SizedBox(height: 8),
                            Row(
                              children: [
                                Expanded(
                                  child: FilledButton.icon(
                                    onPressed: _busy
                                        ? null
                                        : () => _runAction(
                                            () => widget.api.executeTransfer(p.transferId),
                                          ),
                                    style: FilledButton.styleFrom(
                                      backgroundColor: Colors.green.shade700,
                                    ),
                                    icon: const Icon(Icons.check_circle_outline),
                                    label: const Text('Duyệt chuyển kho'),
                                  ),
                                ),
                                const SizedBox(width: 8),
                                OutlinedButton(
                                  onPressed: _busy
                                      ? null
                                      : () => _runAction(
                                          () => widget.api.cancelTransfer(p.transferId),
                                        ),
                                  child: const Text('Hủy'),
                                ),
                              ],
                            ),
                          ],
                        ],
                      ),
                    ),
                  );
                }),
              const SizedBox(height: 12),

              // Section 2: SLA Breaches
              Text(
                'Cảnh báo SLA quá hạn (${data.slaBreaches.length})',
                style: Theme.of(context).textTheme.titleSmall?.copyWith(
                      fontWeight: FontWeight.bold,
                    ),
              ),
              const SizedBox(height: 6),
              if (data.slaBreaches.isEmpty)
                const Card(
                  child: Padding(
                    padding: EdgeInsets.all(12),
                    child: Text('Chưa có yêu cầu nào vượt ngưỡng SLA.'),
                  ),
                )
              else
                ...data.slaBreaches.map(
                  (b) => Card(
                    color: Colors.red.shade50,
                    margin: const EdgeInsets.only(bottom: 8),
                    child: ListTile(
                      leading: CircleAvatar(
                        backgroundColor: Colors.red.shade700,
                        foregroundColor: Colors.white,
                        child: Text('M${b.urgencyLevel}'),
                      ),
                      title: Text('${b.requestCode} · ${b.areaName}'),
                      subtitle: Text(
                        '${b.disasterType} (${b.status}) — Quá hạn +${b.overdueMinutes} phút (SLA ${b.slaLimitMinutes} phút)',
                      ),
                    ),
                  ),
                ),
              const SizedBox(height: 12),

              // Section 3: Hotspot Clusters
              Text(
                'Cụm điểm nóng GPS & gợi ý gộp chuyến (${data.hotspotClusters.length})',
                style: Theme.of(context).textTheme.titleSmall?.copyWith(
                      fontWeight: FontWeight.bold,
                    ),
              ),
              const SizedBox(height: 6),
              if (data.hotspotClusters.isEmpty)
                const Card(
                  child: Padding(
                    padding: EdgeInsets.all(12),
                    child: Text('Chưa có cụm điểm nóng trùng vùng GPS.'),
                  ),
                )
              else
                ...data.hotspotClusters.map(
                  (c) => Card(
                    color: Colors.deepOrange.shade50,
                    margin: const EdgeInsets.only(bottom: 8),
                    child: Padding(
                      padding: const EdgeInsets.all(12),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            '${c.centerAreaName} (${c.requestCount} yêu cầu · ${c.totalAffectedPeople} người)',
                            style: const TextStyle(fontWeight: FontWeight.bold),
                          ),
                          const SizedBox(height: 4),
                          Text(
                            c.consolidationSuggestion,
                            style: const TextStyle(fontSize: 12),
                          ),
                          const SizedBox(height: 6),
                          Wrap(
                            spacing: 6,
                            runSpacing: 4,
                            children: c.requests
                                .map((r) => Chip(
                                      label: Text(
                                        '${r.requestCode} (${r.disasterType})',
                                        style: const TextStyle(fontSize: 11),
                                      ),
                                    ))
                                .toList(),
                          ),
                        ],
                      ),
                    ),
                  ),
                ),
            ],
          );
        },
      ),
    );
  }
}
