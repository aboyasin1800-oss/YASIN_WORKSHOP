import 'dart:convert';
import 'dart:math';

import 'package:http/http.dart' as http;

import '../../../core/offline/local_sync_store.dart';
import '../../../core/offline/sync_models.dart';

String? customerPaymentIdFromResponse(Map<String, dynamic>? response) {
  final paymentValue = response?['payment'] ?? response?['Payment'];
  final payment = paymentValue is Map
      ? paymentValue.cast<String, dynamic>()
      : null;
  final idValue = payment?['id'] ?? payment?['Id'];
  final id = idValue?.toString().trim() ?? '';
  return id.isEmpty ? null : id;
}

class LocalCustomerPaymentRecord {
  const LocalCustomerPaymentRecord({
    required this.paymentId,
    required this.customerId,
    required this.operationDate,
    required this.amount,
    required this.currency,
    this.paymentMethod,
    this.reference,
    this.notes,
    required this.syncState,
    required this.idempotencyKey,
    required this.createdAt,
  });

  final String paymentId;
  final String customerId;
  final DateTime operationDate;
  final double amount;
  final String currency;
  final String? paymentMethod;
  final String? reference;
  final String? notes;
  final SyncState syncState;
  final String idempotencyKey;
  final DateTime createdAt;

  Map<String, dynamic> toJson() => <String, dynamic>{
        'paymentId': paymentId,
        'customerId': customerId,
        'operationDate': operationDate.toUtc().toIso8601String(),
        'amount': amount,
        'currency': currency,
        'paymentMethod': paymentMethod,
        'reference': reference,
        'notes': notes,
        'syncState': syncState.name,
        'idempotencyKey': idempotencyKey,
        'createdAt': createdAt.toUtc().toIso8601String(),
      };
}

class CustomerPaymentOfflineService {
  CustomerPaymentOfflineService({LocalSqliteStore? store})
      : _store = store ?? LocalSqliteStore(databasePath: 'yasin_workshop_customer_local.db');

  final LocalSqliteStore _store;

  Future<void> cacheOfficialPayments(String customerId, String userName, List<Map<String, dynamic>> payments) =>
      _store.saveAppSetting('customer_payment_records:$userName:$customerId', jsonEncode(payments));

  Future<List<Map<String, dynamic>>> getCachedOfficialPayments(String customerId, String userName) async {
    final value = await _store.readAppSetting('customer_payment_records:$userName:$customerId');
    if (value == null || value.isEmpty) return [];
    final decoded = jsonDecode(value);
    return decoded is List ? decoded.whereType<Map<String, dynamic>>().toList() : [];
  }

  Future<void> queuePaymentCorrection({
    required String customerId, required String paymentId, required String expectedVersion,
    required double amount, required String reason, required String userName,
    String? paymentMethod, String? reference, String? notes,
  }) async {
    if (paymentId.isEmpty || expectedVersion.isEmpty || !amount.isFinite || amount <= 0 ||
        reason.trim().isEmpty || userName.trim().isEmpty) {
      throw StateError('بيانات تصحيح الدفعة غير مكتملة.');
    }
    final pending = await _store.getPendingOperations();
    for (final operation in pending) {
      if (operation.entityType != 'customer_payment_correction' || operation.entityId != customerId) continue;
      final payload = jsonDecode(operation.payload) as Map<String, dynamic>;
      if (payload['paymentId'] == paymentId) throw StateError('يوجد تصحيح لهذه الدفعة بانتظار المزامنة.');
    }
    final key = _newGuid();
    await _store.saveOutboxOperation(SyncOutboxOperation(
      operationId: key, entityType: 'customer_payment_correction', entityId: customerId,
      operationType: SyncOperationType.update, createdAt: DateTime.now().toUtc(), attemptCount: 0,
      syncState: SyncState.pending, idempotencyKey: key,
      payload: jsonEncode({
        'paymentId': paymentId, 'expectedVersion': expectedVersion, 'amount': amount,
        'paymentMethod': paymentMethod, 'reference': reference, 'notes': notes,
        'reason': reason.trim(), 'userName': userName,
      }),
    ));
  }

