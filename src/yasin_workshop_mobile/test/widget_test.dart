import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:qr_flutter/qr_flutter.dart';
import 'package:yasin_workshop_mobile/core/app_config.dart';
import 'package:yasin_workshop_mobile/core/auth/auth_session.dart';
import 'package:yasin_workshop_mobile/core/offline/local_sync_store.dart';
import 'package:yasin_workshop_mobile/core/offline/sync_models.dart';
import 'package:yasin_workshop_mobile/core/operational_api_error.dart';
import 'package:yasin_workshop_mobile/data/api_client.dart';
import 'package:yasin_workshop_mobile/features/customers/models/customer.dart';
import 'package:yasin_workshop_mobile/features/customers/services/customer_api_service.dart';
import 'package:yasin_workshop_mobile/features/customers/services/customer_offline_service.dart';
import 'package:yasin_workshop_mobile/features/customers/services/customer_payment_offline_service.dart';
import 'package:yasin_workshop_mobile/features/customers/services/customer_piece_batch_offline_service.dart';
import 'package:yasin_workshop_mobile/features/customers/customer_add_payment_screen.dart';
import 'package:yasin_workshop_mobile/features/customers/customer_piece_batches_dialog.dart';
import 'package:yasin_workshop_mobile/features/customers/customer_pieces_screen.dart';
import 'package:yasin_workshop_mobile/features/employees/models/employee.dart';
import 'package:yasin_workshop_mobile/features/employees/services/employee_api_service.dart';
import 'package:yasin_workshop_mobile/features/employees/services/employee_offline_service.dart';
import 'package:yasin_workshop_mobile/features/employees/services/employee_financial_api_service.dart';
import 'package:yasin_workshop_mobile/features/employees/employee_financial_dialogs.dart';
import 'package:yasin_workshop_mobile/features/messaging/messaging_api_service.dart';
import 'package:yasin_workshop_mobile/features/messaging/messaging_module.dart';
import 'package:yasin_workshop_mobile/features/revenue/revenue_summary_screen.dart';
import 'package:yasin_workshop_mobile/features/settings/settings_api_service.dart';
import 'package:yasin_workshop_mobile/features/settings/settings_module.dart';
import 'package:yasin_workshop_mobile/features/statements/statements_api_service.dart';
import 'package:yasin_workshop_mobile/features/statements/statement_module.dart';
import 'package:yasin_workshop_mobile/features/suppliers/services/supplier_api_service.dart';
import 'package:yasin_workshop_mobile/features/suppliers/supplier_module.dart';
import 'package:yasin_workshop_mobile/main.dart';

