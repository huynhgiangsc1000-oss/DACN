import 'package:flutter_test/flutter_test.dart';
import 'package:aidflow_app/main.dart';
import 'package:aidflow_app/services/api_service.dart';

void main() {
  testWidgets('AidFlow SOS app renders all 5 navigation tabs', (
    WidgetTester tester,
  ) async {
    final api = AidFlowApiService();
    await tester.pumpWidget(AidFlowEmergencyApp(api: api));

    expect(find.text('AidFlow SOS · Cứu trợ tự động'), findsOneWidget);
    expect(find.text('KHẨN CẤP'), findsOneWidget);
    expect(find.text('Cài SĐT 1 lần'), findsOneWidget);
    expect(find.text('Hotline'), findsOneWidget);
    expect(find.text('Thủ kho'), findsOneWidget);
    expect(find.text('Giao hàng'), findsOneWidget);
    expect(find.text('Lịch sử'), findsOneWidget);
  });
}
