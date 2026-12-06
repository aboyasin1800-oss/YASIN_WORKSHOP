import 'dart:convert';
import 'dart:math';

import 'package:http/http.dart' as http;

import '../../../core/offline/local_sync_store.dart';
import '../../../core/offline/sync_models.dart';

class CustomerPieceBatchOfflineService {
  CustomerPieceBatchOfflineService({String? databasePath, LocalSqliteStore? store})
      : _store = store ??
            LocalSqliteStore(databasePath: databasePath ?? 'yasin_workshop_customer_local.db');

  final LocalSqliteStore _store;

  Future<void> clear() async {
    await _store.deleteAll();
  }

  Future<LocalCustomerPieceBatchRecord> savePieceBatchOffline({
    required String customerId,
    required DateTime operationDate,
    required double appliedUnitPrice,
    required String currency,
    required List<Map<String, dynamic>> pieces,
    String? monthlyPriceId,
    String? notes,
  }) async {
    final normalizedPieces = pieces
        .map((piece) => <String, dynamic>{
              'pieceId': piece['pieceId']?.toString().trim().isNotEmpty == true
                  ? piece['pieceId'].toString().trim()
                  : _newGuid(),
              'pieceName': piece['pieceName']?.toString().trim() ?? '',
              'pageNumber': piece['pageNumber']?.toString().trim() ?? '',
            })
        .where((piece) =>
            piece['pieceName'].toString().isNotEmpty &&
            piece['pageNumber'].toString().isNotEmpty)
        .toList(growable: false);

    if (normalizedPieces.isEmpty) {
      throw const FormatException('At least one complete piece is required.');
    }

    final now = DateTime.now().toUtc();
    final operationDateUtc = DateTime.utc(
      operationDate.year,
      operationDate.month,
      operationDate.day,
    );
    final batchId = _newGuid();
    final idempotencyKey = 'customer-piece-batch-$customerId-$batchId';
    final totalAmount = appliedUnitPrice * normalizedPieces.length;

    final batch = LocalCustomerPieceBatchRecord(
      batchId: batchId,
      customerId: customerId,
      operationDate: operationDateUtc,
      year: operationDateUtc.year,
      month: operationDateUtc.month,
      monthlyPriceId: monthlyPriceId,
      appliedUnitPrice: appliedUnitPrice,
      currency: currency,
      pieceCount: normalizedPieces.length,
      totalAmount: totalAmount,
      syncState: SyncState.pending,
      idempotencyKey: idempotencyKey,
      notes: notes,
      createdAt: now,
      updatedAt: now,
      createdBy: 'offline',
      pieces: normalizedPieces
          .map((piece) => LocalCustomerPieceRecord(
                pieceId: piece['pieceId'].toString(),
                batchId: batchId,
                customerId: customerId,
                operationDate: operationDateUtc,
                pieceName: piece['pieceName'].toString(),
                pageNumber: piece['pageNumber'].toString(),
                appliedUnitPrice: appliedUnitPrice,
                currency: currency,
                status: 'Posted',
                createdAt: now,
              ))
          .toList(growable: false),
    );

    await _store.saveLocalCustomerPieceBatch(batch);
    await _store.saveLocalCustomerPieces(batchId, batch.pieces);
    await _store.saveOutboxOperation(SyncOutboxOperation(
      operationId: batchId,
      entityType: 'customer_piece_batch',
      entityId: customerId,
      operationType: SyncOperationType.create,
      payload: jsonEncode(<String, dynamic>{
        'batchId': batchId,
        'customerId': customerId,
        'operationDate': operationDateUtc.toIso8601String(),
        'notes': notes,
        'pieces': normalizedPieces,
      }),
      createdAt: now,
      attemptCount: 0,
      syncState: SyncState.pending,
      idempotencyKey: idempotencyKey,
    ));

    return batch;
  }