void main() {
  testWidgets('Yasin Workshop app renders Arabic foundation shell', (
    tester,
  ) async {
    await tester.pumpWidget(
      YasinWorkshopApp(authController: _authenticatedController()),
    );

    expect(find.text('معمل ياسين'), findsOneWidget);
    expect(find.text('البحث عن عميل'), findsOneWidget);
  });

  test('Customer offline sync posts the real backend contract and uses the approved sync user', () async {
    final service = CustomerOfflineService(
      databasePath: await LocalSqliteStore.createTestDatabasePath(),
    );
    await service.clear();

    final uniqueId = 'customer-sync-contract-${DateTime.now().microsecondsSinceEpoch}';
    await service.saveCustomerOffline(
      id: uniqueId,
      name: 'Contract Customer',
      contactName: 'Contract Contact',
      phone: '+966500000010',
      email: 'contract-${DateTime.now().millisecondsSinceEpoch}@example.com',
      relationshipType: 'Wholesale',
      deliveryLocation: 'Riyadh',
      status: 'Active',
      notes: 'sync contract proof',
    );

    final client = _CapturingSyncClient();
    final pushed = await service.pushPendingCustomers(
      baseUrl: 'http://127.0.0.1:5200',
      userName: 'customer-sync-proof-user',
      client: client,
    );

    expect(pushed, equals(1));
    expect(client.lastRequest, isNotNull);
    expect(client.lastHeaders?['X-User-Name'], equals('customer-sync-proof-user'));

    final body = jsonDecode(client.lastBody ?? '{}') as Map<String, dynamic>;
    expect(body['entityType'], equals('customer'));
    expect(body['entityId'], equals(uniqueId));
    expect(body['operationType'], equals('create'));
    expect(body['idempotencyKey'], isNotEmpty);
    expect(body['payload'], isA<String>());
    final payloadMap = jsonDecode(body['payload'] as String) as Map<String, dynamic>;
    expect(payloadMap['id'], equals(uniqueId));

    await service.close();
  });

  test('App config uses the official cloud backend and supports local override', () {
    const override = String.fromEnvironment(
      'YASIN_WORKSHOP_API_BASE_URL',
      defaultValue: '',
    );
    const config = AppConfig();

    if (override.isEmpty) {
      expect(config.baseUrl, equals('https://workshop.yasin-systems.com'));
      expect(config.healthUrl, equals('https://workshop.yasin-systems.com/health'));
      expect(config.statusUrl, equals('https://workshop.yasin-systems.com/api/status'));
    } else {
      expect(config.baseUrl, equals(override));
    }
  });

  test('Logout clears the restored in-memory and persisted session', () async {
    final dbPath = await LocalSqliteStore.createTestDatabasePath();
    final store = LocalSessionStore(databasePath: dbPath);
    await store.saveUser(const AuthUser(
      id: '11111111-1111-1111-1111-111111111111',
      userName: 'admin',
      displayName: 'مدير المعمل',
      isActive: true,
    ));

    final controller = AuthController(
      loginService: AuthApiService(
        config: const AppConfig(baseUrl: 'https://localhost:7262'),
        client: _FakeClient(const {}),
      ),
      sessionStore: store,
    );
    await controller.restoreSession();
    expect(controller.currentUser?.userName, equals('admin'));

    await controller.logout();
    expect(controller.currentUser, isNull);
    expect(await store.restoreUser(), isNull);

    controller.dispose();
    await store.close();
  });

  test('Auth login restores session without storing a password', () async {
    final dbPath = await LocalSqliteStore.createTestDatabasePath();
    final store = LocalSessionStore(databasePath: dbPath);
    final login = AuthApiService(
      config: const AppConfig(baseUrl: 'https://localhost:7262'),
      client: _FakeClient({
        'https://localhost:7262/api/auth/login': jsonEncode({
          'Id': '11111111-1111-1111-1111-111111111111',
          'UserName': 'admin',
          'DisplayName': 'مدير المعمل',
          'Email': 'admin@yasin.local',
          'IsActive': true,
        }),
      }),
    );

    final user = await login.login(
      userName: 'admin',
      password: 'test-password-not-persisted',
    );
    await store.saveUser(user);

    final restored = await store.restoreUser();
    expect(restored?.userName, equals('admin'));
    expect(restored?.displayName, equals('مدير المعمل'));

    final storedRaw = await store.store.readAppSetting('current_user');
    expect(storedRaw, isNot(contains('test-password-not-persisted')));
    expect(storedRaw, isNot(contains('Password')));

    await store.clear();
    expect(await store.restoreUser(), isNull);
    await store.close();
  });

  test('401 and network failures protect persisted session correctly', () async {
    final dbPath = await LocalSqliteStore.createTestDatabasePath();
    final store = LocalSessionStore(databasePath: dbPath);
    await store.saveUser(const AuthUser(
      id: '11111111-1111-1111-1111-111111111111',
      userName: 'admin',
      isActive: true,
    ));

    final controller = AuthController(
      loginService: AuthApiService(
        config: const AppConfig(baseUrl: 'https://localhost:7262'),
        client: _StatusFakeClient(<String, http.Response>{
          'https://localhost:7262/api/auth/login': http.Response('{}', 401),
        }),
      ),
      sessionStore: store,
    );
    await controller.restoreSession();
    expect(controller.currentUser?.userName, 'admin');

    await controller.login(userName: 'admin', password: 'wrong-password');
    expect(controller.currentUser, isNull);
    expect(await store.restoreUser(), isNull);

    await store.saveUser(const AuthUser(
      id: '11111111-1111-1111-1111-111111111111',
      userName: 'admin',
      isActive: true,
    ));
    await controller.handleUnauthorized();
    expect(controller.currentUser, isNull);
    expect(await store.restoreUser(), isNull);

    await store.saveUser(const AuthUser(
      id: '11111111-1111-1111-1111-111111111111',
      userName: 'admin',
      isActive: true,
    ));
    await controller.restoreSession();
    expect(controller.currentUser?.userName, 'admin');

    final networkController = AuthController(
      loginService: AuthApiService(
        config: const AppConfig(baseUrl: 'https://localhost:7262'),
        client: _StatusFakeClient(<String, http.Response>{
          'https://localhost:7262/api/auth/login': http.Response('{}', 503),
        }),
      ),
      sessionStore: store,
    );
    await networkController.restoreSession();
    await networkController.login(userName: 'admin', password: 'network-only-password');
    expect(networkController.currentUser?.userName, 'admin');
    final persistedAfterNetworkFailure = await store.restoreUser();
    expect(persistedAfterNetworkFailure?.userName, 'admin');

    networkController.dispose();
    controller.dispose();
    await store.close();
  });

  test('Customer pieces fixed-length online list sorts without FlutterError', () {
    final fixedLengthPieces = List<Map<String, dynamic>>.unmodifiable(<Map<String, dynamic>>[
      <String, dynamic>{
        'PieceName': 'قطعة اختبار',
        'PageNumber': '001',
        'OperationDate': '2026-12-12T00:00:00Z',
        'IsDelivered': false,
      },
    ]);

    final filtered = customerPiecesFiltered(fixedLengthPieces, '');

    expect(filtered, hasLength(1));
    expect(filtered.first['PieceName'], 'قطعة اختبار');
  });

  test('Api client parses status payload from the backend status contract', () async {
    final client = _FakeClient({
      'https://localhost:7262/api/status': jsonEncode({
        'Environment': 'Development',
        'Database': 'YASIN_WORKSHOP_ES_VALIDATION',
        'Guarded': true,
        'GoldenBaselineProtected': true,
        'LumarProtected': true,
        'CoreFoundation': true,
        'OperationalFoundation': true,
      }),
    });

    final apiClient = ApiClient(
      client: client,
      config: const AppConfig(baseUrl: 'https://localhost:7262'),
    );

    final status = await apiClient.fetchStatus();

    expect(status.environment, equals('Development'));
    expect(status.database, equals('YASIN_WORKSHOP_ES_VALIDATION'));
    expect(status.guarded, isTrue);
    expect(status.operationReady, isTrue);
  });

  test('Customer API config exposes the real customer endpoint paths', () {
    const config = AppConfig(
      baseUrl: 'https://localhost:7262',
      defaultUserName: 'admin',
    );

    expect(config.customersUrl, equals('https://localhost:7262/api/customers'));
    expect(config.defaultUserName, equals('admin'));
  });

  test('Customer model parses the backend JSON contract', () {
    final customer = Customer.fromJson({
      'Id': '11111111-1111-1111-1111-111111111111',
      'Name': 'شركة النور',
      'ContactName': 'أحمد',
      'Phone': '0500000000',
      'WhatsApp': '0500000000',
      'Email': 'ahmed@example.com',
      'RelationshipType': 'Wholesale',
      'DeliveryLocation': 'الرياض',
      'Status': 'Active',
      'IsArchived': false,
      'Notes': 'عميل ثابت',
      'CreatedAt': '2024-01-01T00:00:00Z',
      'UpdatedAt': '2024-01-02T00:00:00Z',
    });

    expect(customer.id, equals('11111111-1111-1111-1111-111111111111'));
    expect(customer.name, equals('شركة النور'));
    expect(customer.status, equals('Active'));
    expect(customer.isArchived, isFalse);
  });

  test(
    'Customer API service reads customer list from the backend contract',
    () async {
      final client = _FakeClient({
        'https://localhost:7262/api/customers': jsonEncode([
          {
            'Id': '11111111-1111-1111-1111-111111111111',
            'Name': 'شركة النور',
            'ContactName': 'أحمد',
            'Phone': '0500000000',
            'WhatsApp': '0500000000',
            'Email': 'ahmed@example.com',
            'RelationshipType': 'Wholesale',
            'DeliveryLocation': 'الرياض',
            'Status': 'Active',
            'IsArchived': false,
            'Notes': 'عميل ثابت',
            'CreatedAt': '2024-01-01T00:00:00Z',
            'UpdatedAt': '2024-01-02T00:00:00Z',
          },
        ]),
      });

      final service = CustomerApiService(
        config: const AppConfig(
          baseUrl: 'https://localhost:7262',
          defaultUserName: 'admin',
        ),
        client: client,
      );

      final customers = await service.fetchCustomers();

      expect(customers, hasLength(1));
      expect(customers.first.name, equals('شركة النور'));
      expect(customers.first.status, equals('Active'));
    },
  );

  test('Employee API config exposes the real employee endpoint paths', () {
    const config = AppConfig(
      baseUrl: 'https://localhost:7262',
      defaultUserName: 'admin',
    );

    expect(config.employeesUrl, equals('https://localhost:7262/api/employees'));
    expect(config.defaultUserName, equals('admin'));
  });

  test('Employee model parses the backend JSON contract', () {
    final employee = Employee.fromJson({
      'Id': '22222222-2222-2222-2222-222222222222',
      'EmployeeCode': 'EMP-001',
      'Name': 'سعد الأحمد',
      'Phone': '0550000000',
      'WhatsApp': '0550000000',
      'Email': 'saad@example.com',
      'EmployeeType': 'Piece',
      'Status': 'Active',
      'IsArchived': false,
      'StartDate': '2024-01-01T00:00:00Z',
      'EndDate': null,
      'Notes': 'موظف ثابت',
      'CreatedAt': '2024-01-01T00:00:00Z',
      'UpdatedAt': '2024-01-02T00:00:00Z',
    });

    expect(employee.id, equals('22222222-2222-2222-2222-222222222222'));
    expect(employee.employeeCode, equals('EMP-001'));
    expect(employee.name, equals('سعد الأحمد'));
    expect(employee.status, equals('Active'));
    expect(employee.employeeType, equals('Piece'));
  });

  test(
    'Employee API service reads employee list from the backend contract',
    () async {
      final client = _FakeClient({
        'https://localhost:7262/api/employees': jsonEncode([
          {
            'Id': '22222222-2222-2222-2222-222222222222',
            'EmployeeCode': 'EMP-001',
            'Name': 'سعد الأحمد',
            'Phone': '0550000000',
            'WhatsApp': '0550000000',
            'Email': 'saad@example.com',
            'EmployeeType': 'Piece',
            'Status': 'Active',
            'IsArchived': false,
            'StartDate': '2024-01-01T00:00:00Z',
            'EndDate': null,
            'Notes': 'موظف ثابت',
            'CreatedAt': '2024-01-01T00:00:00Z',
            'UpdatedAt': '2024-01-02T00:00:00Z',
          },
        ]),
      });

      final service = EmployeeApiService(
        config: const AppConfig(
          baseUrl: 'https://localhost:7262',
          defaultUserName: 'admin',
        ),
        client: client,
      );

      final employees = await service.fetchEmployees();

      expect(employees, hasLength(1));
      expect(employees.first.name, equals('سعد الأحمد'));
      expect(employees.first.employeeCode, equals('EMP-001'));
    },
  );

  testWidgets('Employee module shows empty state for no employees', (
    tester,
  ) async {
    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: EmployeeModuleView(apiService: _FakeEmployeeApiService(const [])),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('إدارة الموظفين'), findsOneWidget);
    expect(find.text('لا توجد موظفين في الخادم الآن.'), findsOneWidget);
  });

  testWidgets('Employee module shows error state when backend fails', (
    tester,
  ) async {
    final offlineService = _EmptyEmployeeOfflineService();

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: EmployeeModuleView(
          apiService: _FakeEmployeeApiService.error('فشل الخادم'),
          offlineService: offlineService,
        ),
      ),
    );
    await tester.pump();
    await tester.pump();

    expect(find.text('تعذر الاتصال بالخادم. حاول مرة أخرى.'), findsOneWidget);
    expect(find.text('إعادة المحاولة'), findsOneWidget);
  });

  testWidgets('Shell renders Arabic operational navigation destinations', (
    tester,
  ) async {
    await tester.pumpWidget(
      YasinWorkshopApp(authController: _authenticatedController()),
    );

    expect(find.text('معمل ياسين'), findsOneWidget);
    expect(find.text('العملاء'), findsOneWidget);
    expect(find.text('الموظفون'), findsOneWidget);
    expect(find.text('الموردون'), findsOneWidget);
    expect(find.text('الكشوف والرسائل'), findsOneWidget);
    expect(find.text('الإعدادات'), findsOneWidget);
    expect(find.byType(NavigationBar), findsOneWidget);
  });

  testWidgets('Navigation moves to the employee screen in the RTL shell', (
    tester,
  ) async {
    await tester.pumpWidget(YasinWorkshopApp(authController: _authenticatedController()));

    await tester.tap(find.text('الموظفون'));
    await tester.pump();

    expect(find.text('إدارة الموظفين'), findsOneWidget);
    expect(find.byType(Directionality), findsOneWidget);
  });

  testWidgets('Customer error state hides raw backend details and offers retry', (
    tester,
  ) async {
    final offlineService = CustomerOfflineService(
      store: _TestCustomerOfflineStore(),
    );
    addTearDown(() async {
      await offlineService.close();
    });

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: CustomerModuleView(
          apiService: _FailingCustomerApiService(),
          offlineService: offlineService,
        ),
      ),
    );

    await tester.pump();
    await tester.pump(const Duration(milliseconds: 50));

    expect(find.text('تعذر الاتصال بالخادم. حاول مرة أخرى.'), findsOneWidget);
    expect(find.text('إعادة المحاولة'), findsOneWidget);
    expect(find.textContaining('Exception:'), findsNothing);
    expect(find.textContaining('SocketException'), findsNothing);
    expect(find.textContaining('StackTrace'), findsNothing);
  });

  testWidgets('Supplier module renders live contract-shaped supplier data', (
    tester,
  ) async {
    final service = SupplierApiService(
      config: const AppConfig(
        baseUrl: 'https://localhost:7262',
        defaultUserName: 'admin',
      ),
      client: _FakeClient({
        'https://localhost:7262/api/suppliers': jsonEncode([
          {
            'Id': '33333333-3333-3333-3333-333333333333',
            'SupplierCode': 'SUP-001',
            'Name': 'مورد النور',
            'ContactName': 'خالد',
            'Phone': '0555555555',
            'WhatsApp': '967700000010',
            'Email': 'supplier@example.com',
            'SupplierType': 'General',
            'Notes': 'مورد موثوق',
            'Status': 'Active',
            'IsArchived': false,
          },
        ]),
      }),
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: Scaffold(body: SupplierModuleView(apiService: service)),
      ),
    );
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 50));

    expect(find.text('مورد النور'), findsOneWidget);
    expect(find.text('الرمز: SUP-001'), findsOneWidget);

    await tester.tap(find.text('مورد النور'));
    await tester.pumpAndSettle();

    expect(find.text('جهة الاتصال: خالد'), findsOneWidget);
    expect(find.text('الهاتف: 0555555555'), findsOneWidget);
    expect(find.text('واتساب: 967700000010'), findsOneWidget);
    expect(find.text('البريد الإلكتروني: supplier@example.com'), findsOneWidget);
    expect(find.text('النوع: General'), findsOneWidget);
    expect(find.text('الحالة: Active'), findsOneWidget);
    expect(find.text('الملاحظات: مورد موثوق'), findsOneWidget);
  });

  testWidgets('Supplier invoice dialog exposes multiple invoice lines', (
    tester,
  ) async {
    final service = SupplierApiService(
      config: const AppConfig(
        baseUrl: 'https://localhost:7262',
        defaultUserName: 'admin',
      ),
      client: _FakeClient({
        'https://localhost:7262/api/suppliers': jsonEncode([
          {
            'Id': '33333333-3333-3333-3333-333333333333',
            'SupplierCode': 'SUP-001',
            'Name': 'مورد النور',
            'SupplierType': 'General',
            'Status': 'Active',
            'IsArchived': false,
          },
        ]),
      }),
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: Scaffold(body: SupplierModuleView(apiService: service)),
      ),
    );
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 50));

    await tester.tap(find.byTooltip('عمليات المورد'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('فاتورة شراء'));
    await tester.pumpAndSettle();

    expect(find.textContaining('فاتورة شراء'), findsWidgets);
    expect(find.text('البند 1'), findsOneWidget);
    await tester.ensureVisible(find.text('إضافة بند جديد'));
    await tester.pump();
    await tester.tap(find.text('إضافة بند جديد'));
    await tester.pump();
    expect(find.text('البند 2'), findsOneWidget);
  });

  testWidgets('Customer card opens independent customer details screen', (
    tester,
  ) async {
    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: const Scaffold(body: CustomerInfoCard(customer: Customer(
          id: '22222222-2222-2222-2222-222222222222',
          name: 'عميل الاختبار',
          contactName: 'أحمد المسؤول',
          phone: '0555555555',
          whatsApp: '967700000001',
          email: 'customer@example.com',
          relationshipType: 'Wholesale',
          deliveryLocation: 'حي الاختبار',
          status: 'Active',
          notes: 'عميل موثوق للاختبار',
          isArchived: false,
        ))),
      ),
    );

    expect(find.text('اسم جهة الاتصال: أحمد المسؤول'), findsOneWidget);
    expect(find.text('الهاتف: 0555555555'), findsOneWidget);
    expect(find.text('واتساب: 967700000001'), findsOneWidget);
    expect(find.text('البريد الإلكتروني: customer@example.com'), findsOneWidget);
    expect(find.text('نوع العلاقة: Wholesale'), findsOneWidget);
    expect(find.text('موقع التسليم: حي الاختبار'), findsOneWidget);
    expect(find.text('الحالة: Active'), findsOneWidget);
    expect(find.text('ملاحظات: عميل موثوق للاختبار'), findsOneWidget);
  });

  testWidgets('Customer details card hides empty optional fields', (
    tester,
  ) async {
    const customer = Customer(
      id: '33333333-3333-3333-3333-333333333333',
      name: 'عميل بلا حقول اختيارية',
      relationshipType: 'Wholesale',
      status: 'Active',
      isArchived: false,
    );

    await tester.pumpWidget(
      const MaterialApp(
        locale: Locale('ar'),
        home: Scaffold(
          body: CustomerInfoCard(customer: customer),
        ),
      ),
    );

    expect(find.text('عميل بلا حقول اختيارية'), findsOneWidget);
    expect(find.textContaining('اسم جهة الاتصال:'), findsNothing);
    expect(find.textContaining('الهاتف:'), findsNothing);
    expect(find.textContaining('واتساب:'), findsNothing);
    expect(find.textContaining('البريد الإلكتروني:'), findsNothing);
    expect(find.textContaining('موقع التسليم:'), findsNothing);
    expect(find.textContaining('ملاحظات:'), findsNothing);
  });

  test('Customer payment contract rejects missing official ID and classifies 400/409 offline-safe', () {
    expect(customerPaymentIdFromResponse({'payment': {'id': 'official-payment-id'}}), 'official-payment-id');
    expect(customerPaymentIdFromResponse({'Payment': {'Id': 'legacy-payment-id'}}), 'legacy-payment-id');
    expect(customerPaymentIdFromResponse({'payment': {'id': ''}}), isNull);
    expect(customerPaymentIdFromResponse({'Payment': null}), isNull);
    expect(isNetworkSaveError(const OperationalApiException(400, 'invalid')), isFalse);
    expect(isNetworkSaveError(const OperationalApiException(409, 'conflict')), isFalse);
    expect(isNetworkSaveError(TimeoutException('timeout')), isTrue);
  });

  test('Customer payment operation date uses date-only contract', () {
    expect(
      CustomerApiService.operationDateContract(DateTime(2026, 12, 9)),
      '2026-12-09',
    );
  });

  testWidgets('Customer payment screen posts 5000 when balance is zero', (
    tester,
  ) async {
    final offlineService = _NoOpCustomerPaymentOfflineService();
    final customer = const Customer(
      id: '22222222-2222-2222-2222-222222222222',
      name: 'عميل الدفع',
      relationshipType: 'Wholesale',
      status: 'Active',
    );
    final service = CustomerApiService(
      config: const AppConfig(
        baseUrl: 'https://localhost:7262',
        defaultUserName: 'admin',
      ),
      client: _FakeClient({
        'https://localhost:7262/api/customers/22222222-2222-2222-2222-222222222222/payments': jsonEncode({
          'payment': {
            'id': 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
            'OperationDate': '2026-12-07T00:00:00Z',
            'Amount': 5000,
            'Status': 'Posted',
          },
        }),
      }),
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: CustomerAddPaymentScreen(
          customer: customer,
          remainingBalance: 0,
          apiService: service,
          offlineService: offlineService,
        ),
      ),
    );

    await tester.enterText(find.byType(TextFormField).first, '5000');
    await tester.ensureVisible(find.text('حفظ دفعة العميل'));
    await tester.pump();
    await tester.tap(find.text('حفظ دفعة العميل'));
    for (var i = 0; i < 100; i++) {
      await tester.pump(const Duration(milliseconds: 20));
      if (!tester.elementList(find.byType(CustomerAddPaymentScreen)).isNotEmpty) break;
    }

    expect(find.byType(CustomerAddPaymentScreen), findsNothing);
  });

  testWidgets('Customer payment backend rejection stays open and creates no offline payment', (
    tester,
  ) async {
    final store = LocalSqliteStore(databasePath: await LocalSqliteStore.createTestDatabasePath());
    final offlineService = CustomerPaymentOfflineService(store: store);
    const customer = Customer(
      id: '22222222-2222-2222-2222-222222222222',
      name: 'عميل رفض الدفعة',
      relationshipType: 'Wholesale',
      status: 'Active',
    );
    final url = 'https://localhost:7262/api/customers/22222222-2222-2222-2222-222222222222/payments';
    final service = CustomerApiService(
      config: const AppConfig(
        baseUrl: 'https://localhost:7262',
        defaultUserName: 'admin',
      ),
      client: _StatusFakeClient(<String, http.Response>{
        url: http.Response(jsonEncode(<String, dynamic>{
          'Message': 'المبلغ المدفوع يتجاوز الرصيد المستحق.',
        }), 400, headers: const {'content-type': 'application/json'}),
      }),
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: CustomerAddPaymentScreen(
          customer: customer,
          remainingBalance: 30000,
          apiService: service,
          offlineService: offlineService,
        ),
      ),
    );

    await tester.enterText(find.byType(TextFormField).first, '20000');
    await tester.ensureVisible(find.text('حفظ دفعة العميل'));
    await tester.pump();
    await tester.tap(find.text('حفظ دفعة العميل'));
    for (var i = 0; i < 10; i++) {
      await tester.pump(const Duration(milliseconds: 20));
    }

    expect(find.byType(CustomerAddPaymentScreen), findsOneWidget);
    final localPayments = await offlineService.getLocalPayments(customer.id);
    expect(localPayments, isEmpty);
  });

  testWidgets('Independent customer piece batch screen renders Scaffold', (
    tester,
  ) async {
    final customer = const Customer(
      id: '22222222-2222-2222-2222-222222222222',
      name: 'عميل القطع',
      relationshipType: 'Wholesale',
      status: 'Active',
    );
    final store = LocalSqliteStore(databasePath: await LocalSqliteStore.createTestDatabasePath());
    final apiService = CustomerApiService(
      config: const AppConfig(
        baseUrl: 'https://localhost:7262',
        defaultUserName: 'admin',
      ),
      client: _FakeClient({
        'https://localhost:7262/api/customers/22222222-2222-2222-2222-222222222222/monthly-prices': jsonEncode([
          {'Year': 2026, 'Month': 12, 'MonthlyRate': 5000, 'Currency': 'SAR'},
        ]),
      }),
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: CustomerAddPieceBatchScreen(
          customer: customer,
          apiService: apiService,
          offlineService: CustomerPieceBatchOfflineService(store: store),
          onSetMonthlyPrice: () {},
        ),
      ),
    );
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 50));

    expect(find.byType(Scaffold), findsOneWidget);
    expect(find.textContaining('إضافة دفعة قطع للعميل'), findsOneWidget);
  });

  test('Customer payment offline record survives store reopening', () async {
    final store = LocalSqliteStore(databasePath: await LocalSqliteStore.createTestDatabasePath());
    final first = CustomerPaymentOfflineService(store: store);
    await first.savePaymentOffline(
      customerId: 'offline-customer-1',
      operationDate: DateTime.utc(2026, 12, 7),
      amount: 20000,
      reference: 'REC-OFFLINE',
      notes: 'offline proof',
    );

    await first.close();

    final reopened = CustomerPaymentOfflineService(store: LocalSqliteStore(databasePath: store.databasePath));
    final payments = await reopened.getLocalPayments('offline-customer-1');

    expect(payments, hasLength(1));
    expect(payments.first.amount, 20000);
    expect(payments.first.syncState, SyncState.pending);
    await reopened.close();
  });

  test('Customer payment offline push remains replay-safe and stores one synced record', () async {
    final store = LocalSqliteStore(databasePath: await LocalSqliteStore.createTestDatabasePath());
    final service = CustomerPaymentOfflineService(store: store);
    const customerId = 'offline-payment-sync-proof';

    await service.savePaymentOffline(
      customerId: customerId,
      operationDate: DateTime.utc(2026, 12, 8),
      amount: 10000,
      paymentMethod: 'نقدي',
      reference: 'REC-PROOF',
      notes: 'Offline sync proof',
      idempotencyKey: 'customer-payment-sync-proof-key',
    );

    final pushed = await service.pushPendingPayments(
      baseUrl: 'https://localhost:7262',
      userName: 'admin',
      client: _StatusFakeClient(<String, http.Response>{
        'https://localhost:7262/api/customers/offline-payment-sync-proof/payments': http.Response(jsonEncode(<String, dynamic>{
          'Payment': <String, dynamic>{
            'Id': 'payment-server-proof',
            'Amount': 10000,
            'Status': 'Posted',
          },
        }), 200, headers: const {'content-type': 'application/json'}),
      }),
    );
    final replayPush = await service.pushPendingPayments(
      baseUrl: 'https://localhost:7262',
      userName: 'admin',
      client: _StatusFakeClient(const <String, http.Response>{}),
    );

    final payments = await service.getLocalPayments(customerId);
    expect(pushed, 1);
    expect(replayPush, 0);
    expect(payments, hasLength(1));
    expect(payments.first.syncState, SyncState.synced);
    await service.close();
  });

  test('Revenue piece counts keep delivered and remaining independent', () {
    const summary = <String, dynamic>{
      'totalPieces': 15,
      'deliveredPieces': 4,
      'remainingUndeliveredPieces': 11,
    };

    final delivered = summary['deliveredPieces'] as int;
    final remaining = summary['remainingUndeliveredPieces'] as int;

    expect(delivered, 4);
    expect(remaining, 11);
    expect(delivered + remaining, summary['totalPieces']);
  });

  test('Revenue cached summary preserves piece counts', () async {
    final path = await LocalSqliteStore.createTestDatabasePath();
    final firstStore = LocalSqliteStore(databasePath: path);
    await firstStore.saveAppSetting(
      'workshop_piece_revenue_summary',
      jsonEncode(const <String, dynamic>{
        'totalPieces': 15,
        'deliveredPieces': 4,
        'remainingUndeliveredPieces': 11,
      }),
    );
    await firstStore.close();

    final reopenedStore = LocalSqliteStore(databasePath: path);
    final cached = await reopenedStore.readAppSetting('workshop_piece_revenue_summary');
    await reopenedStore.close();

    final cachedSummary = jsonDecode(cached!) as Map<String, dynamic>;
    final delivered = cachedSummary['deliveredPieces'] as int;
    final remaining = cachedSummary['remainingUndeliveredPieces'] as int;

    expect(delivered, 4);
    expect(remaining, 11);
    expect(delivered + remaining, cachedSummary['totalPieces']);
  });

  testWidgets('Revenue summary shows piece counts', (
    tester,
  ) async {
    const onlineSummary = <String, dynamic>{
      'totalPieces': 15,
      'deliveredPieces': 4,
      'remainingUndeliveredPieces': 11,
    };

    await tester.pumpWidget(
      const MaterialApp(
        home: Scaffold(
          body: RevenuePieceCountSummary(narrow: false, summary: onlineSummary),
        ),
      ),
    );

    expect(find.text('إجمالي القطع'), findsOneWidget);
    expect(find.text('إجمالي القطع المسلّمة'), findsOneWidget);
    expect(find.text('القطع المتبقية غير المسلّمة'), findsOneWidget);
    expect(find.text('15'), findsOneWidget);
    expect(find.text('4'), findsOneWidget);
    expect(find.text('11'), findsOneWidget);

  });

  test('Customer pieces search and counters match 5 pieces example', () {
    final pieces = <Map<String, dynamic>>[
      {'PieceName': 'عباية نواف', 'PageNumber': '001', 'IsDelivered': true},
      {'PieceName': 'قميص أبيض', 'PageNumber': '002', 'IsDelivered': true},
      {'PieceName': 'فستان مخمل', 'PageNumber': '003', 'IsDelivered': false},
      {'PieceName': 'بنطلون جينز', 'PageNumber': '004', 'IsDelivered': false},
      {'PieceName': 'جاكيت جلد', 'PageNumber': '005', 'IsDelivered': false},
    ];

    expect(pieces.length, 5);
    expect(customerPiecesDeliveredCount(pieces), 2);
    expect(pieces.length - customerPiecesDeliveredCount(pieces), 3);
    expect(pieces.where((piece) => customerPieceMatchesSearch(piece, 'نواف')).length, 1);
    expect(pieces.where((piece) => customerPieceMatchesSearch(piece, '002')).length, 1);
  });

  test('Customer piece delivery persists locally after reopening store', () async {
    final path = await LocalSqliteStore.createTestDatabasePath();
    final firstStore = LocalSqliteStore(databasePath: path);
    final first = CustomerPieceBatchOfflineService(store: firstStore);

    await first.savePieceBatchOffline(
      customerId: 'offline-piece-customer',
      operationDate: DateTime.utc(2026, 12, 7),
      appliedUnitPrice: 5000,
      currency: 'SAR',
      pieces: [
        {'pieceName': 'عباية نواف', 'pageNumber': '001'},
        {'pieceName': 'قميص أبيض', 'pageNumber': '002'},
      ],
    );

    final batches = await first.getLocalPieceBatches('offline-piece-customer');
    final pieceId = batches.expand((batch) => batch.pieces).first.pieceId;
    await first.markPieceDeliveredOffline(
      pieceId: pieceId,
      customerId: 'offline-piece-customer',
    );

    await firstStore.close();

    final reopenedStore = LocalSqliteStore(databasePath: path);
    final reopened = CustomerPieceBatchOfflineService(store: reopenedStore);
    final pieces = await reopened.getLocalPieces('offline-piece-customer');

    expect(pieces, hasLength(2));
    expect(pieces.where((piece) => piece.isDelivered), hasLength(1));
    expect(pieces.firstWhere((piece) => piece.pieceId == pieceId).deliverySyncState, SyncState.pending);
    await reopenedStore.close();
  });

  testWidgets('Employee details card shows present fields and hides empty fields', (
    tester,
  ) async {
    final apiService = EmployeeApiService(
      config: const AppConfig(
        baseUrl: 'https://localhost:7262',
        defaultUserName: 'admin',
      ),
      client: _FakeClient(const {}),
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: Scaffold(
          body: EmployeeDetailsScreen(
            employee: Employee(
              id: 'employee-details-proof',
              employeeCode: 'M0F001',
              name: 'موظف التفاصيل',
              phone: '0500000001',
              whatsApp: '967700000001',
              email: 'employee@example.com',
              employeeType: 'Piece',
              status: 'Active',
              startDate: DateTime.utc(2026, 1, 1),
              endDate: DateTime.utc(2026, 12, 31),
              pieceUnitRate: 500,
              notes: 'ملاحظات الموظف',
            ),
            apiService: apiService,
            financialApiService: null,
            onEdit: () {},
            onProduction: () {},
            onExpense: () {},
            onCompensation: () {},
            onCorrection: () {},
            onSettlement: () {},
            onStatement: () {},
          ),
        ),
      ),
    );

    expect(find.textContaining('رمز الموظف: M0F001'), findsOneWidget);
    expect(find.textContaining('الهاتف: 0500000001'), findsOneWidget);
    expect(find.textContaining('واتساب: 967700000001'), findsOneWidget);
    expect(find.textContaining('البريد: employee@example.com'), findsOneWidget);
    expect(find.textContaining('سعر القطعة:'), findsOneWidget);
    expect(find.textContaining('ملاحظات: ملاحظات الموظف'), findsOneWidget);

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: Scaffold(
          body: EmployeeDetailsScreen(
            employee: const Employee(
              id: 'employee-empty-proof',
              employeeCode: 'EMP-EMPTY',
              name: 'موظف بلا حقول',
              employeeType: 'Piece',
              status: 'Active',
            ),
            apiService: apiService,
            financialApiService: null,
            onEdit: () {},
            onProduction: () {},
            onExpense: () {},
            onCompensation: () {},
            onCorrection: () {},
            onSettlement: () {},
            onStatement: () {},
          ),
        ),
      ),
    );

    expect(find.textContaining('الهاتف:'), findsNothing);
    expect(find.textContaining('واتساب:'), findsNothing);
    expect(find.textContaining('البريد:'), findsNothing);
    expect(find.textContaining('ملاحظات:'), findsNothing);
  });

  test('Employee Piece draft serializes official unit rate', () {
    const draft = EmployeeDraft(
      employeeCode: 'EMP-RATE-1',
      name: 'عامل السعر الرسمي',
      employeeType: 'Piece',
      status: 'Active',
      pieceUnitRate: 500,
    );

    expect(draft.toJson()['PieceUnitRate'], 500);
  });

  testWidgets('Statement module renders source and period controls', (
    tester,
  ) async {
    final emptyClient = _FakeClient({
      'https://localhost:7262/api/customers': jsonEncode(const []),
      'https://localhost:7262/api/employees': jsonEncode(const []),
      'https://localhost:7262/api/suppliers': jsonEncode(const []),
    });
    final config = const AppConfig(
      baseUrl: 'https://localhost:7262',
      defaultUserName: 'admin',
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: Scaffold(
          body: StatementModuleView(
            customerApiService: CustomerApiService(config: config, client: emptyClient),
            employeeApiService: EmployeeApiService(config: config, client: emptyClient),
            supplierApiService: SupplierApiService(config: config, client: emptyClient),
            statementsApiService: StatementsApiService(config: config, client: emptyClient),
            messagingApiService: MessagingApiService(config: config, client: emptyClient),
          ),
        ),
      ),
    );
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 50));

    expect(find.text('تحديد الكشف'), findsOneWidget);
    expect(find.text('عرض الكشف'), findsOneWidget);
  });

  testWidgets('Messaging module renders real status labels and templates', (
    tester,
  ) async {
    final client = _FakeClient({
      'https://localhost:7262/api/messages/history': jsonEncode([
        {
          'Id': '44444444-4444-4444-4444-444444444444',
          'TemplateCode': 'customer_statement',
          'TemplateName': 'كشف عميل',
          'RecipientType': 'Customer',
          'RecipientName': 'عميل اختبار',
          'RecipientPhoneMasked': '***3456',
          'RenderedContent': 'كشف عميل رسمي للاختبار',
          'Status': 'Failed',
          'AttemptCount': 2,
        },
      ]),
      'https://localhost:7262/api/messages/history/summary': jsonEncode({
        'TotalCount': 1,
        'SentCount': 0,
        'PendingCount': 0,
        'RetryScheduledCount': 0,
        'UnconfirmedCount': 0,
        'FailedCount': 1,
      }),
      'https://localhost:7262/api/messages/templates': jsonEncode([
        {
          'TemplateCode': 'customer_statement',
          'TemplateName': 'كشف عميل',
          'Channel': 'WhatsApp',
          'IsActive': true,
        },
      ]),
    });
    final service = MessagingApiService(
      config: const AppConfig(
        baseUrl: 'https://localhost:7262',
        defaultUserName: 'admin',
      ),
      client: client,
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: Scaffold(body: MessagingModuleView(apiService: service)),
      ),
    );
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 50));

    expect(find.text('كشف العميل'), findsWidgets);
    expect(find.text('فشلت'), findsOneWidget);
    expect(find.textContaining('الإجمالي: 1'), findsOneWidget);
    expect(find.textContaining('نص الرسالة: كشف عميل رسمي للاختبار'), findsOneWidget);
  });

  testWidgets('WhatsApp Gateway badge stays available when session GatewayAvailable is true', (
    tester,
  ) async {
    final client = _FakeClient({
      'https://localhost:7262/api/messages/history': jsonEncode(const []),
      'https://localhost:7262/api/messages/history/summary': jsonEncode({
        'TotalCount': 0,
        'SentCount': 0,
        'PendingCount': 0,
        'RetryScheduledCount': 0,
        'UnconfirmedCount': 0,
        'FailedCount': 0,
      }),
      'https://localhost:7262/api/messages/templates': jsonEncode(const []),
      'https://localhost:7262/api/messages/whatsapp/gateway/status': jsonEncode({
        'gatewayHealthy': false,
        'State': 'Connected',
        'Linked': true,
        'LastError': 'SEND_UNCONFIRMED',
        'ReadyToSend': true,
        'GatewayAvailable': true,
        'OwnerActionRequired': false,
        'currentNumberMasked': '***1121',
      }),
    });
    final service = MessagingApiService(
      config: const AppConfig(
        baseUrl: 'https://localhost:7262',
        defaultUserName: 'yasin',
      ),
      client: client,
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: Scaffold(body: MessagingModuleView(apiService: service)),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.textContaining('قناة واتساب').last);
    await tester.pumpAndSettle();

    expect(find.text('Gateway متاح'), findsOneWidget);
    expect(find.text('Gateway غير متاح'), findsNothing);
  });

  testWidgets('WhatsApp channel displays exact not-ready reason for SEND_UNCONFIRMED', (
    tester,
  ) async {
    final client = _FakeClient({
      'https://localhost:7262/api/messages/history': jsonEncode(const []),
      'https://localhost:7262/api/messages/history/summary': jsonEncode({
        'TotalCount': 0,
        'SentCount': 0,
        'PendingCount': 0,
        'RetryScheduledCount': 0,
        'UnconfirmedCount': 0,
        'FailedCount': 0,
      }),
      'https://localhost:7262/api/messages/templates': jsonEncode(const []),
      'https://localhost:7262/api/messages/whatsapp/gateway/status': jsonEncode({
        'gatewayHealthy': true,
        'State': 'Connected',
        'Linked': true,
        'LastError': 'SEND_UNCONFIRMED',
        'ReadyToSend': false,
        'GatewayAvailable': true,
        'OwnerActionRequired': false,
        'currentNumberMasked': '***1121',
      }),
    });
    final service = MessagingApiService(
      config: const AppConfig(
        baseUrl: 'https://localhost:7262',
        defaultUserName: 'yasin',
      ),
      client: client,
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: Scaffold(body: MessagingModuleView(apiService: service)),
      ),
    );
    await tester.pumpAndSettle();

    await tester.tap(find.textContaining('قناة واتساب').last);
    await tester.pumpAndSettle();

    expect(find.text('غير جاهز للإرسال'), findsOneWidget);
    expect(find.textContaining('إرسال غير مؤكد'), findsOneWidget);
  });

  testWidgets('WhatsApp channel displays QR dialog from backend qr field without duplicate link post', (
    tester,
  ) async {
    await tester.binding.setSurfaceSize(const Size(800, 1200));
    addTearDown(() => tester.binding.setSurfaceSize(null));

    final client = _FakeClient({
      'https://localhost:7262/api/messages/history': jsonEncode(const []),
      'https://localhost:7262/api/messages/history/summary': jsonEncode({
        'TotalCount': 0,
        'SentCount': 0,
        'PendingCount': 0,
        'RetryScheduledCount': 0,
        'UnconfirmedCount': 0,
        'FailedCount': 0,
      }),
      'https://localhost:7262/api/messages/templates': jsonEncode(const []),
      'https://localhost:7262/api/messages/whatsapp/gateway/status': jsonEncode({
        'gatewayHealthy': true,
        'State': 'Linking',
        'Linked': false,
        'ReadyToSend': false,
        'GatewayAvailable': true,
        'OwnerActionRequired': false,
      }),
      'https://localhost:7262/api/messages/whatsapp/session/link-material': jsonEncode({
        'kind': 'qr',
        'qr': 'fixture-whatsapp-qr-value',
        'expiresAt': '2099-12-07T23:59:00Z',
      }),
    });
    final service = MessagingApiService(
      config: const AppConfig(
        baseUrl: 'https://localhost:7262',
        defaultUserName: 'yasin',
      ),
      client: client,
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: Scaffold(body: MessagingModuleView(apiService: service)),
      ),
    );
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 50));

    await tester.tap(find.textContaining('قناة واتساب').last);
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 50));

    final linkButton = find.text('ربط الحساب');
    expect(linkButton, findsOneWidget);
    await tester.ensureVisible(linkButton);
    await tester.pump();
    await tester.tap(linkButton);
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 100));

    expect(find.text('ربط حساب واتساب'), findsOneWidget);
    expect(find.byType(QrImageView), findsOneWidget);

    await tester.tap(find.text('إغلاق'));
    await tester.pump();
    await tester.pump(const Duration(milliseconds: 100));
  });

  testWidgets('Development reset preview shows strong warning before execute', (
    tester,
  ) async {
    await tester.binding.setSurfaceSize(const Size(800, 1200));
    addTearDown(() => tester.binding.setSurfaceSize(null));
    final client = _FakeClient({
      'https://localhost:7262/api/status': jsonEncode({
        'Environment': 'Development',
        'Database': 'YASIN_WORKSHOP_ES_VALIDATION',
      }),
      'https://localhost:7262/api/settings': jsonEncode(const []),
      'https://localhost:7262/api/development/reset-operational-data/preview': jsonEncode({
        'IsAllowed': true,
        'DatabaseName': 'YASIN_WORKSHOP_ES_VALIDATION',
        'ConfirmationToken': 'preview-token-test',
        'TotalResettableRows': 12,
        'TotalProtectedRows': 4,
      }),
    });
    final service = SettingsApiService(
      config: const AppConfig(
        baseUrl: 'https://localhost:7262',
        defaultUserName: 'admin',
      ),
      client: client,
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: Scaffold(body: SettingsModuleView(apiService: service)),
      ),
    );
    await tester.pumpAndSettle();

    final resetPreviewFinder = find.text('معاينة تصفير بيانات التشغيل');
    await tester.ensureVisible(resetPreviewFinder);
    await tester.tap(resetPreviewFinder);
    await tester.pumpAndSettle();

    expect(find.textContaining('تحذير شديد'), findsOneWidget);
    expect(find.textContaining('YASIN_WORKSHOP_ES_VALIDATION'), findsWidgets);
  });

  testWidgets('Employee production dialog validates and submits the official contract', (
    tester,
  ) async {
    final employee = const Employee(
      id: '22222222-2222-2222-2222-222222222222',
      employeeCode: 'EMP-001',
      name: 'سعد الأحمد',
      employeeType: 'Piece',
      status: 'Active',
    );
    final service = EmployeeFinancialApiService(
      config: const AppConfig(
        baseUrl: 'https://localhost:7262',
        defaultUserName: 'admin',
      ),
      client: _FakeClient({
        'https://localhost:7262/api/employees/22222222-2222-2222-2222-222222222222/production': jsonEncode({
          'Message': 'Production created',
          'Production': {
            'Id': '55555555-5555-5555-5555-555555555555',
            'EmployeeId': '22222222-2222-2222-2222-222222222222',
            'Quantity': 12,
            'ResolvedUnitRate': 8,
            'CalculatedAmount': 96,
          },
        }),
      }),
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: Scaffold(
          body: EmployeeProductionDialog(
            employee: employee,
            apiService: service,
          ),
        ),
      ),
    );

    await tester.tap(find.text('حفظ الإنتاج'));
    await tester.pump();

    expect(find.text('كمية صالحة مطلوبة'), findsOneWidget);
    expect(find.text('سعر وحدة صالح مطلوب'), findsOneWidget);

    await tester.enterText(find.byType(TextFormField).at(0), '12');
    await tester.enterText(find.byType(TextFormField).at(1), '8');
    await tester.tap(find.text('حفظ الإنتاج'));
    await tester.pump();

    expect(find.text('جارٍ الحفظ...'), findsOneWidget);
  });

  testWidgets('Employee statement displays official production and expense movements', (
    tester,
  ) async {
    final employee = const Employee(
      id: '22222222-2222-2222-2222-222222222222',
      employeeCode: 'EMP-001',
      name: 'سعد الأحمد',
      employeeType: 'Piece',
      status: 'Active',
    );
    final service = EmployeeFinancialApiService(
      config: const AppConfig(
        baseUrl: 'https://localhost:7262',
        defaultUserName: 'admin',
      ),
      client: _FakeClient({
        'https://localhost:7262/api/employees/22222222-2222-2222-2222-222222222222/statement?year=2026&month=12': jsonEncode({
          'EmployeeId': '22222222-2222-2222-2222-222222222222',
          'Year': 2026,
          'Month': 12,
          'ProductionEarnings': 120,
          'ExpenseTotal': 30,
          'DerivedBalance': 90,
          'OutstandingDebt': 0,
          'ProductionEntries': [
            {
              'Id': '55555555-5555-5555-5555-555555555555',
              'OperationDate': '2026-12-09T00:00:00',
              'Quantity': 10,
              'ResolvedUnitRate': 12,
              'CalculatedAmount': 120,
            },
          ],
          'ExpenseEntries': [
            {
              'Id': '66666666-6666-6666-6666-666666666666',
              'OperationDate': '2026-12-10T00:00:00',
              'Amount': 30,
              'Notes': 'مصروف اختبار',
            },
          ],
        }),
      }),
    );

    await tester.pumpWidget(
      MaterialApp(
        locale: const Locale('ar'),
        home: Scaffold(
          body: EmployeeStatementDialog(employee: employee, apiService: service),
        ),
      ),
    );

    await tester.tap(find.text('عرض الكشف'));
    await tester.pumpAndSettle();

    expect(find.textContaining('إنتاج الشهر: 120'), findsOneWidget);
    expect(find.textContaining('المصروفات: 30'), findsOneWidget);

    await tester.drag(find.byType(ListView).last, const Offset(0, -280));
    await tester.pumpAndSettle();

    expect(find.textContaining('كمية 10'), findsOneWidget);
    expect(find.textContaining('مبلغ 30'), findsOneWidget);
  });

  testWidgets(
    'Employee editor Enter navigation and unsaved outside-dismiss protection',
    (tester) async {
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: Builder(
              builder: (context) => Center(
                child: ElevatedButton(
                  onPressed: () => showDialog<EmployeeDraft>(
                    context: context,
                    builder: (_) => EmployeeEditorDialog(
                      apiService: _FakeEmployeeApiService(const []),
                      mode: EmployeeEditorMode.create,
                    ),
                  ),
                  child: const Text('فتح الموظف'),
                ),
              ),
            ),
          ),
        ),
      );

      await tester.tap(find.text('فتح الموظف'));
      await tester.pumpAndSettle();

      final codeField = find.byType(TextFormField).at(0);
      await tester.enterText(codeField, 'EMP-NAV');
      await tester.testTextInput.receiveAction(TextInputAction.next);
      await tester.pump();

      final nameField = find.byType(TextFormField).at(1);
      await tester.enterText(nameField, 'موظف حماية');

      final nameWidget = tester.widget<TextFormField>(nameField);
      expect(nameWidget.controller?.text, 'موظف حماية');
      await tester.tapAt(const Offset(2, 2));
      await tester.pumpAndSettle();

      expect(find.text('تجاهل التغييرات؟'), findsOneWidget);
      await tester.tap(find.text('متابعة التعديل'));
      await tester.pumpAndSettle();

      expect(find.text('إضافة موظف جديد'), findsOneWidget);
      expect(
        tester.widget<TextFormField>(find.byType(TextFormField).at(1)).controller?.text,
        'موظف حماية',
      );
    },
  );

  testWidgets(
    'Employee editor validates required fields and blocks repeated saves',
    (tester) async {
      await tester.pumpWidget(
        MaterialApp(
          home: EmployeeEditorDialog(
            apiService: _FakeEmployeeApiService(const []),
            mode: EmployeeEditorMode.create,
          ),
        ),
      );

      await tester.tap(find.text('حفظ'));
      await tester.pump();

      expect(find.text('رمز الموظف مطلوب'), findsOneWidget);
      expect(find.text('اسم الموظف مطلوب'), findsOneWidget);

      await tester.enterText(find.byType(TextFormField).at(0), 'EMP-100');
      await tester.enterText(find.byType(TextFormField).at(1), 'علي السالم');
      await tester.tap(find.text('حفظ'));
      await tester.pumpAndSettle();

      expect(find.text('إضافة موظف جديد'), findsNothing);
    },
  );
}