  Future<int> pushPendingPaymentCorrections({
    required String customerId, required String baseUrl, required String authToken,
    required String userName, required http.Client client,
  }) async {
    final pending = await _store.getPendingOperations();
    var pushed = 0;
    for (final operation in pending) {
      if (operation.entityType != 'customer_payment_correction' || operation.entityId != customerId) continue;
      final payload = jsonDecode(operation.payload) as Map<String, dynamic>;
      if (payload['userName'] != userName) continue;
      if (authToken.isEmpty) throw StateError('يلزم تسجيل الدخول لمزامنة التصحيح.');
      final response = await client.patch(
        Uri.parse('$baseUrl/api/customers/$customerId/payments/${payload['paymentId']}'),
        headers: {'Content-Type': 'application/json', 'Authorization': 'Bearer $authToken'},
        body: jsonEncode({
          'expectedVersion': payload['expectedVersion'], 'amount': payload['amount'],
          'paymentMethod': payload['paymentMethod'], 'reference': payload['reference'],
          'notes': payload['notes'], 'reason': payload['reason'], 'idempotencyKey': operation.idempotencyKey,
        }),
      ).timeout(const Duration(seconds: 8));
      if (response.statusCode >= 200 && response.statusCode < 300) {
        final result = jsonDecode(response.body);
        if (result is! Map<String, dynamic> || (result['id'] ?? result['Id']) != payload['paymentId'] ||
            (result['version'] ?? result['Version']) is! String || ((result['version'] ?? result['Version']) as String).isEmpty) {
          throw const FormatException('استجابة تصحيح الدفعة غير صالحة.');
        }
        final cached = await getCachedOfficialPayments(customerId, userName);
        for (final payment in cached) {
          if ((payment['id'] ?? payment['Id']) == payload['paymentId']) {
            payment.removeWhere((key, _) => {'Amount', 'PaymentMethod', 'Reference', 'Notes', 'Version'}.contains(key));
            payment.addAll(result);
          }
        }
        await cacheOfficialPayments(customerId, userName, cached);
        await _store.updateOutboxOperationState(operation.operationId, SyncState.synced);
        pushed++;
      } else if (response.statusCode == 409) {
        await _store.updateOutboxOperationState(operation.operationId, SyncState.conflict, lastError: response.body);
        throw StateError('تعارض التصحيح مع بيانات أحدث. حدّث الدفعات وأعد المحاولة.');
      } else if (response.statusCode >= 400 && response.statusCode < 500) {
        await _store.updateOutboxOperationState(operation.operationId, SyncState.failed, lastError: response.body);
        throw StateError('رُفض التصحيح. تحقق من الصلاحية والبيانات.');
      } else {
        throw StateError('تعذر اعتماد التصحيح؛ سيبقى بانتظار المزامنة.');
      }
    }
    return pushed;
  }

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
    final now = DateTime.now().toUtc();
    final operationDateUtc = DateTime.utc(operationDate.year, operationDate.month, operationDate.day);
    final paymentId = _newGuid();
    final normalizedIdempotencyKey = idempotencyKey?.trim();
    final operationKey = normalizedIdempotencyKey != null && normalizedIdempotencyKey.isNotEmpty
        ? normalizedIdempotencyKey
        : 'customer-payment-$customerId-$paymentId';

    final record = LocalCustomerPaymentRecord(
      paymentId: paymentId,
      customerId: customerId,
      operationDate: operationDateUtc,
      amount: amount,
      currency: currency.trim(),
      paymentMethod: paymentMethod,
      reference: reference,
      notes: notes,
      syncState: SyncState.pending,
      idempotencyKey: operationKey,
      createdAt: now,
    );

    await _store.saveLocalEntity(
      'customer_payment',
      customerId,
      record.toJson(),
      id: paymentId,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.pending,
    );

    final operationId = operationKey;
    await _store.saveOutboxOperation(SyncOutboxOperation(
      operationId: operationId,
      entityType: 'customer_payment',
      entityId: customerId,
      operationType: SyncOperationType.create,
      payload: jsonEncode(record.toJson()),
      createdAt: now,
      attemptCount: 0,
      syncState: SyncState.pending,
      idempotencyKey: operationKey,
    ));

