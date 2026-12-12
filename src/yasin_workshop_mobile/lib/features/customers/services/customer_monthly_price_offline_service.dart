import 'dart:convert';

import 'package:http/http.dart' as http;

import '../../../core/offline/local_sync_store.dart';
import '../../../core/offline/sync_models.dart';

class CustomerMonthlyPriceOfflineService {
  CustomerMonthlyPriceOfflineService({String? databasePath, LocalSqliteStore? store})
      : _store = store ?? LocalSqliteStore(databasePath: databasePath ?? 'customer_monthly_price_local.db');

  final LocalSqliteStore _store;

  Future<void> clear() async {
    await _store.deleteAll();
  }

  Future<CustomerMonthlyPriceRecord> saveCustomerMonthlyPriceOffline({
    required String customerId,
    required int year,
    required int month,
    required double monthlyRate,
    String currency = '',
  }) async {
    final now = DateTime.now().toUtc();
    final key = 'customer-monthly-price-$customerId-$year-$month';
    final existing = await _store.getLocalCustomerMonthlyPrices();
    final matching = existing.where((record) =>
        record.customerId == customerId && record.year == year && record.month == month).toList();

    if (matching.isNotEmpty) {
      final existingRecord = matching.first;
      return existingRecord;
    }

    final record = CustomerMonthlyPriceRecord(
      customerId: customerId,
      year: year,
      month: month,
      monthlyRate: monthlyRate,
      currency: currency,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.pending,
      idempotencyKey: key,
      operationId: 'monthly-price-$customerId-$year-$month-${now.microsecondsSinceEpoch}',
    );

    await _store.saveLocalCustomerMonthlyPrice(record);
    await _store.saveOutboxOperation(
      SyncOutboxOperation(
        operationId: record.operationId!,
        entityType: 'customer_monthly_price',
        entityId: customerId,
        operationType: SyncOperationType.create,
        payload: jsonEncode({
          'customerId': customerId,
          'year': year,
          'month': month,
          'monthlyRate': monthlyRate,
          'currency': currency,
          'businessDate': DateTime(year, month, 1).toUtc().toIso8601String(),
        }),
        createdAt: now,
        attemptCount: 0,
        syncState: SyncState.pending,
        idempotencyKey: key,
      ),
    );

    return record;
  }

  Future<List<CustomerMonthlyPriceRecord>> getLocalCustomerMonthlyPrices(String customerId) async {
    final rows = await _store.getLocalCustomerMonthlyPrices();
    return rows.where((record) => record.customerId == customerId).toList(growable: false);
  }

  Future<void> markSynced(String idempotencyKey) async {
    await _store.updateCustomerMonthlyPriceState(idempotencyKey, SyncState.synced);
  }

  Future<List<CustomerMonthlyPriceRecord>> getPendingCustomerMonthlyPrices(String customerId) async {
    final rows = await _store.getLocalCustomerMonthlyPrices();
    return rows
        .where((record) => record.customerId == customerId && record.syncState == SyncState.pending)
        .toList(growable: false);
  }

  Future<int> pushPendingCustomerMonthlyPrices({
    required String baseUrl,
    String authToken = '',
    required String userName,
    http.Client? client,
  }) async {
    final clientToUse = client ?? http.Client();
    int count = 0;
    final pending = await _store.getLocalCustomerMonthlyPrices();

    for (final record in pending) {
      if (record.syncState != SyncState.pending) {
        continue;
      }

      final response = await clientToUse.post(
        Uri.parse('$baseUrl/api/customers/${record.customerId}/monthly-price'),
        headers: {
          'Content-Type': 'application/json',
          if (authToken.isNotEmpty)
            'Authorization': 'Bearer $authToken'
          else
            'X-User-Name': userName,
          'Idempotency-Key': record.idempotencyKey,
        },
        body: jsonEncode(<String, dynamic>{
          'Year': record.year,
          'Month': record.month,
          'MonthlyRate': record.monthlyRate,
          'Currency': record.currency,
        }),
      );

      if (response.statusCode >= 200 && response.statusCode < 300) {
        await _store.updateCustomerMonthlyPriceState(record.idempotencyKey, SyncState.synced);
        count += 1;
      } else {
        await _store.updateCustomerMonthlyPriceState(record.idempotencyKey, SyncState.failed, lastError: response.body);
      }
    }

    return count;
  }

  Future<void> close() async {
    await _store.close();
  }

}