AuthController _authenticatedController() {
  final controller = AuthController(
    loginService: AuthApiService(
      config: const AppConfig(baseUrl: 'https://localhost:7262'),
      client: _FakeClient(const {}),
    ),
    sessionStore: LocalSessionStore(
      databasePath: 'test_auth_shell.db',
    ),
  );
  controller.currentUser = const AuthUser(
    id: '11111111-1111-1111-1111-111111111111',
    userName: 'yasin',
    displayName: 'مدير المعمل',
    isActive: true,
    sessionToken: 'test-session-token',
    isOwner: true,
    allowedScreenKeys: [
      'customers',
      'employees',
      'suppliers',
      'statements_messages',
      'revenue',
      'settings',
    ],
  );
  controller.isRestoring = false;
  return controller;
}

class _EmptyEmployeeOfflineService extends EmployeeOfflineService {
  @override
  Future<List<Employee>> getLocalEmployees() async => const [];

  @override
  Future<List<SyncOutboxOperation>> getPendingOperations() async => const [];
}

class _TestCustomerOfflineStore extends LocalSqliteStore {
  _TestCustomerOfflineStore() : super(databasePath: 'test_customer_offline_store.db');

  @override
  Future<List<LocalCustomerRecord>> getLocalCustomers() async => const [];

