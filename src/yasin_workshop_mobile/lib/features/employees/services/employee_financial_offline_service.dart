import 'dart:convert';
import 'dart:math';

import 'package:http/http.dart' as http;
import 'package:path_provider/path_provider.dart';

import '../../../core/offline/local_sync_store.dart';
import '../../../core/offline/offline_foundation.dart';
import '../../../core/offline/sync_models.dart';

class EmployeeProductionLocalRecord {
  EmployeeProductionLocalRecord({
    required this.id,
    required this.employeeId,
    required this.operationDate,
    required this.quantity,
    required this.resolvedUnitRate,
    required this.calculatedAmount,
    required this.createdBy,
    this.notes,
    required this.firstSavedAt,
    required this.createdAt,
    required this.updatedAt,
    required this.syncState,
  });

  final String id;
  final String employeeId;
  final DateTime operationDate;
  final double quantity;
  final double resolvedUnitRate;
  final double calculatedAmount;
  final String createdBy;
  final String? notes;
  final DateTime firstSavedAt;
  final DateTime createdAt;
  final DateTime updatedAt;
  final SyncState syncState;

  Map<String, dynamic> toJson() {
    return {
      'id': id,
      'employeeId': employeeId,
      'operationDate': operationDate.toUtc().toIso8601String(),
      'quantity': quantity,
      'resolvedUnitRate': resolvedUnitRate,
      'calculatedAmount': calculatedAmount,
      'createdBy': createdBy,
      'notes': notes,
      'firstSavedAt': firstSavedAt.toUtc().toIso8601String(),
      'createdAt': createdAt.toUtc().toIso8601String(),
      'updatedAt': updatedAt.toUtc().toIso8601String(),
      'syncState': syncState.name,
    };
  }

  factory EmployeeProductionLocalRecord.fromJson(Map<String, dynamic> json) {
    final createdAt = _dateTime(json['createdAt'] ?? json['created_at']) ?? DateTime.now().toUtc();
    final updatedAt = _dateTime(json['updatedAt'] ?? json['updated_at']) ?? createdAt;
    final firstSavedAt = _dateTime(json['firstSavedAt'] ?? json['first_saved_at']) ?? createdAt;
    final operationDate = _dateTime(json['operationDate'] ?? json['operation_date']) ?? createdAt;

    return EmployeeProductionLocalRecord(
      id: (json['id'] ?? '').toString(),
      employeeId: (json['employeeId'] ?? json['employee_id'] ?? '').toString(),
      operationDate: operationDate,
      quantity: _doubleValue(json['quantity']),
      resolvedUnitRate: _doubleValue(json['resolvedUnitRate'] ?? json['resolved_unit_rate']),
      calculatedAmount: _doubleValue(json['calculatedAmount'] ?? json['calculated_amount']),
      createdBy: (json['createdBy'] ?? json['created_by'] ?? 'system').toString(),
      notes: json['notes']?.toString(),
      firstSavedAt: firstSavedAt,
      createdAt: createdAt,
      updatedAt: updatedAt,
      syncState: _syncState(json['syncState'] ?? json['sync_state']),
    );
  }

  static DateTime? _dateTime(Object? value) {
    if (value == null) {
      return null;
    }
    return DateTime.tryParse(value.toString());
  }

  static double _doubleValue(Object? value) {
    if (value is num) {
      return value.toDouble();
    }
    if (value == null) {
      return 0;
    }
    return double.tryParse(value.toString()) ?? 0;
  }

  static SyncState _syncState(Object? value) {
    final name = value?.toString() ?? SyncState.pending.name;
    return SyncState.values.firstWhere(
      (state) => state.name == name,
      orElse: () => SyncState.pending,
    );
  }
}

class EmployeeExpenseLocalRecord {
  EmployeeExpenseLocalRecord({
    required this.id,
    required this.employeeId,
    required this.operationDate,
    required this.amount,
    required this.createdBy,
    this.notes,
    required this.firstSavedAt,
    required this.createdAt,
    required this.updatedAt,
    required this.syncState,
  });

  final String id;
  final String employeeId;
  final DateTime operationDate;
  final double amount;
  final String createdBy;
  final String? notes;
  final DateTime firstSavedAt;
  final DateTime createdAt;
  final DateTime updatedAt;
  final SyncState syncState;

