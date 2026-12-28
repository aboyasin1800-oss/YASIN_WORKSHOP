import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:yasin_workshop_mobile/core/offline/local_sync_store.dart';
import 'package:yasin_workshop_mobile/core/offline/sync_models.dart';
import 'package:yasin_workshop_mobile/features/suppliers/models/supplier.dart';
import 'package:yasin_workshop_mobile/features/suppliers/services/supplier_offline_service.dart';

void main() {
  group('supplier offline foundation integration', () {
    test('supplier invoice correction survives restart and syncs once', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: path);
      final service = SupplierOfflineService(store: store);
      await service.cacheInvoiceRecords('supplier-1', [
        {'id': 'invoice-1', 'invoiceNumber': 'OLD', 'totalAmount': 100, 'version': 'version-1'},
      ], userName: 'manager');
      await service.queueInvoiceCorrection(
        supplierId: 'supplier-1', invoiceId: 'invoice-1', expectedVersion: 'version-1',
        invoiceNumber: 'NEW', lines: [{'description': 'fabric', 'quantity': 1, 'unitPrice': 50}],
        reason: 'wrong line', userName: 'manager',
      );
      final offline = MockClient((_) async => throw http.ClientException('offline'));
      await expectLater(
        service.pushPendingInvoiceCorrections(baseUrl: 'http://localhost', authToken: 'token', userName: 'manager', client: offline),
        throwsA(isA<http.ClientException>()),
      );
      expect((await service.getCachedInvoiceRecords('supplier-1', userName: 'manager')).single['totalAmount'], 100);
      await store.close();
      final reopened = SupplierOfflineService(store: LocalSqliteStore(databasePath: path));
      var requests = 0;
      final client = MockClient((request) async {
        requests++;
        final payload = jsonDecode(request.body) as Map<String, dynamic>;
        expect(request.method, 'PATCH');
        expect(payload['expectedVersion'], 'version-1');
        expect(payload['invoiceNumber'], 'NEW');
        expect(payload['lines'], hasLength(1));
        expect(payload['idempotencyKey'], isNotEmpty);
        return http.Response(jsonEncode({'id': 'invoice-1', 'invoiceNumber': 'NEW', 'totalAmount': 50, 'version': 'version-2'}), 200);
      });
      expect(await reopened.pushPendingInvoiceCorrections(baseUrl: 'http://localhost', authToken: 'token', userName: 'other', client: client), 0);
      expect(await reopened.pushPendingInvoiceCorrections(baseUrl: 'http://localhost', authToken: 'token', userName: 'manager', client: client), 1);
      expect(await reopened.pushPendingInvoiceCorrections(baseUrl: 'http://localhost', authToken: 'token', userName: 'manager', client: client), 0);
      expect(requests, 1);
      expect((await reopened.getCachedInvoiceRecords('supplier-1', userName: 'manager')).single['totalAmount'], 50);
      await reopened.close();
    });

    test('supplier payment correction survives restart and syncs once', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: path);
      final service = SupplierOfflineService(store: store);
      await service.cachePaymentRecords('supplier-1', [
        {'id': 'payment-1', 'amount': 60, 'version': 'version-1'},
      ], userName: 'manager');
      await service.queuePaymentCorrection(
        supplierId: 'supplier-1', paymentId: 'payment-1', expectedVersion: 'version-1',
        amount: 30, reason: 'wrong amount', userName: 'manager',
      );
      final offline = MockClient((_) async => throw http.ClientException('offline'));
      await expectLater(
        service.pushPendingPaymentCorrections(baseUrl: 'http://localhost', authToken: 'token', userName: 'manager', client: offline),
        throwsA(isA<http.ClientException>()),
      );
      expect((await service.getCachedPaymentRecords('supplier-1', userName: 'manager')).single['amount'], 60);
      expect(await service.getCachedPaymentRecords('supplier-1', userName: 'other'), isEmpty);
      await store.close();

      final reopenedStore = LocalSqliteStore(databasePath: path);
      final reopened = SupplierOfflineService(store: reopenedStore);
      var requests = 0;
      final client = MockClient((request) async {
        requests++;
        final payload = jsonDecode(request.body) as Map<String, dynamic>;
        expect(request.method, 'PATCH');
        expect(payload['expectedVersion'], 'version-1');
        expect(payload['amount'], 30);
        expect(payload['idempotencyKey'], isNotEmpty);
        return http.Response(jsonEncode({'id': 'payment-1', 'amount': 30, 'version': 'version-2'}), 200);
      });
      expect(await reopened.pushPendingPaymentCorrections(baseUrl: 'http://localhost', authToken: 'token', userName: 'other', client: client), 0);
      expect(requests, 0);
      expect(await reopened.pushPendingPaymentCorrections(baseUrl: 'http://localhost', authToken: 'token', userName: 'manager', client: client), 1);
      expect(await reopened.pushPendingPaymentCorrections(baseUrl: 'http://localhost', authToken: 'token', userName: 'manager', client: client), 0);
      expect(requests, 1);
      expect((await reopened.getCachedPaymentRecords('supplier-1', userName: 'manager')).single['amount'], 30);
      expect((await reopened.getCachedPaymentRecords('supplier-1', userName: 'manager')).single['version'], 'version-2');
      await reopened.close();
    });

    test('supplier payment correction conflict is not retried', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: path);
      final service = SupplierOfflineService(store: store);
      await service.queuePaymentCorrection(
        supplierId: 'supplier-1', paymentId: 'payment-1', expectedVersion: 'old',
        amount: 25, reason: 'wrong amount', userName: 'manager',
      );
      var requests = 0;
      final client = MockClient((_) async { requests++; return http.Response('conflict', 409); });
      await expectLater(
        service.pushPendingPaymentCorrections(baseUrl: 'http://localhost', authToken: 'token', userName: 'manager', client: client),
        throwsStateError,
      );
      expect(await service.pushPendingPaymentCorrections(baseUrl: 'http://localhost', authToken: 'token', userName: 'manager', client: client), 0);
      expect(requests, 1);
      await service.close();
    });

    test('supplier local record persists and is queued for sync', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: dbPath);
      final service = SupplierOfflineService(store: store);

      await service.clear();

      final draft = SupplierDraft(
        supplierCode: 'SUP-LOCAL-1',
        name: 'Supplier Local Proof',
        contactName: 'Local Contact',
        phone: '0500000001',
        whatsApp: '967700000001',
        email: 'supplier.local@example.com',
        supplierType: 'General',
        status: 'Active',
        notes: 'Supplier offline proof',
      );

      final created = await service.saveSupplierOffline(draft);

      expect(created.supplierCode, 'SUP-LOCAL-1');
      expect(created.phone, '0500000001');
      expect(created.whatsApp, '967700000001');
      expect(created.email, 'supplier.local@example.com');
      expect(created.notes, 'Supplier offline proof');
      expect((await service.getLocalSuppliers()).length, 1);
      expect((await service.getPendingOperations()).length, 1);

      await service.close();
      await store.close();
    });

    test('supplier queued operation survives app restart', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final firstStore = LocalSqliteStore(databasePath: dbPath);
      final firstService = SupplierOfflineService(store: firstStore);

      await firstService.clear();
      await firstService.saveSupplierOffline(
        SupplierDraft(
          supplierCode: 'SUP-RESTART-1',
          name: 'Supplier After Restart',
          supplierType: 'Material',
          status: 'Active',
        ),
      );

      await firstStore.close();

      final reopenedStore = LocalSqliteStore(databasePath: dbPath);
      final reopened = SupplierOfflineService(store: reopenedStore);
      final localSuppliers = await reopened.getLocalSuppliers();
      final pending = await reopened.getPendingOperations();

      expect(localSuppliers, hasLength(1));
      expect(localSuppliers.first.supplierCode, 'SUP-RESTART-1');
      expect(pending, hasLength(1));
      expect(pending.first.entityType, 'supplier');
      expect(pending.first.syncState, SyncState.pending);

      await reopened.close();
    });
  });
}
