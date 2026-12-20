import 'package:flutter/material.dart';
import '../services/api_service.dart';

Future<bool?> showEmergencyProfileSheet(
  BuildContext context,
  AidFlowApiService api,
) async {
  final phoneCtrl = TextEditingController(text: api.profilePhone);
  final nameCtrl = TextEditingController(text: api.profileName);
  final noteCtrl = TextEditingController(text: api.profileNote);
  String? errorText;

  try {
    return await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (ctx) {
        return StatefulBuilder(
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
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Row(
                      children: [
                        CircleAvatar(
                          backgroundColor: Colors.red.shade50,
                          foregroundColor: Colors.red.shade700,
                          child: const Icon(Icons.verified_user),
                        ),
                        const SizedBox(width: 10),
                        const Expanded(
                          child: Text(
                            'Hồ sơ khẩn cấp SOS (Thiết lập 1 lần)',
                            style: TextStyle(
                              fontSize: 17,
                              fontWeight: FontWeight.bold,
                            ),
                          ),
                        ),
                        IconButton(
                          onPressed: () => Navigator.of(ctx).pop(false),
                          icon: const Icon(Icons.close),
                        ),
                      ],
                    ),
                    const SizedBox(height: 8),
                    Container(
                      padding: const EdgeInsets.all(10),
                      decoration: BoxDecoration(
                        color: Colors.blue.shade50,
                        borderRadius: BorderRadius.circular(10),
                        border: Border.all(color: Colors.blue.shade200),
                      ),
                      child: const Text(
                        'Lưu sẵn Họ tên & SĐT trên thiết bị để khi gặp nạn mở app là bấm SOS 1 chạm được ngay — không cần đăng nhập lại.',
                        style: TextStyle(fontSize: 12),
                      ),
                    ),
                    const SizedBox(height: 12),
                    TextField(
                      controller: phoneCtrl,
                      keyboardType: TextInputType.phone,
                      decoration: InputDecoration(
                        labelText: 'Số điện thoại của bạn *',
                        hintText: 'VD: 0901234567',
                        prefixIcon: const Icon(Icons.phone),
                        border: const OutlineInputBorder(),
                        errorText: errorText,
                      ),
                    ),
                    const SizedBox(height: 10),
                    TextField(
                      controller: nameCtrl,
                      decoration: const InputDecoration(
                        labelText: 'Họ và tên',
                        hintText: 'VD: Nguyễn Văn A (mặc định: Người dân cần cứu trợ)',
                        prefixIcon: Icon(Icons.person),
                        border: OutlineInputBorder(),
                      ),
                    ),
                    const SizedBox(height: 10),
                    TextField(
                      controller: noteCtrl,
                      maxLines: 2,
                      decoration: const InputDecoration(
                        labelText: 'Ghi chú y tế / gia đình (tùy chọn)',
                        hintText: 'VD: Nhà có người già, trẻ nhỏ hoặc bệnh nền...',
                        prefixIcon: Icon(Icons.medical_information),
                        border: OutlineInputBorder(),
                      ),
                    ),
                    const SizedBox(height: 14),
                    FilledButton.icon(
                      onPressed: () async {
                        final digits = phoneCtrl.text.replaceAll(RegExp(r'\D'), '');
                        if (digits.length < 9) {
                          setSheetState(() {
                            errorText = 'Vui lòng nhập SĐT hợp lệ (ít nhất 9 chữ số).';
                          });
                          return;
                        }
                        final finalName = nameCtrl.text.trim().isEmpty
                            ? 'Người dân cần cứu trợ'
                            : nameCtrl.text.trim();
                        await api.saveEmergencyProfile(
                          name: finalName,
                          phone: phoneCtrl.text.trim(),
                          note: noteCtrl.text.trim(),
                        );
                        if (ctx.mounted) {
                          Navigator.of(ctx).pop(true);
                        }
                      },
                      style: FilledButton.styleFrom(
                        backgroundColor: Colors.red.shade700,
                        padding: const EdgeInsets.symmetric(vertical: 12),
                      ),
                      icon: const Icon(Icons.save),
                      label: const Text('Lưu hồ sơ vào thiết bị'),
                    ),
                    if (api.hasSavedProfile) ...[
                      const SizedBox(height: 8),
                      OutlinedButton.icon(
                        onPressed: () async {
                          await api.clearEmergencyProfile();
                          if (ctx.mounted) {
                            Navigator.of(ctx).pop(true);
                          }
                        },
                        style: OutlinedButton.styleFrom(
                          foregroundColor: Colors.orange.shade800,
                        ),
                        icon: const Icon(Icons.person_off_outlined),
                        label: const Text('Xóa hồ sơ (dùng chế độ khách)'),
                      ),
                    ],
                    const SizedBox(height: 6),
                    TextButton(
                      onPressed: () => Navigator.of(ctx).pop(false),
                      child: const Text('Để sau — Vào SOS ngay'),
                    ),
                  ],
                ),
              ),
            );
          },
        );
      },
    );
  } finally {
    phoneCtrl.dispose();
    nameCtrl.dispose();
    noteCtrl.dispose();
  }
}
