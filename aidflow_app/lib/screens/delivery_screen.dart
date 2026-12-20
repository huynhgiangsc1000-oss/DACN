import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';
import '../models/ops_models.dart';
import '../services/api_service.dart';

class DeliveryOpsScreen extends StatefulWidget {
  final AidFlowApiService api;

  const DeliveryOpsScreen({super.key, required this.api});

  @override
  State<DeliveryOpsScreen> createState() => _DeliveryOpsScreenState();
}

class _DeliveryOpsScreenState extends State<DeliveryOpsScreen> {
  late Future<DeliveryBoardData> _future;
  bool _busy = false;

  @override
  void initState() {
    super.initState();
    _load();
  }

  void _load() {
    _future = widget.api.getDeliveryBoard();
  }

  Future<void> _openUrl(String url) async {
    final uri = Uri.tryParse(url);
    if (uri != null) {
      await launchUrl(uri, mode: LaunchMode.externalApplication);
    }
  }

  Future<void> _callRecipient(String phone) async {
    final uri = Uri(scheme: 'tel', path: phone);
    if (!await launchUrl(uri)) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text('Không mở được trình gọi cho số $phone')),
        );
      }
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
        setState(_load);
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

  Future<void> _openCompleteSheet(DeliveryOrderDto order) async {
    String status = 'DELIVERED';
    final reasonCtrl = TextEditingController();
    final deliveredCtrls = {
      for (final i in order.items)
        i.deliveryItemId: TextEditingController(text: '${i.issuedQty}'),
    };
    final damagedCtrls = {
      for (final i in order.items)
        i.deliveryItemId: TextEditingController(text: '0'),
    };

    final submit = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setSheetState) {
          return Padding(
            padding: EdgeInsets.fromLTRB(
              16,
              16,
              16,
              MediaQuery.of(ctx).viewInsets.bottom + 20,
            ),
            child: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    'Cập nhật kết quả giao ${order.deliveryCode}',
                    style: Theme.of(ctx).textTheme.titleMedium?.copyWith(
                          fontWeight: FontWeight.bold,
                        ),
                  ),
                  const SizedBox(height: 10),
                  SegmentedButton<String>(
                    segments: const [
                      ButtonSegment(value: 'DELIVERED', label: Text('Giao đủ')),
                      ButtonSegment(value: 'PARTIAL', label: Text('Một phần')),
                      ButtonSegment(value: 'FAILED', label: Text('Thất bại')),
                    ],
                    selected: {status},
                    onSelectionChanged: (set) {
                      setSheetState(() {
                        status = set.first;
                        if (status == 'DELIVERED') {
                          for (final item in order.items) {
                            deliveredCtrls[item.deliveryItemId]!.text =
                                '${item.issuedQty}';
                          }
                        } else if (status == 'FAILED') {
                          for (final item in order.items) {
                            deliveredCtrls[item.deliveryItemId]!.text = '0';
                            damagedCtrls[item.deliveryItemId]!.text = '0';
                          }
                        }
                      });
                    },
                  ),
                  const SizedBox(height: 12),
                  ...order.items.map((item) {
                    return Card(
                      margin: const EdgeInsets.only(bottom: 8),
                      child: Padding(
                        padding: const EdgeInsets.all(10),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              '${item.itemName} (Xuất: ${item.issuedQty} ${item.unit})',
                              style: const TextStyle(fontWeight: FontWeight.w600),
                            ),
                            const SizedBox(height: 8),
                            Row(
                              children: [
                                Expanded(
                                  child: TextField(
                                    controller: deliveredCtrls[item.deliveryItemId],
                                    keyboardType: TextInputType.number,
                                    decoration: const InputDecoration(
                                      labelText: 'SL đã giao',
                                      border: OutlineInputBorder(),
                                      isDense: true,
                                    ),
                                  ),
                                ),
                                const SizedBox(width: 8),
                                Expanded(
                                  child: TextField(
                                    controller: damagedCtrls[item.deliveryItemId],
                                    keyboardType: TextInputType.number,
                                    decoration: const InputDecoration(
                                      labelText: 'SL hư hỏng',
                                      border: OutlineInputBorder(),
                                      isDense: true,
                                    ),
                                  ),
                                ),
                              ],
                            ),
                          ],
                        ),
                      ),
                    );
                  }),
                  if (status != 'DELIVERED') ...[
                    const SizedBox(height: 6),
                    TextField(
                      controller: reasonCtrl,
                      decoration: const InputDecoration(
                        labelText: 'Nguyên nhân giao thiếu / thất bại (QĐ10)',
                        border: OutlineInputBorder(),
                      ),
                    ),
                  ],
                  const SizedBox(height: 12),
                  SizedBox(
                    width: double.infinity,
                    child: FilledButton(
                      onPressed: () => Navigator.of(ctx).pop(true),
                      child: const Text('Lưu kết quả giao hàng'),
                    ),
                  ),
                ],
              ),
            ),
          );
        },
      ),
    );

    if (submit == true) {
      final itemsPayload = order.items.map((i) {
        return {
          'deliveryItemId': i.deliveryItemId,
          'deliveredQty':
              int.tryParse(deliveredCtrls[i.deliveryItemId]!.text.trim()) ?? 0,
          'damagedQty':
              int.tryParse(damagedCtrls[i.deliveryItemId]!.text.trim()) ?? 0,
        };
      }).toList();
      await _runAction(
        () => widget.api.completeDelivery(
          order.deliveryOrderId,
          status: status,
          reason: reasonCtrl.text.trim().isEmpty ? null : reasonCtrl.text.trim(),
          items: itemsPayload,
        ),
      );
    }

    reasonCtrl.dispose();
    for (final c in deliveredCtrls.values) {
      c.dispose();
    }
    for (final c in damagedCtrls.values) {
      c.dispose();
    }
  }

  Future<void> _openHandoverSheet(DeliveryOrderDto order) async {
    final reasonCtrl = TextEditingController();
    final receivedCtrls = {
      for (final i in order.items)
        i.deliveryItemId: TextEditingController(text: '${i.deliveredQty}'),
    };

    final submit = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (ctx) => Padding(
        padding: EdgeInsets.fromLTRB(
          16,
          16,
          16,
          MediaQuery.of(ctx).viewInsets.bottom + 20,
        ),
        child: SingleChildScrollView(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                'Xác nhận bàn giao ${order.deliveryCode}',
                style: Theme.of(ctx).textTheme.titleMedium?.copyWith(
                      fontWeight: FontWeight.bold,
                    ),
              ),
              const Text(
                'Nếu số thực nhận khác số xuất kho hoặc có hàng hỏng, hệ thống tự động lập biên bản đối soát (QĐ11).',
                style: TextStyle(fontSize: 12, color: Colors.grey),
              ),
              const SizedBox(height: 10),
              ...order.items.map((item) {
                return Padding(
                  padding: const EdgeInsets.only(bottom: 10),
                  child: TextField(
                    controller: receivedCtrls[item.deliveryItemId],
                    keyboardType: TextInputType.number,
                    decoration: InputDecoration(
                      labelText:
                          '${item.itemName} (Xuất: ${item.issuedQty}, Giao: ${item.deliveredQty}, Hỏng: ${item.damagedQty})',
                      border: const OutlineInputBorder(),
                      isDense: true,
                    ),
                  ),
                );
              }),
              TextField(
                controller: reasonCtrl,
                decoration: const InputDecoration(
                  labelText: 'Ghi chú / Nguyên nhân chênh lệch (nếu có)',
                  border: OutlineInputBorder(),
                ),
              ),
              const SizedBox(height: 12),
              SizedBox(
                width: double.infinity,
                child: FilledButton(
                  onPressed: () => Navigator.of(ctx).pop(true),
                  style: FilledButton.styleFrom(
                    backgroundColor: Colors.green.shade700,
                  ),
                  child: const Text('Xác nhận người dân đã nhận'),
                ),
              ),
            ],
          ),
        ),
      ),
    );

    if (submit == true) {
      final itemsPayload = order.items.map((i) {
        return {
          'deliveryItemId': i.deliveryItemId,
          'receivedQty':
              int.tryParse(receivedCtrls[i.deliveryItemId]!.text.trim()) ?? 0,
        };
      }).toList();
      await _runAction(
        () => widget.api.confirmHandover(
          order.deliveryOrderId,
          reason: reasonCtrl.text.trim().isEmpty ? null : reasonCtrl.text.trim(),
          items: itemsPayload,
        ),
      );
    }

    reasonCtrl.dispose();
    for (final c in receivedCtrls.values) {
      c.dispose();
    }
  }

  @override
  Widget build(BuildContext context) {
    return RefreshIndicator(
      onRefresh: () async {
        setState(_load);
        await _future;
      },
      child: FutureBuilder<DeliveryBoardData>(
        future: _future,
        builder: (context, snapshot) {
          if (snapshot.connectionState == ConnectionState.waiting) {
            return const Center(child: CircularProgressIndicator());
          }
          if (snapshot.hasError) {
            return ListView(
              padding: const EdgeInsets.all(20),
              children: [
                Text('Lỗi tải bảng giao hàng: ${snapshot.error}'),
                const SizedBox(height: 10),
                ElevatedButton(
                  onPressed: () => setState(_load),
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
                'Phiếu đã xuất kho chờ nhận giao (${data.readyVouchers.length})',
                style: Theme.of(context).textTheme.titleSmall?.copyWith(
                      fontWeight: FontWeight.bold,
                    ),
              ),
              const SizedBox(height: 6),
              if (data.readyVouchers.isEmpty)
                const Card(
                  child: Padding(
                    padding: EdgeInsets.all(14),
                    child: Text('Chưa có phiếu xuất nào chờ nhận vận chuyển.'),
                  ),
                )
              else
                ...data.readyVouchers.map((v) {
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
                                  '${v.voucherCode} → ${v.requestCode}',
                                  style: const TextStyle(fontWeight: FontWeight.bold),
                                ),
                              ),
                              Chip(
                                label: Text('Mức ${v.urgencyLevel}'),
                                backgroundColor: v.urgencyLevel >= 4
                                    ? Colors.red.shade100
                                    : Colors.orange.shade100,
                                visualDensity: VisualDensity.compact,
                              ),
                            ],
                          ),
                          Text(
                            'Từ: ${v.warehouseName}\nĐến: ${v.areaName} — ${v.addressDetail}\nLiên hệ: ${v.contactName} (${v.contactPhone})',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                          const Divider(height: 12),
                          ...v.items.map(
                            (it) => Text(
                              '• ${it.itemName}: ${it.actualIssuedQty} ${it.unit}',
                              style: const TextStyle(fontSize: 13),
                            ),
                          ),
                          const SizedBox(height: 8),
                          Wrap(
                            spacing: 8,
                            runSpacing: 6,
                            children: [
                              FilledButton.icon(
                                onPressed: _busy
                                    ? null
                                    : () => _runAction(
                                        () => widget.api.claimVoucherForDelivery(v.voucherId),
                                      ),
                                icon: const Icon(Icons.local_shipping),
                                label: const Text('Nhận đơn giao hàng'),
                              ),
                              OutlinedButton.icon(
                                onPressed: () => _openUrl(v.googleMapsDirUrl),
                                icon: const Icon(Icons.directions, size: 18),
                                label: const Text('Chỉ đường'),
                              ),
                              OutlinedButton.icon(
                                onPressed: () => _callRecipient(v.contactPhone),
                                icon: const Icon(Icons.phone, size: 18),
                                label: const Text('Gọi'),
                              ),
                            ],
                          ),
                        ],
                      ),
                    ),
                  );
                }),
              const SizedBox(height: 14),
              Text(
                'Đơn giao hàng (${data.activeDeliveries.length})',
                style: Theme.of(context).textTheme.titleSmall?.copyWith(
                      fontWeight: FontWeight.bold,
                    ),
              ),
              const SizedBox(height: 6),
              if (data.activeDeliveries.isEmpty)
                const Card(
                  child: Padding(
                    padding: EdgeInsets.all(14),
                    child: Text('Chưa có đơn giao hàng nào.'),
                  ),
                )
              else
                ...data.activeDeliveries.map((d) {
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
                                  '${d.deliveryCode} · ${d.requestCode}',
                                  style: const TextStyle(fontWeight: FontWeight.bold),
                                ),
                              ),
                              Chip(
                                label: Text(
                                  d.confirmedByRequester ? 'Đã bàn giao' : d.status,
                                  style: TextStyle(
                                    color: d.confirmedByRequester
                                        ? Colors.white
                                        : Colors.black87,
                                    fontSize: 11,
                                  ),
                                ),
                                backgroundColor: d.confirmedByRequester
                                    ? Colors.green.shade700
                                    : Colors.blue.shade100,
                                visualDensity: VisualDensity.compact,
                              ),
                            ],
                          ),
                          Text(
                            'Kho: ${d.warehouseName} → ${d.areaName}\nNgười nhận: ${d.contactName} (${d.contactPhone})',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                          const Divider(height: 12),
                          ...d.items.map(
                            (it) => Text(
                              '• ${it.itemName}: Xuất ${it.issuedQty}, Giao ${it.deliveredQty}, Hỏng ${it.damagedQty}, Nhận ${it.receivedQty ?? "-"} ${it.unit}',
                              style: const TextStyle(fontSize: 12),
                            ),
                          ),
                          const SizedBox(height: 8),
                          Wrap(
                            spacing: 8,
                            runSpacing: 6,
                            children: [
                              if (d.status == 'ASSIGNED')
                                FilledButton.icon(
                                  onPressed: _busy
                                      ? null
                                      : () => _runAction(
                                          () => widget.api.startDelivery(d.deliveryOrderId),
                                        ),
                                  icon: const Icon(Icons.play_arrow),
                                  label: const Text('Xuất phát giao hàng'),
                                ),
                              if (d.status == 'IN_TRANSIT')
                                FilledButton.icon(
                                  onPressed: _busy
                                      ? null
                                      : () => _openCompleteSheet(d),
                                  style: FilledButton.styleFrom(
                                    backgroundColor: Colors.orange.shade800,
                                  ),
                                  icon: const Icon(Icons.assignment_turned_in),
                                  label: const Text('Cập nhật kết quả giao'),
                                ),
                              if (!d.confirmedByRequester &&
                                  (d.status == 'DELIVERED' ||
                                      d.status == 'PARTIAL' ||
                                      d.status == 'FAILED'))
                                FilledButton.icon(
                                  onPressed: _busy
                                      ? null
                                      : () => _openHandoverSheet(d),
                                  style: FilledButton.styleFrom(
                                    backgroundColor: Colors.green.shade700,
                                  ),
                                  icon: const Icon(Icons.verified),
                                  label: const Text('Xác nhận bàn giao'),
                                ),
                              OutlinedButton.icon(
                                onPressed: () => _openUrl(d.googleMapsDirUrl),
                                icon: const Icon(Icons.directions, size: 18),
                                label: const Text('Google Maps'),
                              ),
                              OutlinedButton.icon(
                                onPressed: () => _callRecipient(d.contactPhone),
                                icon: const Icon(Icons.phone, size: 18),
                                label: const Text('Gọi'),
                              ),
                            ],
                          ),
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
}
