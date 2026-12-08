import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:yasin_workshop_mobile/core/offline/local_sync_store.dart';
import 'package:yasin_workshop_mobile/core/offline/sync_models.dart';
import 'package:yasin_workshop_mobile/features/employees/models/employee.dart';
import 'package:yasin_workshop_mobile/features/employees/services/employee_financial_offline_service.dart';
import 'package:yasin_workshop_mobile/features/employees/services/employee_offline_service.dart';

class _EmployeePushPullClient extends http.BaseClient {
  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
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

void main() {
  group('employee offline foundation integration', () {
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
        ),
      );

      await firstStore.close();

      final reopenedStore = LocalSqliteStore(databasePath: dbPath);
      final reopened = EmployeeOfflineService(store: reopenedStore);
      final localEmployees = await reopened.getLocalEmployees();
      final pending = await reopened.getPendingOperations();

      expect(localEmployees, hasLength(1));
      expect(localEmployees.first.employeeCode, 'EMP-2002');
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
        ),
      );

      final client = _EmployeePushPullClient();
      final pushed = await service.pushPendingEmployees(
        baseUrl: 'http://127.0.0.1:5200',
        userName: 'admin',
        client: client,
      );
      expect(pushed, 1);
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
