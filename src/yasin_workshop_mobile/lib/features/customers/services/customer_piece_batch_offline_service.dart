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
                pieceId: (piece['pieceId'] ?? piece['id'] ?? piece['Id'])?.toString().trim().isNotEmpty == true
                  ? (piece['pieceId'] ?? piece['id'] ?? piece['Id']).toString().trim()
                  : _newGuid(),
              batchId: batchId,
              customerId: customerId,
              operationDate: operationDateUtc,
              pieceName: piece['pieceName']?.toString().trim() ?? '',
              pageNumber: piece['pageNumber']?.toString().trim() ?? '',
              appliedUnitPrice: appliedUnitPrice,
              currency: currency,
              status: 'Posted',
              isDelivered: piece['isDelivered'] == true || piece['IsDelivered'] == true,
              deliveredAt: DateTime.tryParse(piece['deliveredAt']?.toString() ?? piece['DeliveredAt']?.toString() ?? ''),
              deliveredBy: piece['deliveredBy']?.toString() ?? piece['DeliveredBy']?.toString(),
                deliverySyncState: piece['deliverySyncState'] == SyncState.pending.name
                  ? SyncState.pending
                  : SyncState.synced,
              deliveryIdempotencyKey: piece['deliveryIdempotencyKey']?.toString() ?? piece['DeliveryIdempotencyKey']?.toString(),
              createdAt: DateTime.tryParse(piece['createdAt']?.toString() ?? piece['CreatedAt']?.toString() ?? '') ?? now,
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

  Future<List<LocalCustomerPieceRecord>> getLocalPieces(String customerId) async {
    final batches = await _store.getLocalCustomerPieceBatches(customerId);
    return batches
        .expand((batch) => batch.pieces)
        .toList(growable: false);
  }

  Future<String?> getPieceVersion(String pieceId) =>
      _store.readAppSetting('customer_piece_version:$pieceId');

  Future<void> cachePieceVersions(List<Map<String, dynamic>> pieces) async {
    for (final piece in pieces) {
      final id = (piece['Id'] ?? piece['id'])?.toString();
      final version = (piece['Version'] ?? piece['version'])?.toString();
      if (id != null && id.isNotEmpty && version != null && version.isNotEmpty) {
        await _store.saveAppSetting('customer_piece_version:$id', version);
      }
    }
  }

  Future<void> queuePieceCorrection({
    required String customerId,
    required String pieceId,
    required String originalPieceName,
    required String originalPageNumber,
    required String expectedVersion,
    required String pieceName,
    required String pageNumber,
    required String reason,
    required String userName,
  }) async {
    final pending = await _store.getPendingOperations();
    for (final operation in pending) {
      if (operation.entityType != 'customer_piece_correction' ||
          operation.entityId != customerId) {
        continue;
      }
      final payload = jsonDecode(operation.payload) as Map<String, dynamic>;
      if (payload['pieceId'] == pieceId) {
        throw StateError('يوجد تصحيح لهذه القطعة بانتظار المزامنة.');
      }
    }
    final operationId = _newGuid();
    await _store.saveOutboxOperation(SyncOutboxOperation(
      operationId: operationId,
      entityType: 'customer_piece_correction',
      entityId: customerId,
      operationType: SyncOperationType.update,
      payload: jsonEncode({
        'pieceId': pieceId,
        'originalPieceName': originalPieceName,
        'originalPageNumber': originalPageNumber,
        'expectedVersion': expectedVersion,
        'pieceName': pieceName,
        'pageNumber': pageNumber,
        'reason': reason,
        'userName': userName,
      }),
      createdAt: DateTime.now().toUtc(),
      attemptCount: 0,
      syncState: SyncState.pending,
      idempotencyKey: operationId,
    ));
  }

  Future<int> pushPendingPieceCorrections({
    required String customerId,
    required String baseUrl,
    required String authToken,
    required String userName,
    required http.Client client,
  }) async {
    final pending = await _store.getPendingOperations();
    var pushed = 0;
    for (final operation in pending) {
      if (operation.entityType != 'customer_piece_correction' ||
          operation.entityId != customerId) {
        continue;
      }
      final payload = jsonDecode(operation.payload) as Map<String, dynamic>;
      if (payload['userName'] != userName) continue;
      final response = await client.patch(
        Uri.parse('$baseUrl/api/customers/$customerId/pieces/${payload['pieceId']}'),
        headers: {
          'Content-Type': 'application/json',
          if (authToken.isNotEmpty)
            'Authorization': 'Bearer $authToken'
          else
            'X-User-Name': userName,
        },
        body: jsonEncode({
          'originalPieceName': payload['originalPieceName'],
          'originalPageNumber': payload['originalPageNumber'],
          'expectedVersion': payload['expectedVersion'],
          'pieceName': payload['pieceName'],
          'pageNumber': payload['pageNumber'],
          'reason': payload['reason'],
          'idempotencyKey': operation.idempotencyKey,
        }),
      ).timeout(const Duration(seconds: 8));
      if (response.statusCode >= 200 && response.statusCode < 300) {
        final decoded = jsonDecode(response.body);
        if (decoded is! Map<String, dynamic>) {
          throw const FormatException('استجابة تصحيح القطعة غير صالحة.');
        }
        final resultPiece = decoded['piece'] ?? decoded['Piece'];
        final version = (decoded['version'] ?? decoded['Version'])?.toString();
        if (resultPiece is! Map<String, dynamic>) {
          throw const FormatException('استجابة تصحيح القطعة غير صالحة.');
        }
        final resultId = (resultPiece['id'] ?? resultPiece['Id'])?.toString();
        final resultName = (resultPiece['pieceName'] ?? resultPiece['PieceName'])?.toString();
        final resultPage = (resultPiece['pageNumber'] ?? resultPiece['PageNumber'])?.toString();
        if (resultId != payload['pieceId'] || resultName == null || resultPage == null || version == null || version.isEmpty) {
          throw const FormatException('استجابة تصحيح القطعة غير صالحة.');
        }
        await _store.updateLocalCustomerPieceDetails(
          resultId!, pieceName: resultName, pageNumber: resultPage,
        );
        await _store.saveAppSetting('customer_piece_version:$resultId', version);
        await _store.updateOutboxOperationState(operation.operationId, SyncState.synced);
        pushed++;
      } else if (response.statusCode == 409) {
        await _store.updateOutboxOperationState(operation.operationId, SyncState.conflict, lastError: response.body);
        throw StateError('تعارض التصحيح مع بيانات أحدث. حدّث القطع وأعد المحاولة.');
      } else if (response.statusCode >= 400 && response.statusCode < 500) {
        await _store.updateOutboxOperationState(operation.operationId, SyncState.failed, lastError: response.body);
        throw StateError('رُفض التصحيح. تحقق من الصلاحية والبيانات.');
      } else {
        throw StateError('تعذر اعتماد التصحيح؛ سيبقى بانتظار المزامنة.');
      }
    }
    return pushed;
  }

  Future<List<LocalCustomerPieceRecord>> markPiecesDeliveredOffline({
    required List<String> pieceIds,
    required String customerId,
    required String idempotencyKey,
    String? deliveredBy,
  }) async {
    final batches = await _store.getLocalCustomerPieceBatches(customerId);
    final targetIds = pieceIds.toSet();
    final now = DateTime.now().toUtc();
    final updated = <LocalCustomerPieceRecord>[];

    for (final batch in batches) {
      for (final piece in batch.pieces) {
        if (!targetIds.contains(piece.pieceId) || piece.isDelivered) continue;

        await _store.updateLocalCustomerPieceDelivery(
          piece.pieceId,
          isDelivered: true,
          deliveredAt: now,
          deliveredBy: deliveredBy ?? 'offline',
          idempotencyKey: '$idempotencyKey-piece-${piece.pieceId}',
          syncState: SyncState.pending,
        );
        updated.add(LocalCustomerPieceRecord(
          pieceId: piece.pieceId,
          batchId: piece.batchId,
          customerId: piece.customerId,
          operationDate: piece.operationDate,
          pieceName: piece.pieceName,
          pageNumber: piece.pageNumber,
          appliedUnitPrice: piece.appliedUnitPrice,
          currency: piece.currency,
          status: piece.status,
          isDelivered: true,
          deliveredAt: now,
          deliveredBy: deliveredBy ?? 'offline',
          deliverySyncState: SyncState.pending,
          deliveryIdempotencyKey: idempotencyKey,
          createdAt: piece.createdAt,
        ));
      }
    }

    if (updated.isEmpty) return updated;

    await _store.saveOutboxOperation(SyncOutboxOperation(
      operationId: idempotencyKey,
      entityType: 'customer_piece_delivery_bulk',
      entityId: customerId,
      operationType: SyncOperationType.update,
      payload: jsonEncode(<String, dynamic>{
        'pieceIds': pieceIds,
        'customerId': customerId,
        'deliveredAt': now.toIso8601String(),
      }),
      createdAt: now,
      attemptCount: 0,
      syncState: SyncState.pending,
      idempotencyKey: idempotencyKey,
    ));

    return updated;
  }

  Future<LocalCustomerPieceRecord> markPieceDeliveredOffline({
    required String pieceId,
    required String customerId,
    String? deliveredBy,
  }) async {
    final batches = await _store.getLocalCustomerPieceBatches(customerId);
    LocalCustomerPieceRecord? target;
    for (final batch in batches) {
      for (final piece in batch.pieces) {
        if (piece.pieceId == pieceId) {
          target = piece;
          break;
        }
      }
      if (target != null) break;
    }
    if (target == null) {
      throw const FormatException('The local piece was not found for this customer.');
    }
    if (target.isDelivered) return target;

    final now = DateTime.now().toUtc();
    final idempotencyKey = 'customer-piece-delivery-$customerId-$pieceId';
    await _store.updateLocalCustomerPieceDelivery(
      pieceId,
      isDelivered: true,
      deliveredAt: now,
      deliveredBy: deliveredBy ?? 'offline',
      idempotencyKey: idempotencyKey,
      syncState: SyncState.pending,
    );
    await _store.saveOutboxOperation(SyncOutboxOperation(
      operationId: idempotencyKey,
      entityType: 'customer_piece_delivery',
      entityId: customerId,
      operationType: SyncOperationType.update,
      payload: jsonEncode(<String, dynamic>{
        'pieceId': pieceId,
        'customerId': customerId,
        'deliveredAt': now.toIso8601String(),
      }),
      createdAt: now,
      attemptCount: 0,
      syncState: SyncState.pending,
      idempotencyKey: idempotencyKey,
    ));

    return LocalCustomerPieceRecord(
      pieceId: target.pieceId,
      batchId: target.batchId,
      customerId: target.customerId,
      operationDate: target.operationDate,
      pieceName: target.pieceName,
      pageNumber: target.pageNumber,
      appliedUnitPrice: target.appliedUnitPrice,
      currency: target.currency,
      status: target.status,
      isDelivered: true,
      deliveredAt: now,
      deliveredBy: deliveredBy ?? 'offline',
      deliverySyncState: SyncState.pending,
      deliveryIdempotencyKey: idempotencyKey,
      createdAt: target.createdAt,
    );
  }

  Future<void> markPieceDeliveredSynced({
    required String pieceId,
    required String idempotencyKey,
    required DateTime deliveredAt,
    String? deliveredBy,
  }) async {
    await _store.updateLocalCustomerPieceDelivery(
      pieceId,
      isDelivered: true,
      deliveredAt: deliveredAt,
      deliveredBy: deliveredBy,
      idempotencyKey: idempotencyKey,
      syncState: SyncState.synced,
    );
  }

  Future<void> markPiecesDeliveredSynced({
    required List<String> pieceIds,
    required String idempotencyKey,
    required DateTime deliveredAt,
    String? deliveredBy,
  }) async {
    for (final pieceId in pieceIds) {
      await _store.updateLocalCustomerPieceDelivery(
        pieceId,
        isDelivered: true,
        deliveredAt: deliveredAt,
        deliveredBy: deliveredBy,
        idempotencyKey: '$idempotencyKey-piece-$pieceId',
        syncState: SyncState.synced,
      );
    }
  }

  Future<int> pushPendingPieceDeliveries({
    required String baseUrl,
    String authToken = '',
    required String userName,
    http.Client? client,
  }) async {
    final pending = await _store.getPendingOperations();
    final clientToUse = client ?? http.Client();
    var pushed = 0;

    for (final operation in pending) {
      if (operation.entityType == 'customer_piece_delivery_bulk') {
        final payload = jsonDecode(operation.payload);
        if (payload is! Map<String, dynamic>) continue;
        final pieceIds = (payload['pieceIds'] as List<dynamic>? ?? const <dynamic>[])
            .map((value) => value.toString())
            .where((value) => value.isNotEmpty)
            .toList(growable: false);
        if (pieceIds.isEmpty) continue;

        await _store.updateOutboxOperationState(operation.operationId, SyncState.syncing);
        final response = await clientToUse
            .post(
              Uri.parse('$baseUrl/api/customers/${operation.entityId}/pieces/deliver'),
              headers: {
                'Content-Type': 'application/json',
                if (authToken.isNotEmpty)
                  'Authorization': 'Bearer $authToken'
                else
                  'X-User-Name': userName,
                'Idempotency-Key': operation.idempotencyKey,
              },
              body: jsonEncode(<String, dynamic>{
                'PieceIds': pieceIds,
                'IdempotencyKey': operation.idempotencyKey,
              }),
            )
            .timeout(const Duration(seconds: 8));

        if (response.statusCode >= 200 && response.statusCode < 300) {
          final deliveredAt = DateTime.tryParse(payload['deliveredAt']?.toString() ?? '') ?? DateTime.now().toUtc();
          await markPiecesDeliveredSynced(
            pieceIds: pieceIds,
            idempotencyKey: operation.idempotencyKey,
            deliveredAt: deliveredAt,
            deliveredBy: userName,
          );
          await _store.updateOutboxOperationState(operation.operationId, SyncState.synced);
          pushed += 1;
        } else if (response.statusCode == 409) {
          await _store.updateOutboxOperationState(operation.operationId, SyncState.conflict, lastError: response.body);
        } else {
          await _store.updateOutboxOperationState(operation.operationId, SyncState.failed, lastError: response.body);
        }
        continue;
      }

      if (operation.entityType != 'customer_piece_delivery') continue;
      final payload = jsonDecode(operation.payload);
      if (payload is! Map<String, dynamic>) continue;
      final pieceId = payload['pieceId']?.toString() ?? '';
      if (pieceId.isEmpty) continue;

      await _store.updateOutboxOperationState(operation.operationId, SyncState.syncing);
      final response = await clientToUse
          .post(
            Uri.parse('$baseUrl/api/customers/${operation.entityId}/pieces/$pieceId/deliver'),
            headers: {
              'Content-Type': 'application/json',
              if (authToken.isNotEmpty)
                'Authorization': 'Bearer $authToken'
              else
                'X-User-Name': userName,
              'Idempotency-Key': operation.idempotencyKey,
            },
            body: jsonEncode(<String, dynamic>{
              'IdempotencyKey': operation.idempotencyKey,
            }),
          )
          .timeout(const Duration(seconds: 8));

      if (response.statusCode >= 200 && response.statusCode < 300) {
        var deliveredAt = DateTime.tryParse(payload['deliveredAt']?.toString() ?? '') ?? DateTime.now().toUtc();
        String? deliveredBy;
        try {
          final decoded = jsonDecode(response.body);
          if (decoded is Map<String, dynamic>) {
            final piece = decoded['Piece'] is Map<String, dynamic>
                ? decoded['Piece'] as Map<String, dynamic>
                : null;
            if (piece != null) {
              deliveredAt = DateTime.tryParse(piece['DeliveredAt']?.toString() ?? '') ?? deliveredAt;
              deliveredBy = piece['DeliveredBy']?.toString();
            }
          }
        } catch (_) {}
        await markPieceDeliveredSynced(
          pieceId: pieceId,
          idempotencyKey: operation.idempotencyKey,
          deliveredAt: deliveredAt,
          deliveredBy: deliveredBy,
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

  Future<int> pushPendingPieceBatches({
    required String baseUrl,
    String authToken = '',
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
          if (authToken.isNotEmpty)
            'Authorization': 'Bearer $authToken'
          else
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
    String authToken = '',
    required String userName,
    http.Client? client,
  }) async {
    final clientToUse = client ?? http.Client();
    final fromVersion = await _store.readAppSetting('customer_piece_batch_pull_version') ?? '';
    final uri = Uri.parse('$baseUrl/api/customer-sync/pull').replace(
      queryParameters: fromVersion.isEmpty ? null : <String, String>{'fromVersion': fromVersion},
    );
    final response = await clientToUse.get(
      uri,
      headers: authToken.isNotEmpty
          ? {'Authorization': 'Bearer $authToken'}
          : {'X-User-Name': userName},
    );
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
      final currency = payload['currency']?.toString() ?? '';
      final notes = payload['notes']?.toString();
      final idempotencyKey = payload['idempotencyKey']?.toString() ?? 'pulled-$batchId';

      final piecesPayload = payload['pieces'];
      final pieces = piecesPayload is List
          ? piecesPayload.whereType<Map<String, dynamic>>().toList(growable: false)
          : const <Map<String, dynamic>>[];

      final localBatches = await getLocalPieceBatches(customerId);
      final pendingDeliveries = <String, LocalCustomerPieceRecord>{
        for (final batch in localBatches)
          for (final piece in batch.pieces)
            if (piece.deliverySyncState == SyncState.pending ||
                piece.deliverySyncState == SyncState.syncing)
              piece.pieceId: piece,
      };
      final mergedPieces = pieces.map((piece) {
        final id = (piece['id'] ?? piece['Id'] ?? piece['pieceId'])?.toString();
        final pending = pendingDeliveries[id];
        if (pending == null) return piece;
        return <String, dynamic>{
          ...piece,
          'isDelivered': pending.isDelivered,
          'deliveredAt': pending.deliveredAt?.toIso8601String(),
          'deliveredBy': pending.deliveredBy,
          'deliverySyncState': SyncState.pending.name,
          'deliveryIdempotencyKey': pending.deliveryIdempotencyKey,
        };
      }).toList(growable: false);

      await savePieceBatchSynced(
        batchId: batchId,
        customerId: customerId,
        idempotencyKey: idempotencyKey,
        operationDate: operationDate,
        appliedUnitPrice: appliedUnitPrice,
        currency: currency,
        pieces: mergedPieces,
        monthlyPriceId: payload['monthlyPriceId']?.toString(),
        notes: notes,
        createdBy: 'server',
      );
      final version = item['version']?.toString();
      if (version != null && version.isNotEmpty) {
        await cachePieceVersions(pieces.map((piece) => {
          ...piece,
          'version': version.endsWith('Z') ? version.substring(0, version.length - 1) : version,
        }).toList(growable: false));
      }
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
