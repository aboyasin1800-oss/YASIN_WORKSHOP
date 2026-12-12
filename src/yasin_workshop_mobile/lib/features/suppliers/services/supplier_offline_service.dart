import 'dart:convert';

import 'package:http/http.dart' as http;

import '../../../core/offline/local_sync_store.dart';
import '../../../core/offline/offline_foundation.dart';
import '../../../core/offline/sync_models.dart';
import '../models/supplier.dart';

class SupplierOfflineService {
  SupplierOfflineService({LocalSqliteStore? store, OfflineFoundation? foundation})
      : _store = store ?? LocalSqliteStore() {
    _foundation = foundation ?? OfflineFoundation(store: _store);
  }

  final LocalSqliteStore _store;
  late final OfflineFoundation _foundation;

  Future<Supplier> saveSupplierOffline(SupplierDraft draft) async {
    final now = DateTime.now().toUtc();
    final supplier = Supplier(
      id: 'supplier-offline-${now.microsecondsSinceEpoch}',
      supplierCode: draft.supplierCode,
      name: draft.name,
      contactName: draft.contactName,
      phone: draft.phone,
      whatsApp: draft.whatsApp,
      email: draft.email,
      supplierType: draft.supplierType,
      status: draft.status,
      isArchived: draft.isArchived,
      notes: draft.notes,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.pending,
    );

    await _store.saveLocalEntity(
      'supplier',
      supplier.supplierCode,
      {
        'id': supplier.id,
        'supplierCode': supplier.supplierCode,
        'name': supplier.name,
        'contactName': supplier.contactName,
        'phone': supplier.phone,
        'whatsApp': supplier.whatsApp,
        'email': supplier.email,
        'supplierType': supplier.supplierType,
        'status': supplier.status,
        'isArchived': supplier.isArchived,
        'notes': supplier.notes,
        'createdAt': supplier.createdAt?.toUtc().toIso8601String(),
        'updatedAt': supplier.updatedAt?.toUtc().toIso8601String(),
      },
      id: supplier.id,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.pending,
    );

    await _foundation.enqueueOperation(
      entityType: 'supplier',
      entityId: supplier.id,
      operationType: 'create',
      payload: {
        'id': supplier.id,
        'supplierCode': supplier.supplierCode,
        'name': supplier.name,
        'contactName': supplier.contactName,
        'phone': supplier.phone,
        'whatsApp': supplier.whatsApp,
        'email': supplier.email,
        'supplierType': supplier.supplierType,
        'status': supplier.status,
        'isArchived': supplier.isArchived,
        'notes': supplier.notes,
      },
      baseVersion: '',
      correlationId: 'supplier-${supplier.id}',
      idempotencyKey: 'supplier-${supplier.supplierCode}-${now.microsecondsSinceEpoch}',
    );

    return supplier;
  }

  Future<Supplier> updateSupplierOffline(String id, SupplierDraft draft) async {
    final now = DateTime.now().toUtc();
    final supplier = Supplier(
      id: id,
      supplierCode: draft.supplierCode,
      name: draft.name,
      contactName: draft.contactName,
      phone: draft.phone,
      whatsApp: draft.whatsApp,
      email: draft.email,
      supplierType: draft.supplierType,
      status: draft.status,
      isArchived: draft.isArchived,
      notes: draft.notes,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.pending,
    );

    final payload = <String, dynamic>{
      'id': id,
      'supplierCode': draft.supplierCode,
      'name': draft.name,
      'contactName': draft.contactName,
      'phone': draft.phone,
      'whatsApp': draft.whatsApp,
      'email': draft.email,
      'supplierType': draft.supplierType,
      'status': draft.status,
      'isArchived': draft.isArchived,
      'notes': draft.notes,
      'updatedAt': now.toIso8601String(),
    };

    await _store.saveLocalEntity(
      'supplier',
      draft.supplierCode,
      payload,
      id: id,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.pending,
    );

    await _foundation.enqueueOperation(
      entityType: 'supplier',
      entityId: id,
      operationType: 'update',
      payload: payload,
      baseVersion: '',
      correlationId: 'supplier-update-$id',
      idempotencyKey: 'supplier-update-$id-${now.microsecondsSinceEpoch}',
    );

    return supplier;
  }