  Map<String, dynamic> toJson() {
    return {
      'id': id,
      'employeeId': employeeId,
      'operationDate': operationDate.toUtc().toIso8601String(),
      'amount': amount,
      'createdBy': createdBy,
      'notes': notes,
      'firstSavedAt': firstSavedAt.toUtc().toIso8601String(),
      'createdAt': createdAt.toUtc().toIso8601String(),
      'updatedAt': updatedAt.toUtc().toIso8601String(),
      'syncState': syncState.name,
    };
  }

  factory EmployeeExpenseLocalRecord.fromJson(Map<String, dynamic> json) {
    final createdAt = _dateTime(json['createdAt'] ?? json['created_at']) ?? DateTime.now().toUtc();
    final updatedAt = _dateTime(json['updatedAt'] ?? json['updated_at']) ?? createdAt;
    final firstSavedAt = _dateTime(json['firstSavedAt'] ?? json['first_saved_at']) ?? createdAt;
    final operationDate = _dateTime(json['operationDate'] ?? json['operation_date']) ?? createdAt;

    return EmployeeExpenseLocalRecord(
      id: (json['id'] ?? '').toString(),
      employeeId: (json['employeeId'] ?? json['employee_id'] ?? '').toString(),
      operationDate: operationDate,
      amount: _doubleValue(json['amount']),
      createdBy: (json['createdBy'] ?? json['created_by'] ?? 'system').toString(),
      notes: json['notes']?.toString(),
      firstSavedAt: firstSavedAt,
      createdAt: createdAt,
      updatedAt: updatedAt,
      syncState: _syncState(json['syncState'] ?? json['sync_state']),
    );
  }

  static DateTime? _dateTime(Object? value) {
    if (value == null) {
      return null;
    }
    return DateTime.tryParse(value.toString());
  }

  static double _doubleValue(Object? value) {
    if (value is num) {
      return value.toDouble();
    }
    if (value == null) {
      return 0;
    }
    return double.tryParse(value.toString()) ?? 0;
  }

  static SyncState _syncState(Object? value) {
    final name = value?.toString() ?? SyncState.pending.name;
    return SyncState.values.firstWhere(
      (state) => state.name == name,
      orElse: () => SyncState.pending,
    );
  }
}

class EmployeeFinancialOfflineService {
  EmployeeFinancialOfflineService({LocalSqliteStore? store, LocalSqliteStore? pendingStore, OfflineFoundation? foundation})
      : _store = store ?? LocalSqliteStore(),
        _pendingStoreOverride = pendingStore ?? store {
    _foundation = foundation ?? OfflineFoundation(store: _store);
  }

  final LocalSqliteStore _store;
  final LocalSqliteStore? _pendingStoreOverride;
  Future<LocalSqliteStore>? _pendingStoreFuture;
  late final OfflineFoundation _foundation;

  Future<LocalSqliteStore> _pendingStore() => _pendingStoreFuture ??= () async {
    if (_pendingStoreOverride != null) return _pendingStoreOverride;
    final directory = await getApplicationSupportDirectory();
    return LocalSqliteStore(databasePath: '${directory.path}/employee_pending_settlements.db');
  }();

  String _productionCacheKey(String userName, String employeeId, int year, int month) =>
      'employee-production-records:${jsonEncode([userName, employeeId, year, month])}';

  Future<void> cacheOfficialProduction(String userName, String employeeId, int year, int month, List<Map<String, dynamic>> entries) =>
      _store.saveAppSetting(_productionCacheKey(userName, employeeId, year, month), jsonEncode(entries));

  Future<List<Map<String, dynamic>>> getCachedOfficialProduction(String userName, String employeeId, int year, int month) async {
    final value = await _store.readAppSetting(_productionCacheKey(userName, employeeId, year, month));
    if (value == null || value.isEmpty) return [];
    final decoded = jsonDecode(value);
    return decoded is List ? decoded.whereType<Map<String, dynamic>>().toList() : [];
  }

  String _accountSummaryKey(String baseUrl, String userName, String employeeId) =>
      'employee-account-summary:${jsonEncode([baseUrl, userName, employeeId])}';

  String _pendingSettlementKey(String baseUrl, String userName, String employeeId) =>
      'employee-pending-settlement:${jsonEncode([baseUrl, userName, employeeId])}';

