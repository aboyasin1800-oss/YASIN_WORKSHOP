import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:yasin_workshop_mobile/core/offline/local_sync_store.dart';
import 'package:yasin_workshop_mobile/core/offline/sync_models.dart';
import 'package:yasin_workshop_mobile/features/employees/models/employee.dart';
import 'package:yasin_workshop_mobile/features/employees/services/employee_financial_offline_service.dart';
import 'package:yasin_workshop_mobile/features/employees/services/employee_offline_service.dart';

class _EmployeePushPullClient extends http.BaseClient {
  _EmployeePushPullClient({this.failFirstPush = false, this.failOnPushNumber, this.conflictFirstPush = false});

  bool failFirstPush;
  final int? failOnPushNumber;
  bool conflictFirstPush;
  Map<String, dynamic>? pushedPayload;
  final List<String> idempotencyKeys = [];

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    if (request.method == 'POST') {
      final envelope = jsonDecode(await request.finalize().bytesToString()) as Map<String, dynamic>;
      pushedPayload = jsonDecode(envelope['payload'] as String) as Map<String, dynamic>;
      idempotencyKeys.add(envelope['idempotencyKey'] as String);
      if (failFirstPush || idempotencyKeys.length == failOnPushNumber) {
        failFirstPush = false;
        throw http.ClientException('connection closed before response');
      }
      if (conflictFirstPush) {
        conflictFirstPush = false;
        return http.StreamedResponse(Stream.value(utf8.encode('{}')), 409);
      }
    }
    final body = request.method == 'POST'
        ? jsonEncode({'isSuccess': true, 'resultCode': 'created', 'message': 'ok'})
        : jsonEncode({
            'items': [
              {
                'entityId': 'employee-pulled-1',
                'version': '2026-12-05T00:00:00.000Z',
                'payload': jsonEncode({
                  'id': 'employee-pulled-1',
                  'employeeCode': 'EMP-PULLED',
                  'name': 'موظف مزامن',
                  'employeeType': 'Piece',
                  'status': 'Active',
                  'isArchived': false,
                }),
              },
            ],
            'nextVersion': '2026-12-05T00:00:00.000Z',
            'hasMore': false,
          });

    return http.StreamedResponse(
      Stream.value(utf8.encode(body)),
      200,
      headers: {'content-type': 'application/json'},
    );
  }
}

class _ProductionCorrectionClient extends http.BaseClient {
  _ProductionCorrectionClient({this.status = 200, this.offline = false});

  final int status;
  final bool offline;
  int requests = 0;
  String? idempotencyKey;

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    requests++;
    if (offline) throw http.ClientException('offline');
    final body = jsonDecode(await request.finalize().bytesToString()) as Map<String, dynamic>;
    idempotencyKey = body['idempotencyKey'] as String?;
    final response = status == 200
        ? jsonEncode({'Id': 'production-1', 'Quantity': 2, 'CalculatedAmount': 200, 'Version': 'version-2'})
        : '{}';
    return http.StreamedResponse(Stream.value(utf8.encode(response)), status);
  }
}

