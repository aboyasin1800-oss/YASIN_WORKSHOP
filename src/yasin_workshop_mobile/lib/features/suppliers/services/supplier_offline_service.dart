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

  Future<void> cacheSuppliers(String userName, List<Supplier> suppliers) =>
      _store.saveAppSetting('supplier_records:$userName', jsonEncode(suppliers.map((supplier) => {
        'id': supplier.id, 'supplierCode': supplier.supplierCode, 'name': supplier.name,
        'contactName': supplier.contactName, 'phone': supplier.phone, 'whatsApp': supplier.whatsApp,
        'email': supplier.email, 'supplierType': supplier.supplierType, 'status': supplier.status,
        'isArchived': supplier.isArchived, 'notes': supplier.notes,
        'createdAt': supplier.createdAt?.toIso8601String(), 'updatedAt': supplier.updatedAt?.toIso8601String(),
      }).toList()));

  Future<List<Supplier>> getCachedSuppliers(String userName) async {
    final value = await _store.readAppSetting('supplier_records:$userName');
    if (value == null || value.isEmpty) return [];
    final decoded = jsonDecode(value);
    return decoded is List ? decoded.whereType<Map<String, dynamic>>().map(Supplier.fromJson).toList() : [];
  }

  Future<void> cachePaymentRecords(String supplierId, List<Map<String, dynamic>> payments, {required String userName}) =>
      _store.saveAppSetting('supplier_payment_records:$userName:$supplierId', jsonEncode(payments));

  Future<List<Map<String, dynamic>>> getCachedPaymentRecords(String supplierId, {required String userName}) async {
    final value = await _store.readAppSetting('supplier_payment_records:$userName:$supplierId');
    if (value == null || value.isEmpty) return [];
    final decoded = jsonDecode(value);
    return decoded is List ? decoded.whereType<Map<String, dynamic>>().toList() : [];
  }

  Future<void> cacheInvoiceRecords(String supplierId, List<Map<String, dynamic>> invoices, {required String userName}) =>
      _store.saveAppSetting('supplier_invoice_records:$userName:$supplierId', jsonEncode(invoices));

  Future<List<Map<String, dynamic>>> getCachedInvoiceRecords(String supplierId, {required String userName}) async {
    final value = await _store.readAppSetting('supplier_invoice_records:$userName:$supplierId');
    if (value == null || value.isEmpty) return [];
    final decoded = jsonDecode(value);
    return decoded is List ? decoded.whereType<Map<String, dynamic>>().toList() : [];
  }

  Future<void> queueInvoiceCorrection({
    required String supplierId,
    required String invoiceId,
    required String expectedVersion,
    required String invoiceNumber,
    required List<Map<String, dynamic>> lines,
    required String reason,
    required String userName,
    String? reference,
    String? notes,
  }) async {
    if (invoiceId.isEmpty || expectedVersion.isEmpty || invoiceNumber.trim().isEmpty ||
        lines.isEmpty || reason.trim().isEmpty || userName.trim().isEmpty) {
      throw StateError('بيانات تصحيح الفاتورة غير مكتملة.');
    }
    final pending = await _foundation.getPendingOperations(entityType: 'supplier-invoice-correction');
    for (final operation in pending) {
      final payload = jsonDecode(operation.payload) as Map<String, dynamic>;
      if (operation.entityId == supplierId && payload['invoiceId'] == invoiceId) {
        throw StateError('يوجد تصحيح لهذه الفاتورة بانتظار المزامنة.');
      }
    }
    await _foundation.enqueueOperation(
      entityType: 'supplier-invoice-correction', entityId: supplierId, operationType: 'update',
      payload: {
        'invoiceId': invoiceId, 'expectedVersion': expectedVersion, 'invoiceNumber': invoiceNumber.trim(),
        'lines': lines, 'reference': reference, 'notes': notes, 'reason': reason.trim(), 'userName': userName,
      },
    );
  }

  Future<int> pushPendingInvoiceCorrections({
    required String baseUrl,
    required String authToken,
    required String userName,
    required http.Client client,
    String? supplierId,
  }) async {
    final pending = await _foundation.getPendingOperations(entityType: 'supplier-invoice-correction');
    var pushed = 0;
    for (final operation in pending) {
      if (supplierId != null && operation.entityId != supplierId) continue;
      final payload = jsonDecode(operation.payload) as Map<String, dynamic>;
      if (payload['userName'] != userName) continue;
      if (authToken.isEmpty) throw StateError('يلزم تسجيل الدخول لمزامنة التصحيح.');
      final response = await client.patch(
        Uri.parse('$baseUrl/api/suppliers/${operation.entityId}/invoices/${payload['invoiceId']}'),
        headers: {'Content-Type': 'application/json', 'Authorization': 'Bearer $authToken'},
        body: jsonEncode({
          'expectedVersion': payload['expectedVersion'], 'invoiceNumber': payload['invoiceNumber'],
          'lines': payload['lines'], 'reference': payload['reference'], 'notes': payload['notes'],
          'reason': payload['reason'], 'idempotencyKey': operation.idempotencyKey,
        }),
      ).timeout(const Duration(seconds: 8));
      if (response.statusCode >= 200 && response.statusCode < 300) {
        final result = jsonDecode(response.body);
        if (result is! Map<String, dynamic> ||
            (result['id'] ?? result['Id']) != payload['invoiceId'] ||
            (result['version'] ?? result['Version']) is! String ||
            ((result['version'] ?? result['Version']) as String).isEmpty) {
          throw const FormatException('استجابة تصحيح الفاتورة غير صالحة.');
        }
        final cached = await getCachedInvoiceRecords(operation.entityId, userName: userName);
        for (final invoice in cached) {
          if ((invoice['id'] ?? invoice['Id']) == payload['invoiceId']) invoice.addAll(result);
        }
        await cacheInvoiceRecords(operation.entityId, cached, userName: userName);
        await _foundation.updateOperationState(operation.operationId, SyncState.synced);
        pushed++;
      } else if (response.statusCode == 409) {
        await _foundation.updateOperationState(operation.operationId, SyncState.conflict, lastError: response.body);
        throw StateError('تعارض التصحيح مع بيانات أحدث. حدّث الفواتير وأعد المحاولة.');
      } else if (response.statusCode >= 400 && response.statusCode < 500) {
        await _foundation.updateOperationState(operation.operationId, SyncState.failed, lastError: response.body);
        throw StateError('رُفض التصحيح. تحقق من الصلاحية والبيانات.');
      } else {
        throw StateError('تعذر اعتماد التصحيح؛ سيبقى بانتظار المزامنة.');
      }
    }
    return pushed;
  }

  Future<void> queuePaymentCorrection({
    required String supplierId,
    required String paymentId,
    required String expectedVersion,
    required double amount,
    required String reason,
    required String userName,
    String? reference,
    String? notes,
  }) async {
    if (paymentId.isEmpty || expectedVersion.isEmpty || amount <= 0 || !amount.isFinite ||
        reason.trim().isEmpty || userName.trim().isEmpty) {
      throw StateError('بيانات تصحيح الدفعة غير مكتملة.');
    }
    final pending = await _foundation.getPendingOperations(entityType: 'supplier-payment-correction');
    for (final operation in pending) {
      final payload = jsonDecode(operation.payload) as Map<String, dynamic>;
      if (operation.entityId == supplierId && payload['paymentId'] == paymentId) {
        throw StateError('يوجد تصحيح لهذه الدفعة بانتظار المزامنة.');
      }
    }
    await _foundation.enqueueOperation(
      entityType: 'supplier-payment-correction', entityId: supplierId, operationType: 'update',
      payload: {
        'paymentId': paymentId, 'expectedVersion': expectedVersion, 'amount': amount,
        'reference': reference, 'notes': notes, 'reason': reason.trim(), 'userName': userName,
      },
    );
  }

  Future<int> pushPendingPaymentCorrections({
    required String baseUrl,
    required String authToken,
    required String userName,
    required http.Client client,
    String? supplierId,
  }) async {
    final pending = await _foundation.getPendingOperations(entityType: 'supplier-payment-correction');
    var pushed = 0;
    for (final operation in pending) {
      if (supplierId != null && operation.entityId != supplierId) continue;
      final payload = jsonDecode(operation.payload) as Map<String, dynamic>;
      if (payload['userName'] != userName) continue;
      if (authToken.isEmpty) throw StateError('يلزم تسجيل الدخول لمزامنة التصحيح.');
      final response = await client.patch(
        Uri.parse('$baseUrl/api/suppliers/${operation.entityId}/payments/${payload['paymentId']}'),
        headers: {'Content-Type': 'application/json', 'Authorization': 'Bearer $authToken'},
        body: jsonEncode({
          'expectedVersion': payload['expectedVersion'], 'amount': payload['amount'],
          'reference': payload['reference'], 'notes': payload['notes'], 'reason': payload['reason'],
          'idempotencyKey': operation.idempotencyKey,
        }),
      ).timeout(const Duration(seconds: 8));
      if (response.statusCode >= 200 && response.statusCode < 300) {
        final result = jsonDecode(response.body);
        if (result is! Map<String, dynamic> ||
            (result['id'] ?? result['Id']) != payload['paymentId'] ||
            (result['version'] ?? result['Version']) is! String ||
            ((result['version'] ?? result['Version']) as String).isEmpty) {
          throw const FormatException('استجابة تصحيح الدفعة غير صالحة.');
        }
        final cached = await getCachedPaymentRecords(operation.entityId, userName: userName);
        for (final payment in cached) {
          if ((payment['id'] ?? payment['Id']) == payload['paymentId']) {
            payment.addAll(result);
          }
        }
        await cachePaymentRecords(operation.entityId, cached, userName: userName);
        await _foundation.updateOperationState(operation.operationId, SyncState.synced);
        pushed++;
      } else if (response.statusCode == 409) {
        await _foundation.updateOperationState(operation.operationId, SyncState.conflict, lastError: response.body);
        throw StateError('تعارض التصحيح مع بيانات أحدث. حدّث الدفعات وأعد المحاولة.');
      } else if (response.statusCode >= 400 && response.statusCode < 500) {
        await _foundation.updateOperationState(operation.operationId, SyncState.failed, lastError: response.body);
        throw StateError('رُفض التصحيح. تحقق من الصلاحية والبيانات.');
      } else {
        throw StateError('تعذر اعتماد التصحيح؛ سيبقى بانتظار المزامنة.');
      }
    }
    return pushed;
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
