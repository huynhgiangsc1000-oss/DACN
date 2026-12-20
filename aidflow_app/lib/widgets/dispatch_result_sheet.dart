import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';
import '../models/emergency_models.dart';

Future<void> showDispatchResultSheet(
  BuildContext context,
  EmergencyDispatchResult result,
) {
  return showModalBottomSheet(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    shape: const RoundedRectangleBorder(
      borderRadius: BorderRadius.vertical(top: Radius.circular(20)),
    ),
    builder: (ctx) => DraggableScrollableSheet(
      initialChildSize: 0.88,
      minChildSize: 0.5,
      maxChildSize: 0.96,
      expand: false,
      builder: (_, scrollController) => DispatchResultContent(
        result: result,
        scrollController: scrollController,
      ),
    ),
  );
}

class DispatchResultContent extends StatelessWidget {
  final EmergencyDispatchResult result;
  final ScrollController scrollController;

  const DispatchResultContent({
    super.key,
    required this.result,
    required this.scrollController,
  });

  Color _dangerColor(int level) {
    switch (level) {
      case 4:
        return Colors.red.shade700;
      case 3:
        return Colors.orange.shade800;
      case 2:
        return Colors.blue.shade700;
      default:
        return Colors.grey.shade700;
    }
  }

  Future<void> _openUrl(BuildContext context, String url) async {
    final uri = Uri.tryParse(url);
    if (uri == null) return;
    if (!await launchUrl(uri, mode: LaunchMode.externalApplication)) {
      if (context.mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text('Không mở được Google Maps.')),
        );
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final color = _dangerColor(result.dangerLevel);
    final googlePointUrl =
        'https://www.google.com/maps?q=${result.latitude},${result.longitude}';

    return ListView(
      controller: scrollController,
      padding: const EdgeInsets.fromLTRB(16, 12, 16, 28),
      children: [
        Center(
          child: Container(
            width: 44,
            height: 4,
            margin: const EdgeInsets.only(bottom: 12),
            decoration: BoxDecoration(
              color: Colors.grey.shade400,
              borderRadius: BorderRadius.circular(2),
            ),
          ),
        ),
        Row(
          children: [
            Icon(Icons.emergency, color: color, size: 28),
            const SizedBox(width: 8),
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    'Đã tiếp nhận & điều phối ${result.requestCode}',
                    style: Theme.of(context).textTheme.titleMedium?.copyWith(
                          fontWeight: FontWeight.bold,
                        ),
                  ),
                  Text(
                    'Kênh: ${result.channel} · Khu vực: ${result.areaName} · Trạng thái: ${result.status}',
                    style: Theme.of(context).textTheme.bodySmall,
                  ),
                ],
              ),
            ),
            IconButton(
              onPressed: () => Navigator.of(context).pop(),
              icon: const Icon(Icons.close),
            ),
          ],
        ),
        const SizedBox(height: 12),

        // AI Danger Assessment Card
        Card(
          elevation: 0,
          color: color.withValues(alpha: 0.08),
          shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(14),
            side: BorderSide(color: color.withValues(alpha: 0.35)),
          ),
          child: Padding(
            padding: const EdgeInsets.all(14),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  mainAxisAlignment: MainAxisAlignment.spaceBetween,
                  children: [
                    Chip(
                      backgroundColor: color,
                      label: Text(
                        'AI: ${result.dangerLabel} (Mức ${result.dangerLevel}/4)',
                        style: const TextStyle(
                          color: Colors.white,
                          fontWeight: FontWeight.bold,
                        ),
                      ),
                    ),
                    Text(
                      'Điểm rủi ro: ${result.riskScore}/100',
                      style: TextStyle(
                        fontWeight: FontWeight.bold,
                        color: color,
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 6),
                LinearProgressIndicator(
                  value: (result.riskScore / 100).clamp(0.0, 1.0),
                  color: color,
                  backgroundColor: Colors.white,
                  minHeight: 8,
                  borderRadius: BorderRadius.circular(4),
                ),
                const SizedBox(height: 10),
                Text(
                  result.aiSuggestion,
                  style: const TextStyle(fontWeight: FontWeight.w600),
                ),
                if (result.aiRationale.isNotEmpty) ...[
                  const SizedBox(height: 4),
                  Text(
                    result.aiRationale,
                    style: Theme.of(context).textTheme.bodySmall,
                  ),
                ],
                if (result.safetyReserveAdvice.isNotEmpty) ...[
                  const SizedBox(height: 8),
                  Container(
                    padding: const EdgeInsets.all(8),
                    decoration: BoxDecoration(
                      color: Colors.amber.shade50,
                      borderRadius: BorderRadius.circular(8),
                      border: Border.all(color: Colors.amber.shade300),
                    ),
                    child: Text(
                      result.safetyReserveAdvice,
                      style: const TextStyle(fontSize: 12),
                    ),
                  ),
                ],
              ],
            ),
          ),
        ),
        const SizedBox(height: 12),

        // Location + Google Maps
        Row(
          children: [
            Expanded(
              child: Text(
                'Vị trí: ${result.latitude.toStringAsFixed(5)}, ${result.longitude.toStringAsFixed(5)}',
                style: Theme.of(context).textTheme.bodySmall,
              ),
            ),
            TextButton.icon(
              onPressed: () => _openUrl(context, googlePointUrl),
              icon: const Icon(Icons.map_outlined, size: 18),
              label: const Text('Xem Google Maps'),
            ),
          ],
        ),

        if ((result.hotspotWarning ?? '').isNotEmpty) ...[
          const SizedBox(height: 8),
          Container(
            padding: const EdgeInsets.all(10),
            decoration: BoxDecoration(
              color: Colors.deepOrange.shade50,
              borderRadius: BorderRadius.circular(10),
              border: Border.all(color: Colors.deepOrange.shade300),
            ),
            child: Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Icon(Icons.hub, color: Colors.deepOrange.shade700, size: 20),
                const SizedBox(width: 8),
                Expanded(
                  child: Text(
                    result.hotspotWarning!,
                    style: TextStyle(
                      fontSize: 12,
                      color: Colors.deepOrange.shade900,
                      fontWeight: FontWeight.w500,
                    ),
                  ),
                ),
              ],
            ),
          ),
        ],
        if (result.autoTransferProposalsCreated > 0) ...[
          const SizedBox(height: 8),
          Container(
            padding: const EdgeInsets.all(10),
            decoration: BoxDecoration(
              color: Colors.indigo.shade50,
              borderRadius: BorderRadius.circular(10),
              border: Border.all(color: Colors.indigo.shade300),
            ),
            child: Row(
              children: [
                Icon(Icons.swap_horiz, color: Colors.indigo.shade700, size: 20),
                const SizedBox(width: 8),
                Expanded(
                  child: Text(
                    'Hệ thống đã tự động tạo ${result.autoTransferProposalsCreated} đề xuất bù tồn/dự trữ từ kho dư thừa gần nhất.',
                    style: TextStyle(
                      fontSize: 12,
                      color: Colors.indigo.shade900,
                      fontWeight: FontWeight.w500,
                    ),
                  ),
                ),
              ],
            ),
          ),
        ],
        const SizedBox(height: 6),

        // Dispatched Warehouses
        Text(
          'Kho gần nhất đã tự động điều phối ${result.allocationCode != null ? "(${result.allocationCode})" : ""}',
          style: Theme.of(context).textTheme.titleSmall?.copyWith(
                fontWeight: FontWeight.bold,
              ),
        ),
        const SizedBox(height: 8),
        if (result.dispatchedWarehouses.isEmpty)
          Card(
            color: Colors.orange.shade50,
            child: const Padding(
              padding: EdgeInsets.all(12),
              child: Text(
                'Kho gần nhất hiện chưa đủ hàng khả dụng để giữ chỗ tự động; yêu cầu đã chuyển sang trạng thái chờ nhập/điều hàng gấp.',
              ),
            ),
          )
        else
          ...result.dispatchedWarehouses.map(
            (wh) => Card(
              margin: const EdgeInsets.only(bottom: 10),
              child: Padding(
                padding: const EdgeInsets.all(12),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      children: [
                        const Icon(Icons.warehouse, color: Colors.blue),
                        const SizedBox(width: 8),
                        Expanded(
                          child: Text(
                            '${wh.warehouseName} (${wh.distanceKm} km)',
                            style: const TextStyle(fontWeight: FontWeight.bold),
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 4),
                    Text(
                      wh.address,
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                    if ((wh.managerPhone ?? '').isNotEmpty ||
                        (wh.managerName ?? '').isNotEmpty) ...[
                      const SizedBox(height: 4),
                      Text(
                        'Thủ kho phụ trách: ${wh.managerName ?? "Nhân viên kho"}'
                        '${(wh.managerPhone ?? "").isNotEmpty ? " · SĐT: ${wh.managerPhone}" : ""}',
                        style: TextStyle(
                          fontSize: 12,
                          fontWeight: FontWeight.w600,
                          color: Colors.blue.shade800,
                        ),
                      ),
                    ],
                    const Divider(height: 14),
                    ...wh.items.map(
                      (it) => Padding(
                        padding: const EdgeInsets.symmetric(vertical: 2),
                        child: Row(
                          children: [
                            Expanded(
                              child: Text(
                                '${it.itemName} (Lô ${it.batchCode})',
                              ),
                            ),
                            Text(
                              '${it.allocatedQty} ${it.unit}',
                              style: const TextStyle(
                                fontWeight: FontWeight.bold,
                                color: Colors.green,
                              ),
                            ),
                            if (it.fromSafetyReserveQty > 0) ...[
                              const SizedBox(width: 6),
                              Chip(
                                label: Text(
                                  'Dự trữ +${it.fromSafetyReserveQty}',
                                  style: const TextStyle(fontSize: 11),
                                ),
                                backgroundColor: Colors.deepPurple.shade50,
                                visualDensity: VisualDensity.compact,
                              ),
                            ],
                          ],
                        ),
                      ),
                    ),
                    const SizedBox(height: 8),
                    Row(
                      children: [
                        if ((wh.managerPhone ?? '').isNotEmpty) ...[
                          Expanded(
                            child: FilledButton.icon(
                              onPressed: () =>
                                  _openUrl(context, 'tel:${wh.managerPhone}'),
                              style: FilledButton.styleFrom(
                                backgroundColor: Colors.green.shade700,
                              ),
                              icon: const Icon(Icons.call, size: 18),
                              label: const Text('Gọi Thủ kho'),
                            ),
                          ),
                          const SizedBox(width: 8),
                        ],
                        Expanded(
                          child: OutlinedButton.icon(
                            onPressed: () =>
                                _openUrl(context, wh.googleMapsDirUrl),
                            icon: const Icon(Icons.directions, size: 18),
                            label: const Text('Chỉ đường'),
                          ),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
            ),
          ),

        if (result.unfulfilledItems.isNotEmpty) ...[
          const SizedBox(height: 8),
          Text(
            'Mặt hàng còn thiếu tại kho',
            style: Theme.of(context).textTheme.titleSmall?.copyWith(
                  fontWeight: FontWeight.bold,
                  color: Colors.red.shade700,
                ),
          ),
          const SizedBox(height: 6),
          ...result.unfulfilledItems.map(
            (u) => ListTile(
              dense: true,
              leading: const Icon(Icons.warning_amber, color: Colors.red),
              title: Text(u.itemName),
              subtitle: Text(u.reason),
              trailing: Text(
                'Thiếu ${u.missingQty} ${u.unit}',
                style: const TextStyle(
                  color: Colors.red,
                  fontWeight: FontWeight.bold,
                ),
              ),
            ),
          ),
        ],

        if (result.requiredEquipment.isNotEmpty) ...[
          const SizedBox(height: 10),
          Text(
            'Thiết bị & nhu yếu phẩm AI đề xuất',
            style: Theme.of(context).textTheme.titleSmall?.copyWith(
                  fontWeight: FontWeight.bold,
                ),
          ),
          const SizedBox(height: 6),
          ...result.requiredEquipment.map(
            (eq) => Card(
              margin: const EdgeInsets.only(bottom: 6),
              child: ListTile(
                dense: true,
                title: Text(
                  '${eq.name} — ${eq.recommendedQty} ${eq.unit}',
                  style: const TextStyle(fontWeight: FontWeight.w600),
                ),
                subtitle: Text('${eq.status} · ${eq.reason}'),
                trailing: Chip(
                  label: Text(eq.priority, style: const TextStyle(fontSize: 11)),
                  visualDensity: VisualDensity.compact,
                ),
              ),
            ),
          ),
        ],
      ],
    );
  }
}