    return record;
  }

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
  }) async {
    final now = DateTime.now().toUtc();
    final record = LocalCustomerPaymentRecord(
      paymentId: paymentId,
      customerId: customerId,
      operationDate: operationDate,
      amount: amount,
      currency: currency.trim(),
      paymentMethod: paymentMethod,
      reference: reference,
      notes: notes,
      syncState: SyncState.synced,
      idempotencyKey: idempotencyKey,
      createdAt: now,
    );

    await _store.saveLocalEntity(
      'customer_payment',
      customerId,
      record.toJson(),
      id: paymentId,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.synced,
    );
  }

  Future<List<LocalCustomerPaymentRecord>> getLocalPayments(String customerId) async {
    final rows = await _store.getLocalEntities('customer_payment');
    final records = <LocalCustomerPaymentRecord>[];

    for (final row in rows) {
      if (row['entity_key']?.toString() != customerId) continue;
      final payload = jsonDecode(row['payload']?.toString() ?? '{}');
      if (payload is! Map<String, dynamic>) continue;

      records.add(LocalCustomerPaymentRecord(
        paymentId: row['id']?.toString() ?? payload['paymentId']?.toString() ?? '',
        customerId: payload['customerId']?.toString() ?? customerId,
        operationDate: DateTime.tryParse(payload['operationDate']?.toString() ?? '') ?? DateTime.now().toUtc(),
        amount: (payload['amount'] as num?)?.toDouble() ?? 0,
        currency: payload['currency']?.toString().trim() ?? '',
        paymentMethod: payload['paymentMethod']?.toString(),
        reference: payload['reference']?.toString(),
        notes: payload['notes']?.toString(),
        syncState: SyncState.values.firstWhere(
          (state) => state.name == (row['sync_state']?.toString() ?? payload['syncState']?.toString()),
          orElse: () => SyncState.pending,
        ),
        idempotencyKey: payload['idempotencyKey']?.toString() ?? '',
        createdAt: DateTime.tryParse(payload['createdAt']?.toString() ?? '') ?? DateTime.now().toUtc(),
      ));
    }

    records.sort((left, right) => right.operationDate.compareTo(left.operationDate));
    return records;
  }

  Future<int> pushPendingPayments({
    required String baseUrl,
    String authToken = '',
    required String userName,
    http.Client? client,
  }) async {
    final pending = await _store.getPendingOperations();
    final clientToUse = client ?? http.Client();
    var pushed = 0;

    for (final operation in pending) {
      if (operation.entityType != 'customer_payment') continue;

      await _store.updateOutboxOperationState(operation.operationId, SyncState.syncing);
      final payload = jsonDecode(operation.payload);
      if (payload is! Map<String, dynamic>) {
        await _store.updateOutboxOperationState(operation.operationId, SyncState.failed, lastError: 'Invalid local payload');
        continue;
      }

      final response = await clientToUse.post(
        Uri.parse('$baseUrl/api/customers/${operation.entityId}/payments'),
        headers: {
          'Content-Type': 'application/json',
          if (authToken.isNotEmpty)
            'Authorization': 'Bearer $authToken'
          else
            'X-User-Name': userName,
          'Idempotency-Key': operation.idempotencyKey,
        },
        body: jsonEncode(<String, dynamic>{
          'OperationDate': _operationDateContract(payload['operationDate']?.toString()),
          'Amount': payload['amount'],
          'PaymentMethod': payload['paymentMethod'],
          'Reference': payload['reference'],
          'Notes': payload['notes'],
          'IdempotencyKey': operation.idempotencyKey,
        }),
      ).timeout(const Duration(seconds: 8));

      if (response.statusCode >= 200 && response.statusCode < 300) {
        final decoded = jsonDecode(response.body);
        final result = decoded is Map<String, dynamic> ? decoded : null;
        final paymentValue = result?['payment'] ?? result?['Payment'];
        final payment = paymentValue is Map
            ? paymentValue.cast<String, dynamic>()
            : null;
        final paymentId = customerPaymentIdFromResponse(result);
        if (paymentId == null) {
          await _store.updateOutboxOperationState(
            operation.operationId,
            SyncState.failed,
            lastError: 'Backend response omitted the official payment ID',
          );
          continue;
        }

        final responseCurrency = (payment?['Currency'] ?? payment?['currency'])?.toString().trim() ?? '';
        final currency = responseCurrency.isNotEmpty
            ? responseCurrency
            : payload['currency']?.toString().trim() ?? '';

        final originalPaymentId = payload['paymentId']?.toString() ?? operation.operationId;
        await _store.saveLocalEntity(
          'customer_payment',
          operation.entityId,
          {
            ...payload,
            'paymentId': paymentId,
            'currency': currency,
            'syncState': 'synced',
          },
          id: originalPaymentId,
          updatedAt: DateTime.now().toUtc(),
          syncState: SyncState.synced,
        );
        await _store.updateOutboxOperationState(operation.operationId, SyncState.synced);
        pushed += 1;
      } else if (response.statusCode == 409) {
        await _store.updateOutboxOperationState(operation.operationId, SyncState.conflict, lastError: response.body);
      } else {
        await _store.updateOutboxOperationState(operation.operationId, SyncState.failed, lastError: response.body);
      }
    }

    return pushed;
  }

  Future<void> close() async {
    await _store.close();
  }

  static String _operationDateContract(String? value) {
    final date = DateTime.tryParse(value ?? '');
    if (date == null) return value ?? '';
    return '${date.year.toString().padLeft(4, '0')}-${date.month.toString().padLeft(2, '0')}-${date.day.toString().padLeft(2, '0')}';
  }

  static String _newGuid() {
    final random = Random.secure();
    final values = List<int>.generate(16, (_) => random.nextInt(256));
    values[6] = (values[6] & 0x0F) | 0x40;
    values[8] = (values[8] & 0x3F) | 0x80;
    final hex = values
        .map((value) => value.toRadixString(16).padLeft(2, '0'))
        .join();
    return '${hex.substring(0, 8)}-${hex.substring(8, 12)}-${hex.substring(12, 16)}-${hex.substring(16, 20)}-${hex.substring(20)}';
  }
}