  Future<LocalCustomerPieceBatchRecord> savePieceBatchSynced({
    required String batchId,
    required String customerId,
    required String idempotencyKey,
    required DateTime operationDate,
    required double appliedUnitPrice,
    required String currency,
    required List<Map<String, dynamic>> pieces,
    String? monthlyPriceId,
    String? notes,
    String? createdBy,
  }) async {
    final now = DateTime.now().toUtc();
    final operationDateUtc = DateTime.utc(
      operationDate.year,
      operationDate.month,
      operationDate.day,
    );
    final normalizedPieces = pieces
        .map((piece) => LocalCustomerPieceRecord(
              pieceId: piece['pieceId']?.toString().trim().isNotEmpty == true
                  ? piece['pieceId'].toString().trim()
                  : _newGuid(),
              batchId: batchId,
              customerId: customerId,
              operationDate: operationDateUtc,
              pieceName: piece['pieceName']?.toString().trim() ?? '',
              pageNumber: piece['pageNumber']?.toString().trim() ?? '',
              appliedUnitPrice: appliedUnitPrice,
              currency: currency,
              status: 'Posted',
              createdAt: now,
            ))
        .where((piece) =>
            piece.pieceName.isNotEmpty && piece.pageNumber.isNotEmpty)
        .toList(growable: false);

    final batch = LocalCustomerPieceBatchRecord(
      batchId: batchId,
      customerId: customerId,
      operationDate: operationDateUtc,
      year: operationDateUtc.year,
      month: operationDateUtc.month,
      monthlyPriceId: monthlyPriceId,
      appliedUnitPrice: appliedUnitPrice,
      currency: currency,
      pieceCount: normalizedPieces.length,
      totalAmount: appliedUnitPrice * normalizedPieces.length,
      syncState: SyncState.synced,
      idempotencyKey: idempotencyKey,
      notes: notes,
      createdAt: now,
      updatedAt: now,
      createdBy: createdBy ?? 'online',
      pieces: normalizedPieces,
    );

    await _store.saveLocalCustomerPieceBatch(batch);
    await _store.saveLocalCustomerPieces(batchId, normalizedPieces);
    return batch;
  }

  Future<List<LocalCustomerPieceBatchRecord>> getLocalPieceBatches(String customerId) {
    return _store.getLocalCustomerPieceBatches(customerId);
  }

  Future<int> pushPendingPieceBatches({
    required String baseUrl,
    required String userName,
    http.Client? client,
  }) async {
    final clientToUse = client ?? http.Client();
    final pending = await _store.getLocalCustomerPieceBatches();
    var pushed = 0;

    for (final batch in pending) {
      if (batch.syncState != SyncState.pending) {
        continue;
      }

      await _store.updateLocalCustomerPieceBatchState(batch.batchId, SyncState.syncing);
      final response = await clientToUse.post(
        Uri.parse('$baseUrl/api/customer-sync/push'),
        headers: {
          'Content-Type': 'application/json',
          'X-User-Name': userName,
        },
        body: jsonEncode(<String, dynamic>{
          'operationId': batch.batchId,
          'clientId': batch.batchId,
          'entityType': 'customer_piece_batch',
          'entityId': batch.customerId,
          'operationType': 'create',
          'payload': jsonEncode(<String, dynamic>{
            'batchId': batch.batchId,
            'customerId': batch.customerId,
            'operationDate': batch.operationDate.toIso8601String(),
            'notes': batch.notes,
            'pieces': batch.pieces
                .map((piece) => <String, dynamic>{
                      'pieceId': piece.pieceId,
                      'pieceName': piece.pieceName,
                      'pageNumber': piece.pageNumber,
                    })
                .toList(growable: false),
          }),
          'baseVersion': '',
          'idempotencyKey': batch.idempotencyKey,
        }),
      );

      if (response.statusCode >= 200 && response.statusCode < 300) {
        await _store.updateLocalCustomerPieceBatchState(batch.batchId, SyncState.synced);
        await _store.updateOutboxOperationState(batch.batchId, SyncState.synced);
        pushed += 1;
      } else if (response.statusCode == 409) {
        await _store.updateLocalCustomerPieceBatchState(batch.batchId, SyncState.conflict, lastError: response.body);
        await _store.updateOutboxOperationState(batch.batchId, SyncState.conflict, lastError: response.body);
      } else {
        await _store.updateLocalCustomerPieceBatchState(batch.batchId, SyncState.failed, lastError: response.body);
        await _store.updateOutboxOperationState(batch.batchId, SyncState.failed, lastError: response.body);
      }
    }

    return pushed;
  }