  Future<Map<String, dynamic>?> getPendingSettlement(String baseUrl, String userName, String employeeId) async {
    final key = _pendingSettlementKey(baseUrl, userName, employeeId);
    final pendingStore = await _pendingStore();
    var value = await pendingStore.readAppSetting(key);
    if (!identical(pendingStore, _store)) {
      final legacy = await _store.readAppSetting(key);
      if (value != null && legacy != null && value != legacy) {
        throw StateError('Conflicting pending settlements');
      }
      if (value == null && legacy != null) {
        await pendingStore.insertAppSettingIfAbsent(key, legacy);
        value = await pendingStore.readAppSetting(key);
        if (value != legacy) throw StateError('Conflicting pending settlements');
      }
    }
    if (value == null) return null;
    final decoded = jsonDecode(value);
    if (decoded is! Map<String, dynamic>) throw const FormatException('Invalid pending settlement');
    return decoded;
  }

  Future<void> savePendingSettlement(String baseUrl, String userName, String employeeId, Map<String, dynamic> request) async {
    if (await getPendingSettlement(baseUrl, userName, employeeId) != null ||
        !await (await _pendingStore()).insertAppSettingIfAbsent(
          _pendingSettlementKey(baseUrl, userName, employeeId), jsonEncode(request),
        )) {
      throw StateError('A pending settlement already exists');
    }
  }

  Future<void> clearPendingSettlement(String baseUrl, String userName, String employeeId, {required String expectedIdempotencyKey}) async {
    final key = _pendingSettlementKey(baseUrl, userName, employeeId);
    final pendingStore = await _pendingStore();
    Future<void> clearMatching(LocalSqliteStore store) async {
      final value = await store.readAppSetting(key);
      if (value == null) return;
      final decoded = jsonDecode(value);
      if (decoded is! Map<String, dynamic> || decoded['idempotencyKey'] != expectedIdempotencyKey) {
        throw StateError('A different pending settlement exists');
      }
      if (!await store.deleteAppSettingIfValue(key, value) && await store.readAppSetting(key) != null) {
        throw StateError('Pending settlement changed while clearing');
      }
    }
    if (!identical(pendingStore, _store)) await clearMatching(_store);
    await clearMatching(pendingStore);
  }

  Future<void> cacheOfficialAccountSummary(String baseUrl, String userName, String employeeId, Map<String, dynamic> summary) =>
      _store.saveAppSetting(_accountSummaryKey(baseUrl, userName, employeeId), jsonEncode({
        'savedAt': DateTime.now().toUtc().toIso8601String(),
        'summary': summary,
      }));

  Future<Map<String, dynamic>?> getCachedOfficialAccountSummary(String baseUrl, String userName, String employeeId) async {
    final value = await _store.readAppSetting(_accountSummaryKey(baseUrl, userName, employeeId));
    if (value == null || value.isEmpty) return null;
    final decoded = jsonDecode(value);
    return decoded is Map<String, dynamic> ? decoded : null;
  }

  Future<void> queueProductionCorrection({
    required String employeeId, required String productionId, required String expectedVersion,
    required int year, required int month, required double quantity, required String userName,
    String? notes, String? reason,
  }) async {
    if (employeeId.isEmpty || productionId.isEmpty || expectedVersion.isEmpty || userName.trim().isEmpty ||
        !quantity.isFinite || quantity < 0 || year < 1900 || month < 1 || month > 12) {
      throw StateError('بيانات تصحيح الإنتاج غير مكتملة.');
    }
    final pending = await _foundation.getPendingOperations(entityType: 'employee-production-correction');
    for (final operation in pending) {
      final payload = jsonDecode(operation.payload) as Map<String, dynamic>;
      if (operation.entityId == employeeId && payload['productionId'] == productionId) {
        throw StateError('يوجد تصحيح لهذا الإنتاج بانتظار المزامنة.');
      }
    }
    final random = Random.secure();
    final key = List.generate(16, (_) => random.nextInt(256).toRadixString(16).padLeft(2, '0')).join();
    await _foundation.enqueueOperation(
      entityType: 'employee-production-correction', entityId: employeeId, operationType: 'update', idempotencyKey: key,
      payload: {
        'productionId': productionId, 'expectedVersion': expectedVersion, 'quantity': quantity,
        'notes': notes, 'reason': reason, 'userName': userName, 'year': year, 'month': month,
      },
    );
  }