  Future<Map<String, dynamic>> saveInvoiceOffline({
    required String supplierId,
    required String invoiceNumber,
    required DateTime operationDate,
    required String currency,
    required List<Map<String, dynamic>> lines,
    String? reference,
    String? notes,
    required String idempotencyKey,
  }) async {
    final now = DateTime.now().toUtc();
    final payload = <String, dynamic>{
      'invoiceNumber': invoiceNumber,
      'operationDate': operationDate.toUtc().toIso8601String(),
      'currency': currency,
      'lines': lines,
      'reference': reference,
      'notes': notes,
      'createdAt': now.toIso8601String(),
      'syncState': SyncState.pending.name,
    };

    await _store.saveLocalEntity(
      'supplier-invoice',
      supplierId,
      payload,
      id: idempotencyKey,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.pending,
    );
    await _foundation.enqueueOperation(
      entityType: 'supplier-invoice',
      entityId: supplierId,
      operationType: 'create',
      payload: payload,
      correlationId: 'supplier-invoice-$idempotencyKey',
      idempotencyKey: idempotencyKey,
    );

    return {...payload, 'supplierId': supplierId, 'idempotencyKey': idempotencyKey};
  }

  Future<Map<String, dynamic>> savePaymentOffline({
    required String supplierId,
    required DateTime operationDate,
    required double amount,
    required String currency,
    String? reference,
    String? notes,
    required String idempotencyKey,
  }) async {
    final now = DateTime.now().toUtc();
    final payload = <String, dynamic>{
      'operationDate': operationDate.toUtc().toIso8601String(),
      'amount': amount,
      'currency': currency,
      'reference': reference,
      'notes': notes,
      'createdAt': now.toIso8601String(),
      'syncState': SyncState.pending.name,
    };

    await _store.saveLocalEntity(
      'supplier-payment',
      supplierId,
      payload,
      id: idempotencyKey,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.pending,
    );
    await _foundation.enqueueOperation(
      entityType: 'supplier-payment',
      entityId: supplierId,
      operationType: 'create',
      payload: payload,
      correlationId: 'supplier-payment-$idempotencyKey',
      idempotencyKey: idempotencyKey,
    );

    return {...payload, 'supplierId': supplierId, 'idempotencyKey': idempotencyKey};
  }

  Future<int> pushPendingSupplierOperations({
    required String baseUrl,
    String authToken = '',
    required String userName,
    http.Client? client,
  }) async {
    final clientToUse = client ?? http.Client();
    final pending = await _foundation.getPendingOperations(entityType: 'supplier');
    var pushed = 0;

    for (final operation in pending) {
      final payload = jsonDecode(operation.payload);
      if (payload is! Map<String, dynamic>) continue;
      await _foundation.updateOperationState(operation.operationId, SyncState.syncing);

      final response = await clientToUse
          .post(
            Uri.parse('$baseUrl/api/supplier-sync/push'),
            headers: {
              'Content-Type': 'application/json',
              if (authToken.isNotEmpty)
                'Authorization': 'Bearer $authToken'
              else
                'X-User-Name': userName,
            },
            body: jsonEncode(<String, dynamic>{
              'operationId': operation.operationId,
              'clientId': 'flutter-offline-supplier',
              'entityType': 'supplier',
              'entityId': operation.entityId,
              'operationType': operation.operationType.name,
              'payload': jsonEncode(payload),
              'baseVersion': '',
              'idempotencyKey': operation.idempotencyKey,
            }),
          )
          .timeout(const Duration(seconds: 8));

      if (response.statusCode >= 200 && response.statusCode < 300) {
        await _store.saveLocalEntity(
          'supplier',
          payload['supplierCode']?.toString() ?? operation.entityId,
          {...payload, 'syncState': SyncState.synced.name},
          id: operation.entityId,
          syncState: SyncState.synced,
        );
        await _foundation.updateOperationState(operation.operationId, SyncState.synced);
        pushed += 1;
      } else if (response.statusCode == 409) {
        await _foundation.updateOperationState(operation.operationId, SyncState.conflict, lastError: response.body);
      } else {
        await _foundation.updateOperationState(operation.operationId, SyncState.failed, lastError: response.body);
      }
    }

    return pushed;
  }