  Future<int> pullPieceBatches({
    required String baseUrl,
    required String userName,
    http.Client? client,
  }) async {
    final clientToUse = client ?? http.Client();
    final fromVersion = await _store.readAppSetting('customer_piece_batch_pull_version') ?? '';
    final uri = Uri.parse('$baseUrl/api/customer-sync/pull').replace(
      queryParameters: fromVersion.isEmpty ? null : <String, String>{'fromVersion': fromVersion},
    );
    final response = await clientToUse.get(uri, headers: {'X-User-Name': userName});
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(response.body);
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const FormatException('Piece batch pull payload is invalid.');
    }

    final items = decoded['items'];
    if (items is! List) {
      return 0;
    }

    var pulled = 0;
    for (final item in items.whereType<Map<String, dynamic>>()) {
      if (item['entityType']?.toString() != 'customer_piece_batch') {
        continue;
      }

      final payloadText = item['payload']?.toString() ?? '{}';
      final payload = jsonDecode(payloadText);
      if (payload is! Map<String, dynamic>) {
        continue;
      }

      final customerId = payload['customerId']?.toString() ?? '';
      final batchId = payload['id']?.toString() ?? item['entityId']?.toString() ?? '';
      final operationDate = DateTime.tryParse(payload['operationDate']?.toString() ?? '') ?? DateTime.now().toUtc();
      final appliedUnitPrice = (payload['appliedUnitPrice'] as num?)?.toDouble() ?? 0;
      final currency = payload['currency']?.toString() ?? 'SAR';
      final notes = payload['notes']?.toString();
      final idempotencyKey = payload['idempotencyKey']?.toString() ?? 'pulled-$batchId';

      final piecesPayload = payload['pieces'];
      final pieces = piecesPayload is List
          ? piecesPayload.whereType<Map<String, dynamic>>().toList(growable: false)
          : const <Map<String, dynamic>>[];

      await savePieceBatchSynced(
        batchId: batchId,
        customerId: customerId,
        idempotencyKey: idempotencyKey,
        operationDate: operationDate,
        appliedUnitPrice: appliedUnitPrice,
        currency: currency,
        pieces: pieces,
        monthlyPriceId: payload['monthlyPriceId']?.toString(),
        notes: notes,
        createdBy: 'server',
      );
      pulled += 1;
    }

    final nextVersion = decoded['nextVersion']?.toString();
    if (nextVersion != null && nextVersion.isNotEmpty) {
      await _store.saveAppSetting('customer_piece_batch_pull_version', nextVersion);
    }

    return pulled;
  }

  Future<void> close() async {
    await _store.close();
  }

  static String _newGuid() {
    final random = Random.secure();
    final values = List<int>.generate(16, (_) => random.nextInt(256));
    values[6] = (values[6] & 0x0F) | 0x40;
    values[8] = (values[8] & 0x3F) | 0x80;
    final hex = values.map((value) => value.toString()).map((value) => int.parse(value).toRadixString(16).padLeft(2, '0')).join();
    return '${hex.substring(0, 8)}-${hex.substring(8, 12)}-${hex.substring(12, 16)}-${hex.substring(16, 20)}-${hex.substring(20)}';
  }
}