void main() {
  group('employee offline foundation integration', () {
    test('pending settlement migrates to durable storage without deleting the original', () async {
      final legacyPath = await LocalSqliteStore.createTestDatabasePath();
      final durablePath = '$legacyPath.durable';
      final legacy = LocalSqliteStore(databasePath: legacyPath);
      final durable = LocalSqliteStore(databasePath: durablePath);
      final oldService = EmployeeFinancialOfflineService(store: legacy);
      final request = {'idempotencyKey': 'old-key', 'settlementDate': '2026-05-20T00:00:00', 'amount': 70, 'notes': ''};
      await oldService.savePendingSettlement('https://one', 'owner', 'employee-1', request);
      final service = EmployeeFinancialOfflineService(store: legacy, pendingStore: durable);
      expect(await service.getPendingSettlement('https://one', 'owner', 'employee-1'), request);
      expect(await oldService.getPendingSettlement('https://one', 'owner', 'employee-1'), request);
      await service.close();
      final reopenedLegacy = LocalSqliteStore(databasePath: legacyPath);
      final reopenedDurable = LocalSqliteStore(databasePath: durablePath);
      final reopened = EmployeeFinancialOfflineService(store: reopenedLegacy, pendingStore: reopenedDurable);
      expect(await reopened.getPendingSettlement('https://one', 'owner', 'employee-1'), request);
      await reopened.clearPendingSettlement('https://one', 'owner', 'employee-1', expectedIdempotencyKey: 'old-key');
      expect(await reopened.getPendingSettlement('https://one', 'owner', 'employee-1'), isNull);
      await reopened.close();
    });

    test('conflicting pending settlement copies stop further processing', () async {
      final legacyPath = await LocalSqliteStore.createTestDatabasePath();
      final legacy = LocalSqliteStore(databasePath: legacyPath);
      final durable = LocalSqliteStore(databasePath: '$legacyPath.durable');
      final legacyService = EmployeeFinancialOfflineService(store: legacy);
      final service = EmployeeFinancialOfflineService(store: legacy, pendingStore: durable);
      await legacyService.savePendingSettlement('https://one', 'owner', 'employee-1', {'idempotencyKey': 'old'});
      await durable.saveAppSetting('employee-pending-settlement:${jsonEncode(['https://one', 'owner', 'employee-1'])}', jsonEncode({'idempotencyKey': 'different'}));
      await expectLater(service.getPendingSettlement('https://one', 'owner', 'employee-1'), throwsStateError);
      await service.close();
    });

    test('concurrent pending settlement reservations keep only the first key', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final firstStore = LocalSqliteStore(databasePath: path);
      final secondStore = LocalSqliteStore(databasePath: path);
      final first = EmployeeFinancialOfflineService(store: firstStore);
      final second = EmployeeFinancialOfflineService(store: secondStore);
      Future<bool> reserve(EmployeeFinancialOfflineService service, String key) async {
        try {
          await service.savePendingSettlement('https://one', 'owner', 'employee-1', {'idempotencyKey': key});
          return true;
        } on StateError {
          return false;
        }
      }
      final results = await Future.wait([reserve(first, 'first'), reserve(second, 'second')]);
      expect(results.where((result) => result).length, 1);
      final saved = await first.getPendingSettlement('https://one', 'owner', 'employee-1');
      expect(saved!['idempotencyKey'], results.first ? 'first' : 'second');
      await first.close();
      await second.close();
    });

    test('stale settlement completion cannot clear a newer reservation', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final service = EmployeeFinancialOfflineService(store: LocalSqliteStore(databasePath: path));
      await service.savePendingSettlement('https://one', 'owner', 'employee-1', {'idempotencyKey': 'old'});
      await service.clearPendingSettlement('https://one', 'owner', 'employee-1', expectedIdempotencyKey: 'old');
      await service.savePendingSettlement('https://one', 'owner', 'employee-1', {'idempotencyKey': 'new'});
      await expectLater(
        service.clearPendingSettlement('https://one', 'owner', 'employee-1', expectedIdempotencyKey: 'old'),
        throwsStateError,
      );
      expect((await service.getPendingSettlement('https://one', 'owner', 'employee-1'))!['idempotencyKey'], 'new');
      await service.close();
    });

    test('pending settlement survives storage restart and remains isolated', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: path);
      final service = EmployeeFinancialOfflineService(store: store);
      final request = {'idempotencyKey': 'settlement-key', 'settlementDate': '2026-05-20T00:00:00', 'amount': 70, 'notes': ''};
      await service.savePendingSettlement('https://one', 'owner', 'employee-1', request);
      await store.close();
      final reopenedStore = LocalSqliteStore(databasePath: path);
      final reopened = EmployeeFinancialOfflineService(store: reopenedStore);
      expect(await reopened.getPendingSettlement('https://one', 'owner', 'employee-1'), request);
      expect(await reopened.getPendingSettlement('https://two', 'owner', 'employee-1'), isNull);
      await reopened.clearPendingSettlement('https://one', 'owner', 'employee-1', expectedIdempotencyKey: 'settlement-key');
      expect(await reopened.getPendingSettlement('https://one', 'owner', 'employee-1'), isNull);
      await reopenedStore.close();
    });

    test('official employee account snapshot is isolated by server and user', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: path);
      final service = EmployeeFinancialOfflineService(store: store);
      await service.cacheOfficialAccountSummary('https://one', 'owner', 'employee-1', {'accountBalance': -20});
      expect((await service.getCachedOfficialAccountSummary('https://one', 'owner', 'employee-1'))!['summary'], {'accountBalance': -20});
      expect(await service.getCachedOfficialAccountSummary('https://two', 'owner', 'employee-1'), isNull);
      expect(await service.getCachedOfficialAccountSummary('https://one', 'other', 'employee-1'), isNull);
      expect(await service.getCachedOfficialAccountSummary('https://one', 'owner', 'employee-2'), isNull);
      await store.close();
      final reopenedStore = LocalSqliteStore(databasePath: path);
      final reopened = EmployeeFinancialOfflineService(store: reopenedStore);
      expect((await reopened.getCachedOfficialAccountSummary('https://one', 'owner', 'employee-1'))!['summary'], {'accountBalance': -20});
      await reopenedStore.close();
    });

    test('production correction remains official until synchronized after restart', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: path);
      final service = EmployeeFinancialOfflineService(store: store);
      await service.cacheOfficialProduction('owner', 'employee-1', 2026, 5, [
        {'id': 'production-1', 'quantity': 1, 'calculatedAmount': 100, 'version': 'version-1'},
      ]);
      await service.queueProductionCorrection(
        employeeId: 'employee-1', productionId: 'production-1', expectedVersion: 'version-1',
        year: 2026, month: 5, quantity: 2, userName: 'owner', reason: 'wrong quantity',
      );
      expect((await service.getCachedOfficialProduction('owner', 'employee-1', 2026, 5)).single['calculatedAmount'], 100);
      expect(await service.getCachedOfficialProduction('other', 'employee-1', 2026, 5), isEmpty);
      await store.close();
      final reopenedStore = LocalSqliteStore(databasePath: path);
      final reopened = EmployeeFinancialOfflineService(store: reopenedStore);
      Future<int> push(String user, http.Client client) => reopened.pushPendingProductionCorrections(
        employeeId: 'employee-1', baseUrl: 'http://127.0.0.1:5200', authToken: 'token', userName: user, client: client,
      );
      await expectLater(push('owner', _ProductionCorrectionClient(offline: true)), throwsA(isA<http.ClientException>()));
      expect((await reopened.getCachedOfficialProduction('owner', 'employee-1', 2026, 5)).single['calculatedAmount'], 100);
      final client = _ProductionCorrectionClient();
      expect(await push('other', client), 0);
      expect(await push('owner', client), 1);
      expect(await push('owner', client), 0);
      expect(client.requests, 1);
      expect(client.idempotencyKey, isNotEmpty);
      final official = (await reopened.getCachedOfficialProduction('owner', 'employee-1', 2026, 5)).single;
      expect(official['calculatedAmount'] ?? official['CalculatedAmount'], 200);
      expect(official['version'] ?? official['Version'], 'version-2');
      expect(official['isCorrected'], isTrue);
      await reopenedStore.close();
    });

    test('production correction conflict preserves original and stops retrying', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: path);
      final service = EmployeeFinancialOfflineService(store: store);
      await service.cacheOfficialProduction('owner', 'employee-1', 2026, 5, [
        {'id': 'production-1', 'quantity': 1, 'calculatedAmount': 100, 'version': 'version-1'},
      ]);
      await service.queueProductionCorrection(
        employeeId: 'employee-1', productionId: 'production-1', expectedVersion: 'version-1',
        year: 2026, month: 5, quantity: 2, userName: 'owner', reason: 'wrong quantity',
      );
      final client = _ProductionCorrectionClient(status: 409);
      Future<int> push() => service.pushPendingProductionCorrections(
        employeeId: 'employee-1', baseUrl: 'http://127.0.0.1:5200', authToken: 'token', userName: 'owner', client: client,
      );
      await expectLater(push(), throwsStateError);
      expect(await push(), 0);
      expect(client.requests, 1);
      expect((await service.getCachedOfficialProduction('owner', 'employee-1', 2026, 5)).single['calculatedAmount'], 100);
      await store.close();
    });

    test('employee local record persists and is queued for sync', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: dbPath);
      final service = EmployeeOfflineService(store: store);

      await service.clear();

      final draft = EmployeeDraft(
        employeeCode: 'EMP-1001',
        name: 'موظف محلي',
        phone: '0500000001',
        whatsApp: '967700000001',
        email: 'emp@example.com',
        employeeType: 'Piece',
        pieceUnitRate: 12.5,
      );

      final created = await service.saveEmployeeOffline(draft);

      expect(created.employeeCode, 'EMP-1001');
      expect(created.phone, '0500000001');
      expect(created.whatsApp, '967700000001');
      expect(created.pieceUnitRate, 12.5);
      expect((await service.getLocalEmployees()).length, 1);
      expect((await service.getPendingOperations()).length, 1);

      await service.close();
      await store.close();
    });

    test('employee queued operation survives app restart', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final firstStore = LocalSqliteStore(databasePath: dbPath);
      final firstService = EmployeeOfflineService(store: firstStore);

      await firstService.clear();
      await firstService.saveEmployeeOffline(
        EmployeeDraft(
          employeeCode: 'EMP-2002',
          name: 'موظف بعد إعادة التشغيل',
          employeeType: 'Salary',
          startDate: DateTime(2026, 5, 10),
        ),
      );

      await firstStore.close();

      final reopenedStore = LocalSqliteStore(databasePath: dbPath);
      final reopened = EmployeeOfflineService(store: reopenedStore);
      final localEmployees = await reopened.getLocalEmployees();
      final pending = await reopened.getPendingOperations();

      expect(localEmployees, hasLength(1));
      expect(localEmployees.first.employeeCode, 'EMP-2002');
      expect(localEmployees.first.startDate, DateTime(2026, 5, 10));
      expect(localEmployees.first.endDate, isNull);
      expect(pending, hasLength(1));
      expect(pending.first.entityType, 'employee');
      expect(pending.first.syncState, SyncState.pending);

      await reopened.close();
    });

    test('employee push and pull keep pending state and server records consistent', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final service = EmployeeOfflineService(
        store: LocalSqliteStore(databasePath: dbPath),
      );
      await service.clear();

      await service.saveEmployeeOffline(
        EmployeeDraft(
          employeeCode: 'EMP-PUSH',
          name: 'موظف انتظار',
          employeeType: 'Piece',
          startDate: DateTime(2026, 5, 10),
          endDate: DateTime(2026, 6, 10),
        ),
      );

      final client = _EmployeePushPullClient();
      final pushed = await service.pushPendingEmployees(
        baseUrl: 'http://127.0.0.1:5200',
        userName: 'admin',
        client: client,
      );
      expect(pushed, 1);
      expect(client.pushedPayload!['startDate'], '2026-05-10');
      expect(client.pushedPayload!['endDate'], '2026-06-10');
      expect(await service.getPendingOperations(), isEmpty);

      final pulled = await service.pullEmployees(
        baseUrl: 'http://127.0.0.1:5200',
        userName: 'admin',
        client: client,
      );
      expect(pulled, 1);
      expect(
        (await service.getLocalEmployees()).any(
          (employee) => employee.employeeCode == 'EMP-PULLED',
        ),
        isTrue,
      );

      await service.close();
    });

    test('offline rehire survives restart and retries with the same idempotency key', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final firstStore = LocalSqliteStore(databasePath: path);
      final firstService = EmployeeOfflineService(store: firstStore);
      final employee = Employee(
        id: '60ee198f-bf94-4dd1-805e-809c70ca6715', employeeCode: 'EMP-REHIRE', name: 'موظف',
        employeeType: 'Salary', startDate: DateTime(2026, 5, 1), endDate: DateTime(2026, 5, 10),
      );
      await firstService.updateEmployeeOffline(employee, EmployeeDraft(
        employeeCode: employee.employeeCode, name: employee.name, employeeType: employee.employeeType,
        startDate: DateTime(2026, 5, 20),
      ));
      await firstStore.close();

      final reopenedStore = LocalSqliteStore(databasePath: path);
      final service = EmployeeOfflineService(store: reopenedStore);
      final client = _EmployeePushPullClient(failFirstPush: true);
      Future<int> push() => service.pushPendingEmployees(baseUrl: 'http://127.0.0.1:5200', userName: 'admin', client: client);
      await expectLater(push(), throwsA(isA<http.ClientException>()));
      expect(await service.getPendingOperations(), hasLength(1));
      expect(await push(), 1);
      expect(await push(), 0);
      expect(client.idempotencyKeys, hasLength(2));
      expect(client.idempotencyKeys.first, client.idempotencyKeys.last);
      expect(client.pushedPayload!['id'], employee.id);
      expect(client.pushedPayload!['startDate'], '2026-05-20');
      expect(client.pushedPayload!['endDate'], isNull);
      await service.close();
    });

    test('offline rehire remains pending when prior close syncs but rehire loses connection', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final service = EmployeeOfflineService(store: LocalSqliteStore(databasePath: path));
      final employee = Employee(
        id: '60ee198f-bf94-4dd1-805e-809c70ca6715', employeeCode: 'EMP-REHIRE-TWO', name: 'موظف',
        employeeType: 'Salary', startDate: DateTime(2026, 5, 1),
      );
      final closed = await service.updateEmployeeOffline(employee, EmployeeDraft(
        employeeCode: employee.employeeCode, name: employee.name, employeeType: employee.employeeType,
        startDate: DateTime(2026, 5, 1), endDate: DateTime(2026, 5, 10),
      ));
      await service.updateEmployeeOffline(closed, EmployeeDraft(
        employeeCode: employee.employeeCode, name: employee.name, employeeType: employee.employeeType,
        startDate: DateTime(2026, 5, 20),
      ));
      final client = _EmployeePushPullClient(failOnPushNumber: 2);
      await expectLater(service.pushPendingEmployees(baseUrl: 'http://127.0.0.1:5200', userName: 'admin', client: client), throwsA(isA<http.ClientException>()));
      final local = (await service.getLocalEmployees()).single;
      expect(local.startDate, DateTime(2026, 5, 20));
      expect(local.endDate, isNull);
      expect(await service.getPendingOperations(), hasLength(1));
      await service.close();
    });

    test('offline rehire stays blocked across sync attempts after prior close conflict', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final service = EmployeeOfflineService(store: LocalSqliteStore(databasePath: path));
      final employee = Employee(
        id: '60ee198f-bf94-4dd1-805e-809c70ca6715', employeeCode: 'EMP-REHIRE-CONFLICT', name: 'موظف',
        employeeType: 'Salary', startDate: DateTime(2026, 5, 1),
      );
      final closed = await service.updateEmployeeOffline(employee, EmployeeDraft(
        employeeCode: employee.employeeCode, name: employee.name, employeeType: employee.employeeType,
        startDate: DateTime(2026, 5, 1), endDate: DateTime(2026, 5, 10),
      ));
      await service.updateEmployeeOffline(closed, EmployeeDraft(
        employeeCode: employee.employeeCode, name: employee.name, employeeType: employee.employeeType,
        startDate: DateTime(2026, 5, 20),
      ));
      final client = _EmployeePushPullClient(conflictFirstPush: true);
      Future<int> push() => service.pushPendingEmployees(baseUrl: 'http://127.0.0.1:5200', userName: 'admin', client: client);
      expect(await push(), 0);
      expect(await push(), 0);
      expect(client.idempotencyKeys, hasLength(1));
      expect((await service.getLocalEmployees()).single.startDate, DateTime(2026, 5, 20));
      await service.close();
    });

    test('employee production and expense offline records preserve firstSavedAt and persist across restart', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: dbPath);
      final service = EmployeeFinancialOfflineService(store: store);

      final firstSavedAt = DateTime.utc(2026, 4, 5, 8, 30, 0);
      final production = await service.saveProductionOffline(
        employeeId: 'employee-1',
        operationDate: DateTime(2026, 4, 4),
        quantity: 54,
        resolvedUnitRate: 12.5,
        createdBy: 'ops-2',
        notes: 'تسجيل إنتاج محلي',
        firstSavedAt: firstSavedAt,
      );

      final expense = await service.saveExpenseOffline(
        employeeId: 'employee-1',
        operationDate: DateTime(2026, 4, 4),
        amount: 185.75,
        createdBy: 'ops-2',
        notes: 'مصروف محلي',
        firstSavedAt: firstSavedAt.add(const Duration(minutes: 10)),
      );

      expect(production.firstSavedAt, firstSavedAt);
      expect(expense.firstSavedAt, firstSavedAt.add(const Duration(minutes: 10)));
      expect((await service.getPendingProduction()).length, 1);
      expect((await service.getPendingExpenses()).length, 1);

      await store.close();

      final reopenedStore = LocalSqliteStore(databasePath: dbPath);
      final reopened = EmployeeFinancialOfflineService(store: reopenedStore);
      final persistedProduction = await reopened.getLocalProduction();
      final persistedExpense = await reopened.getLocalExpenses();

      expect(persistedProduction, hasLength(1));
      expect(persistedExpense, hasLength(1));
      expect(persistedProduction.first.firstSavedAt, firstSavedAt);
      expect(persistedExpense.first.firstSavedAt, firstSavedAt.add(const Duration(minutes: 10)));

      await reopened.close();
    });
  });
}