  Future<int> pushPendingFinancialOperations({
    required String baseUrl,
    String authToken = '',
    required String userName,
    http.Client? client,
  }) async {
    final clientToUse = client ?? http.Client();
    final pending = await _foundation.getPendingOperations();
    var pushed = 0;

    for (final operation in pending) {
      if (operation.entityType != 'supplier-invoice' &&
          operation.entityType != 'supplier-payment') {
        continue;
      }

      final payload = jsonDecode(operation.payload);
      if (payload is! Map<String, dynamic>) continue;
      await _foundation.updateOperationState(operation.operationId, SyncState.syncing);

      late final http.Response response;
      if (operation.entityType == 'supplier-invoice') {
        response = await clientToUse
            .post(
              Uri.parse('$baseUrl/api/suppliers/${operation.entityId}/invoices'),
              headers: {
                'Content-Type': 'application/json',
                if (authToken.isNotEmpty)
                  'Authorization': 'Bearer $authToken'
                else
                  'X-User-Name': userName,
                'Idempotency-Key': operation.idempotencyKey,
              },
              body: jsonEncode(<String, dynamic>{
                'InvoiceNumber': payload['invoiceNumber'],
                'OperationDate': payload['operationDate'],
                'Currency': payload['currency'],
                'Lines': payload['lines'],
                'Reference': payload['reference'],
                'Notes': payload['notes'],
                'IdempotencyKey': operation.idempotencyKey,
              }),
            )
            .timeout(const Duration(seconds: 8));
      } else {
        response = await clientToUse
            .post(
              Uri.parse('$baseUrl/api/suppliers/${operation.entityId}/payments'),
              headers: {
                'Content-Type': 'application/json',
                if (authToken.isNotEmpty)
                  'Authorization': 'Bearer $authToken'
                else
                  'X-User-Name': userName,
                'Idempotency-Key': operation.idempotencyKey,
              },
              body: jsonEncode(<String, dynamic>{
                'OperationDate': payload['operationDate'],
                'Amount': payload['amount'],
                'Currency': payload['currency'],
                'Reference': payload['reference'],
                'Notes': payload['notes'],
                'IdempotencyKey': operation.idempotencyKey,
              }),
            )
            .timeout(const Duration(seconds: 8));
      }

      if (response.statusCode >= 200 && response.statusCode < 300) {
        await _store.saveLocalEntity(
          operation.entityType,
          operation.entityId,
          {...payload, 'syncState': SyncState.synced.name},
          id: operation.idempotencyKey,
          syncState: SyncState.synced,
        );
        await _foundation.updateOperationState(operation.operationId, SyncState.synced);
        pushed += 1;
      } else if (response.statusCode == 409) {
        await _foundation.updateOperationState(operation.operationId, SyncState.conflict, lastError: response.body);
      } else {
        await _foundation.updateOperationState(operation.operationId, SyncState.failed, lastError: response.body);
      }
    }

    return pushed;
  }

  Future<List<Supplier>> getLocalSuppliers() async {
    final rows = await _store.getLocalEntities('supplier');
    return rows
        .map((row) {
          final payload = jsonDecode(row['payload'] as String) as Map<String, dynamic>;
          return Supplier.fromJson(payload);
        })
        .toList(growable: false);
  }

  Future<List<SyncOutboxOperation>> getPendingOperations() async {
    return _foundation.getPendingOperations(entityType: 'supplier');
  }

  Future<void> clear() async {
    await _store.deleteAll();
  }

  Future<void> close() async {
    await _store.close();
  }
}