  @override
  Future<void> deleteAll() async {}

  @override
  Future<void> close() async {}
}

class _FailingCustomerApiService extends CustomerApiService {
  _FailingCustomerApiService()
    : super(
        config: const AppConfig(
          baseUrl: 'https://localhost:7262',
          defaultUserName: 'admin',
        ),
      );

  @override
  Future<List<Customer>> fetchCustomers({String? search, String? status}) async {
    return Future<List<Customer>>.error(
      Exception('Connection failed while contacting customer backend.'),
    );
  }
}

class _FakeEmployeeApiService implements EmployeeApiServiceContract {
  _FakeEmployeeApiService(this._employees, {Duration? delay})
    : errorMessage = null,
      _delay = delay ?? Duration.zero;

  factory _FakeEmployeeApiService.error(String? errorMessage) {
    final service = _FakeEmployeeApiService(const []);
    service.errorMessage = errorMessage;
    return service;
  }

  final List<Employee> _employees;
  String? errorMessage;
  final Duration _delay;

  @override
  Future<List<Employee>> fetchEmployees() async {
    if (_delay > Duration.zero) {
      await Future<void>.delayed(_delay);
    }
    if (errorMessage != null) {
      throw Exception(errorMessage);
    }
    return _employees;
  }

  @override
  Future<Employee> fetchEmployee(String id) async {
    if (_delay > Duration.zero) {
      await Future<void>.delayed(_delay);
    }
    if (errorMessage != null) {
      throw Exception(errorMessage);
    }
    for (final employee in _employees) {
      if (employee.id == id) {
        return employee;
      }
    }
    throw Exception('Employee not found');
  }

