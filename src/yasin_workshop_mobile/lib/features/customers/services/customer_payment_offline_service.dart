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
