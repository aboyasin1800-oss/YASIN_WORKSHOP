import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:yasin_workshop_mobile/core/offline/local_sync_store.dart';
import 'package:yasin_workshop_mobile/core/offline/offline_foundation.dart';
import 'package:yasin_workshop_mobile/core/offline/sync_models.dart';
import 'package:yasin_workshop_mobile/features/customers/services/customer_offline_service.dart';
import 'package:yasin_workshop_mobile/features/customers/services/customer_monthly_price_offline_service.dart';
import 'package:yasin_workshop_mobile/features/customers/services/customer_piece_batch_offline_service.dart';
import 'package:yasin_workshop_mobile/features/customers/services/customer_payment_offline_service.dart';

class _FakeClient extends http.BaseClient {
  _FakeClient(this._responseBody);

  final String _responseBody;

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    final body = http.Response(_responseBody, 200, headers: {'content-type': 'application/json'});
    return http.StreamedResponse(Stream.value(body.bodyBytes), body.statusCode, headers: body.headers);
  }
}

class _ConflictClient extends http.BaseClient {
  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    return http.StreamedResponse(Stream.value(utf8.encode('conflict')), 409);
  }
}

void main() {
  group('offline-first customer store', () {
    test('customer payment correction queues and syncs once after restart', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: path);
      final service = CustomerPaymentOfflineService(store: store);
      await service.cacheOfficialPayments('customer-1', 'owner', [
        {'Id': 'payment-1', 'Amount': 100, 'Version': 'version-1'},
      ]);
      await service.queuePaymentCorrection(
        customerId: 'customer-1', paymentId: 'payment-1', expectedVersion: 'version-1',
        amount: 70, reason: 'wrong amount', userName: 'owner',
      );
      expect((await service.getCachedOfficialPayments('customer-1', 'owner')).single['Amount'], 100);
      expect(await service.getCachedOfficialPayments('customer-1', 'other'), isEmpty);
      await store.close();
      final reopenedStore = LocalSqliteStore(databasePath: path);
      final reopened = CustomerPaymentOfflineService(store: reopenedStore);
      final client = _FakeClient(jsonEncode({'id': 'payment-1', 'amount': 70, 'version': 'version-2'}));
      Future<int> push(String user) => reopened.pushPendingPaymentCorrections(
        customerId: 'customer-1', baseUrl: 'http://127.0.0.1:5200', authToken: 'token', userName: user, client: client,
      );
      expect(await push('other'), 0);
      expect(await push('owner'), 1);
      expect(await push('owner'), 0);
      expect((await reopened.getCachedOfficialPayments('customer-1', 'owner')).single['amount'], 70);
      expect((await reopened.getCachedOfficialPayments('customer-1', 'owner')).single['version'], 'version-2');
      await reopenedStore.close();
    });

    test('customer payment correction conflict preserves official amount and stops retrying', () async {
      final path = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: path);
      final service = CustomerPaymentOfflineService(store: store);
      await service.cacheOfficialPayments('customer-1', 'owner', [
        {'id': 'payment-1', 'amount': 100, 'version': 'version-1'},
      ]);
      await service.queuePaymentCorrection(
        customerId: 'customer-1', paymentId: 'payment-1', expectedVersion: 'version-1',
        amount: 70, reason: 'wrong amount', userName: 'owner',
      );
      Future<int> push() => service.pushPendingPaymentCorrections(
        customerId: 'customer-1', baseUrl: 'http://127.0.0.1:5200', authToken: 'token',
        userName: 'owner', client: _ConflictClient(),
      );
      await expectLater(push(), throwsStateError);
      expect(await push(), 0);
      expect((await service.getCachedOfficialPayments('customer-1', 'owner')).single['amount'], 100);
      await store.close();
    });

    test('piece correction remains queued across restart and syncs once', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final service = CustomerPieceBatchOfflineService(databasePath: dbPath);
      await service.savePieceBatchSynced(
        batchId: 'batch-1', customerId: 'customer-1', idempotencyKey: 'batch-key',
        operationDate: DateTime.utc(2026, 12, 1), appliedUnitPrice: 100,
        currency: 'YER', pieces: [
          {'id': 'piece-1', 'pieceName': 'old', 'pageNumber': '1', 'isDelivered': true},
        ],
      );
      await service.queuePieceCorrection(
        customerId: 'customer-1', pieceId: 'piece-1',
        originalPieceName: 'old', originalPageNumber: '1',
        expectedVersion: 'version-1',
        pieceName: 'new', pageNumber: '2', reason: 'correction', userName: 'owner',
      );
      await expectLater(
        service.queuePieceCorrection(
          customerId: 'customer-1', pieceId: 'piece-1',
          originalPieceName: 'old', originalPageNumber: '1',
          expectedVersion: 'version-1',
          pieceName: 'new', pageNumber: '2', reason: 'correction', userName: 'owner',
        ),
        throwsStateError,
      );
      await service.close();

      final reopened = CustomerPieceBatchOfflineService(databasePath: dbPath);
      final client = _FakeClient(jsonEncode({
        'version': 'version-2',
        'piece': {'id': 'piece-1', 'pieceName': 'new', 'pageNumber': '2'},
      }));
      Future<int> push(String user) => reopened.pushPendingPieceCorrections(
        customerId: 'customer-1', baseUrl: 'http://127.0.0.1:5200',
        authToken: '', userName: user, client: client,
      );
      expect(await push('different-user'), 0);
      expect(await push('owner'), 1);
      expect(await push('owner'), 0);
      final pieces = await reopened.getLocalPieces('customer-1');
      expect(pieces.single.pieceId, 'piece-1');
      expect(pieces.single.pieceName, 'new');
      expect(pieces.single.pageNumber, '2');
      expect(pieces.single.isDelivered, isTrue);
      expect(pieces.single.appliedUnitPrice, 100);
      expect(pieces.single.operationDate, DateTime.utc(2026, 12, 1));
      expect(await reopened.getPieceVersion('piece-1'), 'version-2');
      await reopened.close();
    });

    test('piece correction conflict is not silently retried', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final service = CustomerPieceBatchOfflineService(databasePath: dbPath);
      await service.queuePieceCorrection(
        customerId: 'customer-1', pieceId: 'piece-1',
        originalPieceName: 'old', originalPageNumber: '1',
        expectedVersion: 'version-1',
        pieceName: 'new', pageNumber: '2', reason: 'correction', userName: 'owner',
      );
      Future<int> push() => service.pushPendingPieceCorrections(
        customerId: 'customer-1', baseUrl: 'http://127.0.0.1:5200',
        authToken: '', userName: 'owner', client: _ConflictClient(),
      );
      await expectLater(push(), throwsStateError);
      expect(await push(), 0);
      await service.close();
    });

    test('piece correction pull preserves pending local delivery', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final service = CustomerPieceBatchOfflineService(databasePath: dbPath);
      final operationDate = DateTime.utc(2026, 12, 1);
      await service.savePieceBatchSynced(
        batchId: 'batch-1', customerId: 'customer-1', idempotencyKey: 'batch-key',
        operationDate: operationDate, appliedUnitPrice: 100, currency: 'YER',
        pieces: [{'id': 'piece-1', 'pieceName': 'old', 'pageNumber': '1'}],
      );
      await service.markPiecesDeliveredOffline(
        pieceIds: ['piece-1'], customerId: 'customer-1',
        idempotencyKey: 'delivery-1', deliveredBy: 'owner',
      );
      final payload = {
        'id': 'batch-1', 'customerId': 'customer-1',
        'operationDate': operationDate.toIso8601String(),
        'appliedUnitPrice': 100, 'currency': 'YER', 'idempotencyKey': 'batch-key',
        'pieces': [
          {'id': 'piece-1', 'pieceName': 'new', 'pageNumber': '2', 'isDelivered': false},
        ],
      };
      final client = _FakeClient(jsonEncode({
        'items': [
          {'entityType': 'customer_piece_batch', 'entityId': 'batch-1',
            'version': 'version-2', 'payload': jsonEncode(payload)},
        ],
        'nextVersion': 'version-2',
      }));
      expect(await service.pullPieceBatches(
        baseUrl: 'http://127.0.0.1:5200', userName: 'owner', client: client,
      ), 1);
      final piece = (await service.getLocalPieces('customer-1')).single;
      expect(piece.pieceId, 'piece-1');
      expect(piece.pieceName, 'new');
      expect(piece.isDelivered, isTrue);
      expect(piece.deliverySyncState, SyncState.pending);
      expect(await service.getPieceVersion('piece-1'), 'version-2');
      await service.close();
    });

    test('persists outbox operations and keeps state after reopen', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: dbPath);
      await store.deleteAll();

      final operation = SyncOutboxOperation(
        operationId: 'op-1',
        entityType: 'customer',
        entityId: 'cust-1',
        operationType: SyncOperationType.create,
        payload: '{"name":"شركة النور"}',
        createdAt: DateTime.utc(2025, 1, 1),
        attemptCount: 0,
        syncState: SyncState.pending,
        idempotencyKey: 'idem-1',
      );

      await store.saveOutboxOperation(operation);
      final pending = await store.getPendingOperations();

      expect(pending, hasLength(1));
      expect(pending.first.syncState, SyncState.pending);

      await store.close();

      final reopened = LocalSqliteStore(databasePath: dbPath);
      final afterRestart = await reopened.getPendingOperations();
      expect(afterRestart, hasLength(1));
      expect(afterRestart.first.idempotencyKey, 'idem-1');
      await reopened.close();
    });

    test(
      'customer offline service saves a local record and marks it pending',
      () async {
        final dbPath = await LocalSqliteStore.createTestDatabasePath();
        final service = CustomerOfflineService(databasePath: dbPath);
        await service.clear();

        final customer = await service.saveCustomerOffline(
          id: 'customer-local-1',
          name: 'عميل محلي',
          contactName: 'أحمد',
          phone: '0500000001',
          whatsApp: '967700000001',
          email: 'ahmed@example.com',
        );

        expect(customer.name, 'عميل محلي');
        expect(customer.syncState, SyncState.pending);
        expect(customer.phone, '0500000001');
        expect(customer.whatsApp, '967700000001');
        expect(customer.email, 'ahmed@example.com');
        expect(await service.getPendingCustomers(), hasLength(1));

        await service.close();
      },
    );

    test('shared offline foundation keeps operations across restart', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final store = LocalSqliteStore(databasePath: dbPath);
      final foundation = OfflineFoundation(store: store);

      final operationId = await foundation.enqueueOperation(
        entityType: 'supplier',
        entityId: 'supplier-1',
        operationType: 'create',
        payload: {'name': 'مورد محلي'},
        baseVersion: 'v0',
      );

      expect(operationId, isNotEmpty);
      expect(await foundation.getPendingOperations(), hasLength(1));

      await store.close();

      final reopened = LocalSqliteStore(databasePath: dbPath);
      final reopenedFoundation = OfflineFoundation(store: reopened);
      final afterRestart = await reopenedFoundation.getPendingOperations();

      expect(afterRestart, hasLength(1));
      expect(afterRestart.first.entityType, 'supplier');
      expect(afterRestart.first.syncState, SyncState.pending);

      await reopened.close();
    });

    test('customer monthly price persists locally and prevents duplicates', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final service = CustomerMonthlyPriceOfflineService(databasePath: dbPath);
      await service.clear();

      final first = await service.saveCustomerMonthlyPriceOffline(
        customerId: 'customer-1',
        year: 2026,
        month: 11,
        monthlyRate: 1500,
        currency: 'SAR',
      );

      final duplicate = await service.saveCustomerMonthlyPriceOffline(
        customerId: 'customer-1',
        year: 2026,
        month: 11,
        monthlyRate: 1700,
        currency: 'SAR',
      );

      final localPrices = await service.getLocalCustomerMonthlyPrices('customer-1');
      expect(first.monthlyRate, 1500);
      expect(duplicate.monthlyRate, 1500);
      expect(localPrices, hasLength(1));
      expect(localPrices.first.idempotencyKey, isNotEmpty);

      await service.close();

      final reopened = CustomerMonthlyPriceOfflineService(databasePath: dbPath);
      final afterRestart = await reopened.getLocalCustomerMonthlyPrices('customer-1');
      expect(afterRestart, hasLength(1));
      expect(afterRestart.first.year, 2026);
      expect(afterRestart.first.month, 11);
      await reopened.close();
    });

    test('customer monthly price sync pushes pending records and marks them synced', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final service = CustomerMonthlyPriceOfflineService(databasePath: dbPath);
      await service.clear();

      await service.saveCustomerMonthlyPriceOffline(
        customerId: 'customer-2',
        year: 2026,
        month: 12,
        monthlyRate: 1800,
        currency: 'SAR',
      );

      final synced = await service.pushPendingCustomerMonthlyPrices(
        baseUrl: 'http://127.0.0.1:5200',
        userName: 'customer-sync-proof-user',
        client: _FakeClient(jsonEncode({'id': 'price-1', 'message': 'Monthly price saved successfully.'})),
      );

      expect(synced, 1);
      final remaining = await service.getPendingCustomerMonthlyPrices('customer-2');
      expect(remaining, isEmpty);

      final local = await service.getLocalCustomerMonthlyPrices('customer-2');
      expect(local, hasLength(1));
      expect(local.first.syncState, SyncState.synced);
      await service.close();
    });

    test('customer piece batch persists 20 pieces and sync push is retry-safe', () async {
      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final service = CustomerPieceBatchOfflineService(databasePath: dbPath);
      await service.clear();

      final pieces = List.generate(
        20,
        (index) => <String, dynamic>{
          'pieceName': 'قطعة ${index + 1}',
          'pageNumber': '${index + 1}',
        },
      );

      final first = await service.savePieceBatchOffline(
        customerId: 'customer-piece-1',
        operationDate: DateTime.utc(2026, 12, 6),
        appliedUnitPrice: 5000,
        currency: 'SAR',
        pieces: pieces,
      );

      expect(first.pieces, hasLength(20));
      expect(first.totalAmount, 100000);
      expect(first.syncState, SyncState.pending);

      await service.close();
      final reopened = CustomerPieceBatchOfflineService(databasePath: dbPath);
      final afterRestart = await reopened.getLocalPieceBatches('customer-piece-1');
      expect(afterRestart, hasLength(1));
      expect(afterRestart.first.pieces, hasLength(20));

      final pushed = await reopened.pushPendingPieceBatches(
        baseUrl: 'http://127.0.0.1:5200',
        userName: 'customer-sync-proof-user',
        client: _FakeClient(jsonEncode({'ok': true, 'serverVersion': 'v1'})),
      );
      expect(pushed, 1);

      final retry = await reopened.pushPendingPieceBatches(
        baseUrl: 'http://127.0.0.1:5200',
        userName: 'customer-sync-proof-user',
        client: _FakeClient(jsonEncode({'ok': true, 'serverVersion': 'v1'})),
      );
      expect(retry, 0);

      final synced = await reopened.getLocalPieceBatches('customer-piece-1');
      expect(synced, hasLength(1));
      expect(synced.first.syncState, SyncState.synced);
      expect(synced.first.pieces, hasLength(20));
      await reopened.close();
    });
  });
}