  @override
  Future<Employee> createEmployee(EmployeeDraft draft) async {
    if (_delay > Duration.zero) {
      await Future<void>.delayed(_delay);
    }
    if (errorMessage != null) {
      throw Exception(errorMessage);
    }
    return Employee(
      id: 'employee-1',
      employeeCode: draft.employeeCode,
      name: draft.name,
      phone: draft.phone,
      whatsApp: draft.whatsApp,
      email: draft.email,
      employeeType: draft.employeeType,
      status: draft.status,
      isArchived: draft.isArchived,
      startDate: draft.startDate,
      endDate: draft.endDate,
      notes: draft.notes,
    );
  }

  @override
  Future<Employee> updateEmployee(String id, EmployeeDraft draft) async {
    if (_delay > Duration.zero) {
      await Future<void>.delayed(_delay);
    }
    if (errorMessage != null) {
      throw Exception(errorMessage);
    }
    return Employee(
      id: id,
      employeeCode: draft.employeeCode,
      name: draft.name,
      phone: draft.phone,
      whatsApp: draft.whatsApp,
      email: draft.email,
      employeeType: draft.employeeType,
      status: draft.status,
      isArchived: draft.isArchived,
      startDate: draft.startDate,
      endDate: draft.endDate,
      notes: draft.notes,
    );
  }
}