  Future<int> pushPendingProductionCorrections({
    String? employeeId, required String baseUrl, required String authToken,
    required String userName, required http.Client client,
  }) async {
    final pending = await _foundation.getPendingOperations(entityType: 'employee-production-correction');
    var pushed = 0;
    for (final operation in pending) {
      if (employeeId != null && operation.entityId != employeeId) continue;
      final operationEmployeeId = operation.entityId;
      final payload = jsonDecode(operation.payload) as Map<String, dynamic>;
      if (payload['userName'] != userName) continue;
      if (authToken.isEmpty) throw StateError('يلزم تسجيل الدخول لمزامنة تصحيح الإنتاج.');
      final response = await client.patch(
        Uri.parse('$baseUrl/api/employees/$operationEmployeeId/production/${payload['productionId']}'),
        headers: {'Content-Type': 'application/json', 'Authorization': 'Bearer $authToken'},
        body: jsonEncode({
          'expectedVersion': payload['expectedVersion'], 'quantity': payload['quantity'],
          'notes': payload['notes'], 'reason': payload['reason'], 'idempotencyKey': operation.idempotencyKey,
        }),
      ).timeout(const Duration(seconds: 8));
      if (response.statusCode >= 200 && response.statusCode < 300) {
        final result = jsonDecode(response.body);
        final id = result is Map<String, dynamic> ? (result['id'] ?? result['Id']) : null;
        final version = result is Map<String, dynamic> ? (result['version'] ?? result['Version']) : null;
        if (result is! Map<String, dynamic> || id != payload['productionId'] || version is! String || version.isEmpty) {
          throw const FormatException('استجابة تصحيح الإنتاج غير صالحة.');
        }
        final entries = await getCachedOfficialProduction(userName, operationEmployeeId, payload['year'] as int, payload['month'] as int);
        for (final entry in entries) {
          if ((entry['id'] ?? entry['Id']) == id) {
            entry.removeWhere((key, _) => {
              'quantity', 'Quantity', 'calculatedAmount', 'CalculatedAmount', 'notes', 'Notes', 'version', 'Version', 'isCorrected', 'IsCorrected',
            }.contains(key));
            entry.addAll(result);
            entry['isCorrected'] = true;
          }
        }
        await cacheOfficialProduction(userName, operationEmployeeId, payload['year'] as int, payload['month'] as int, entries);
        await _foundation.updateOperationState(operation.operationId, SyncState.synced);
        pushed++;
      } else if (response.statusCode == 409) {
        await _foundation.updateOperationState(operation.operationId, SyncState.conflict, lastError: response.body);
        throw StateError('تعذر التصحيح بسبب تعارض أو ارتباط مالي يحتاج مراجعة.');
      } else if (response.statusCode >= 400 && response.statusCode < 500) {
        await _foundation.updateOperationState(operation.operationId, SyncState.failed, lastError: response.body);
        throw StateError('رُفض التصحيح؛ تحقق من الصلاحية والسبب والمهلة.');
      } else {
        throw StateError('تعذر اعتماد التصحيح؛ سيبقى بانتظار المزامنة.');
      }
    }
    return pushed;
  }

  Future<EmployeeProductionLocalRecord> saveProductionOffline({
    required String employeeId,
    required DateTime operationDate,
    required double quantity,
    required double resolvedUnitRate,
    required String createdBy,
    String? notes,
    DateTime? firstSavedAt,
    String? idempotencyKey,
  }) async {
    final now = DateTime.now().toUtc();
    final safeFirstSavedAt = (firstSavedAt ?? now).toUtc();
    final id = idempotencyKey ?? 'employee-production-$employeeId-${now.microsecondsSinceEpoch}';
    final payload = {
      'id': id,
      'employeeId': employeeId,
      'operationDate': operationDate.toUtc().toIso8601String(),
      'quantity': quantity,
      'resolvedUnitRate': resolvedUnitRate,
      'calculatedAmount': quantity * resolvedUnitRate,
      'createdBy': createdBy,
      'notes': notes,
      'firstSavedAt': safeFirstSavedAt.toIso8601String(),
      'createdAt': now.toIso8601String(),
      'updatedAt': now.toIso8601String(),
      'syncState': SyncState.pending.name,
    };

    await _store.saveLocalEntity(
      'employee-production',
      employeeId,
      payload,
      id: id,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.pending,
    );

    await _foundation.enqueueOperation(
      entityType: 'employee-production',
      entityId: id,
      operationType: 'create',
      payload: payload,
      correlationId: 'employee-production-$id',
      idempotencyKey: id,
    );

    return EmployeeProductionLocalRecord(
      id: id,
      employeeId: employeeId,
      operationDate: operationDate.toUtc(),
      quantity: quantity,
      resolvedUnitRate: resolvedUnitRate,
      calculatedAmount: quantity * resolvedUnitRate,
      createdBy: createdBy,
      notes: notes,
      firstSavedAt: safeFirstSavedAt,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.pending,
    );
  }