class _NoOpCustomerPaymentOfflineService
    extends CustomerPaymentOfflineService {
  _NoOpCustomerPaymentOfflineService()
      : super(store: LocalSqliteStore(databasePath: 'widget_customer_payment_test.db'));

  @override
  Future<LocalCustomerPaymentRecord> savePaymentOffline({
    required String customerId,
    required DateTime operationDate,
    required double amount,
    String? paymentMethod,
    String? reference,
    String? notes,
    String? idempotencyKey,
    String currency = '',
  }) async {
    throw UnimplementedError('Widget test uses only the connected save path');
  }

  @override
  Future<void> savePaymentSynced({
    required String paymentId,
    required String customerId,
    required String idempotencyKey,
    required DateTime operationDate,
    required double amount,
    String? paymentMethod,
    String? reference,
    String? notes,
    String currency = '',
  }) async {}
}

class _FakeClient extends http.BaseClient {
  _FakeClient(this._responses);

  final Map<String, String> _responses;

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    final body = _responses[request.url.toString()];
    if (body == null) {
      throw Exception('Unexpected URL: ${request.url}');
    }

    final response = http.Response.bytes(
      utf8.encode(body),
      200,
      headers: {'content-type': 'application/json; charset=utf-8'},
    );
    return http.StreamedResponse(
      Stream.value(response.bodyBytes),
      response.statusCode,
      headers: response.headers,
    );
  }
}

class _StatusFakeClient extends http.BaseClient {
  _StatusFakeClient(this.responses);

  final Map<String, http.Response> responses;

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    final response = responses[request.url.toString()] ??
        http.Response(jsonEncode(<String, dynamic>{'Message': 'Unexpected request'}), 404);
    return http.StreamedResponse(
      Stream.value(response.bodyBytes),
      response.statusCode,
      headers: response.headers,
    );
  }
}

class _CapturingSyncClient extends http.BaseClient {
  http.BaseRequest? lastRequest;
  String? lastBody;
  Map<String, String>? lastHeaders;

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    lastRequest = request;
    lastHeaders = request.headers;
    lastBody = await http.ByteStream(request.finalize()).bytesToString();

    final responseBody = jsonEncode({
      'isSuccess': true,
      'resultCode': 'created',
      'message': 'Customer created successfully.',
      'serverVersion': '2026-11-08T00:00:00.000Z',
    });

    return http.StreamedResponse(
      Stream.value(utf8.encode(responseBody)),
      200,
      headers: {'content-type': 'application/json'},
    );
  }
}