  Future<EmployeeExpenseLocalRecord> saveExpenseOffline({
    required String employeeId,
    required DateTime operationDate,
    required double amount,
    required String createdBy,
    String? notes,
    DateTime? firstSavedAt,
    String? idempotencyKey,
  }) async {
    final now = DateTime.now().toUtc();
    final safeFirstSavedAt = (firstSavedAt ?? now).toUtc();
    final id = idempotencyKey ?? 'employee-expense-$employeeId-${now.microsecondsSinceEpoch}';
    final payload = {
      'id': id,
      'employeeId': employeeId,
      'operationDate': operationDate.toUtc().toIso8601String(),
      'amount': amount,
      'createdBy': createdBy,
      'notes': notes,
      'firstSavedAt': safeFirstSavedAt.toIso8601String(),
      'createdAt': now.toIso8601String(),
      'updatedAt': now.toIso8601String(),
      'syncState': SyncState.pending.name,
    };

    await _store.saveLocalEntity(
      'employee-expense',
      employeeId,
      payload,
      id: id,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.pending,
    );

    await _foundation.enqueueOperation(
      entityType: 'employee-expense',
      entityId: id,
      operationType: 'create',
      payload: payload,
      correlationId: 'employee-expense-$id',
      idempotencyKey: id,
    );

    return EmployeeExpenseLocalRecord(
      id: id,
      employeeId: employeeId,
      operationDate: operationDate.toUtc(),
      amount: amount,
      createdBy: createdBy,
      notes: notes,
      firstSavedAt: safeFirstSavedAt,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.pending,
    );
  }

  Future<List<EmployeeProductionLocalRecord>> getLocalProduction() async {
    final rows = await _store.getLocalEntities('employee-production');
    return rows
        .map((row) {
          final payload = jsonDecode(row['payload'] as String) as Map<String, dynamic>;
          return EmployeeProductionLocalRecord.fromJson(payload);
        })
        .toList(growable: false);
  }

  Future<List<EmployeeExpenseLocalRecord>> getLocalExpenses() async {
    final rows = await _store.getLocalEntities('employee-expense');
    return rows
        .map((row) {
          final payload = jsonDecode(row['payload'] as String) as Map<String, dynamic>;
          return EmployeeExpenseLocalRecord.fromJson(payload);
        })
        .toList(growable: false);
  }

  Future<List<SyncOutboxOperation>> getPendingProduction() async {
    return _foundation.getPendingOperations(entityType: 'employee-production');
  }

  Future<List<SyncOutboxOperation>> getPendingExpenses() async {
    return _foundation.getPendingOperations(entityType: 'employee-expense');
  }

  Future<void> cacheEffectivePieceRate({
    required String employeeId,
    required int year,
    required int month,
    required double unitRate,
  }) async {
    await _store.saveLocalEntity(
      'employee-piece-rate',
      '$employeeId-$year-${month.toString().padLeft(2, '0')}',
      {
        'employeeId': employeeId,
        'year': year,
        'month': month,
        'unitRate': unitRate,
        'currency': 'YER',
      },
      syncState: SyncState.synced,
    );
  }

  Future<double?> getEffectivePieceRate({
    required String employeeId,
    required int year,
    required int month,
  }) async {
    final rows = await _store.getLocalEntities('employee-piece-rate');
    final exactKey = '$employeeId-$year-${month.toString().padLeft(2, '0')}';
    for (final row in rows) {
      if (row['entity_key']?.toString() == exactKey) {
        final payload = jsonDecode(row['payload']?.toString() ?? '{}');
        if (payload is Map<String, dynamic>) {
          return (payload['unitRate'] as num?)?.toDouble();
        }
      }
    }

    double? latest;
    var latestVersion = 0;
    for (final row in rows) {
      final payload = jsonDecode(row['payload']?.toString() ?? '{}');
      if (payload is! Map<String, dynamic>) continue;
      if (payload['employeeId']?.toString() != employeeId) continue;
      final priceYear = (payload['year'] as num?)?.toInt() ?? 0;
      final priceMonth = (payload['month'] as num?)?.toInt() ?? 0;
      final version = priceYear * 100 + priceMonth;
      final requestedVersion = year * 100 + month;
      if (version <= requestedVersion && version > latestVersion) {
        latestVersion = version;
        latest = (payload['unitRate'] as num?)?.toDouble();
      }
    }
    return latest;
  }

  Future<int> pushPendingProduction({
    required String baseUrl,
    String authToken = '',
    required String userName,
    http.Client? client,
  }) async {
    final clientToUse = client ?? http.Client();
    final pending = await _foundation.getPendingOperations(entityType: 'employee-production');
    var pushed = 0;

    for (final operation in pending) {
      final payload = jsonDecode(operation.payload);
      if (payload is! Map<String, dynamic>) continue;
      await _foundation.updateOperationState(operation.operationId, SyncState.syncing);

      final response = await clientToUse
          .post(
            Uri.parse('$baseUrl/api/employees/${payload['employeeId']}/production'),
            headers: {
              'Content-Type': 'application/json',
              if (authToken.isNotEmpty)
                'Authorization': 'Bearer $authToken'
              else
                'X-User-Name': userName,
              'Idempotency-Key': operation.idempotencyKey,
            },
            body: jsonEncode(<String, dynamic>{
              'EmployeeId': payload['employeeId'],
              'OperationDate': payload['operationDate'],
              'Quantity': payload['quantity'],
              'Notes': payload['notes'],
              'IdempotencyKey': operation.idempotencyKey,
            }),
          )
          .timeout(const Duration(seconds: 8));

      if (response.statusCode >= 200 && response.statusCode < 300) {
        await _store.saveLocalEntity(
          'employee-production',
          payload['employeeId']?.toString() ?? '',
          {...payload, 'syncState': SyncState.synced.name},
          id: payload['id']?.toString(),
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

  Future<int> pushPendingExpenses({
    required String baseUrl,
    String authToken = '',
    required String userName,
    http.Client? client,
  }) async {
    final clientToUse = client ?? http.Client();
    final pending = await _foundation.getPendingOperations(entityType: 'employee-expense');
    var pushed = 0;

    for (final operation in pending) {
      final payload = jsonDecode(operation.payload);
      if (payload is! Map<String, dynamic>) continue;
      await _foundation.updateOperationState(operation.operationId, SyncState.syncing);

      final response = await clientToUse
          .post(
            Uri.parse('$baseUrl/api/employees/${payload['employeeId']}/expenses'),
            headers: {
              'Content-Type': 'application/json',
              if (authToken.isNotEmpty)
                'Authorization': 'Bearer $authToken'
              else
                'X-User-Name': userName,
              'Idempotency-Key': operation.idempotencyKey,
            },
            body: jsonEncode(<String, dynamic>{
              'EmployeeId': payload['employeeId'],
              'OperationDate': payload['operationDate'],
              'Amount': payload['amount'],
              'Notes': payload['notes'],
              'IdempotencyKey': operation.idempotencyKey,
            }),
          )
          .timeout(const Duration(seconds: 8));

      if (response.statusCode >= 200 && response.statusCode < 300) {
        await _store.saveLocalEntity(
          'employee-expense',
          payload['employeeId']?.toString() ?? '',
          {...payload, 'syncState': SyncState.synced.name},
          id: payload['id']?.toString(),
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

  Future<void> clear() async {
    await _store.deleteAll();
  }

  Future<void> close() async {
    if (_pendingStoreFuture != null) {
      final pendingStore = await _pendingStoreFuture!;
      if (!identical(pendingStore, _store)) await pendingStore.close();
    }
    await _store.close();
  }
}
