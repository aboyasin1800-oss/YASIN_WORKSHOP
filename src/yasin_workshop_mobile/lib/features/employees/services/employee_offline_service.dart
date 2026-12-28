import 'dart:convert';
import 'dart:math';

import 'package:http/http.dart' as http;

import '../../../core/offline/local_sync_store.dart';
import '../../../core/offline/offline_foundation.dart';
import '../../../core/offline/sync_models.dart';
import '../models/employee.dart';

class EmployeeLocalRecord {
  EmployeeLocalRecord({
    required this.id,
    required this.employeeCode,
    required this.name,
    this.phone,
    this.whatsApp,
    this.email,
    required this.employeeType,
    required this.status,
    required this.isArchived,
    this.startDate,
    this.endDate,
    this.notes,
    required this.createdAt,
    required this.updatedAt,
    required this.syncState,
  });

  final String id;
  final String employeeCode;
  final String name;
  final String? phone;
  final String? whatsApp;
  final String? email;
  final String employeeType;
  final String status;
  final bool isArchived;
  final DateTime? startDate;
  final DateTime? endDate;
  final String? notes;
  final DateTime createdAt;
  final DateTime updatedAt;
  final SyncState syncState;

  factory EmployeeLocalRecord.fromMap(Map<String, dynamic> map) {
    return EmployeeLocalRecord(
      id: map['id'] as String,
      employeeCode: map['employee_code'] as String? ?? '',
      name: map['name'] as String? ?? '',
      phone: map['phone'] as String?,
      whatsApp: map['whats_app'] as String?,
      email: map['email'] as String?,
      employeeType: map['employee_type'] as String? ?? 'Piece',
      status: map['status'] as String? ?? 'Active',
      isArchived: (map['is_archived'] as int?) == 1,
      startDate: _parseDate(map['start_date']),
      endDate: _parseDate(map['end_date']),
      notes: map['notes'] as String?,
      createdAt: _parseDate(map['created_at']) ?? DateTime.now().toUtc(),
      updatedAt: _parseDate(map['updated_at']) ?? DateTime.now().toUtc(),
      syncState: SyncState.values.firstWhere(
        (value) => value.name == (map['sync_state'] as String? ?? SyncState.pending.name),
        orElse: () => SyncState.pending,
      ),
    );
  }

  static DateTime? _parseDate(Object? value) {
    if (value == null) {
      return null;
    }
    return DateTime.tryParse(value.toString());
  }
}

class EmployeeOfflineService {
  EmployeeOfflineService({LocalSqliteStore? store, OfflineFoundation? foundation})
      : _store = store ?? LocalSqliteStore() {
    _foundation = foundation ?? OfflineFoundation(store: _store);
  }

  final LocalSqliteStore _store;
  late final OfflineFoundation _foundation;

  Future<Employee> saveEmployeeOffline(EmployeeDraft draft) async {
    final now = DateTime.now().toUtc();
    final employee = Employee(
      id: 'employee-offline-${now.microsecondsSinceEpoch}',
      employeeCode: draft.employeeCode,
      name: draft.name,
      phone: draft.phone,
      whatsApp: draft.whatsApp,
      email: draft.email,
      employeeType: draft.employeeType,
      status: draft.status,
      isArchived: draft.isArchived,
      startDate: draft.startDate,
      endDate: draft.endDate,
      notes: draft.notes,
      pieceUnitRate: draft.pieceUnitRate,
      createdAt: now,
      updatedAt: now,
    );

    await _store.saveLocalEntity(
      'employee',
      employee.employeeCode,
      {
        'id': employee.id,
        'employeeCode': employee.employeeCode,
        'name': employee.name,
        'phone': employee.phone,
        'whatsApp': employee.whatsApp,
        'email': employee.email,
        'employeeType': employee.employeeType,
        'status': employee.status,
        'isArchived': employee.isArchived,
        'startDate': employeeDateOnly(employee.startDate),
        'endDate': employeeDateOnly(employee.endDate),
        'notes': employee.notes,
        'pieceUnitRate': draft.pieceUnitRate,
        'createdAt': employee.createdAt?.toUtc().toIso8601String(),
        'updatedAt': employee.updatedAt?.toUtc().toIso8601String(),
      },
      id: employee.id,
      createdAt: now,
      updatedAt: now,
      syncState: SyncState.pending,
    );

    await _foundation.enqueueOperation(
      entityType: 'employee',
      entityId: employee.id,
      operationType: 'create',
      payload: {
        'id': employee.id,
        'employeeCode': employee.employeeCode,
        'name': employee.name,
        'phone': employee.phone,
        'whatsApp': employee.whatsApp,
        'email': employee.email,
        'employeeType': employee.employeeType,
        'status': employee.status,
        'isArchived': employee.isArchived,
        'startDate': employeeDateOnly(employee.startDate),
        'endDate': employeeDateOnly(employee.endDate),
        'notes': employee.notes,
        'pieceUnitRate': draft.pieceUnitRate,
      },
      baseVersion: '',
      correlationId: 'employee-${employee.id}',
      idempotencyKey: 'employee-${employee.employeeCode}-${now.microsecondsSinceEpoch}',
    );

    return employee;
  }

  Future<Employee> updateEmployeeOffline(Employee employee, EmployeeDraft draft) async {
    final now = DateTime.now().toUtc();
    final updated = Employee(
      id: employee.id,
      employeeCode: draft.employeeCode,
      name: draft.name,
      phone: draft.phone,
      whatsApp: draft.whatsApp,
      email: draft.email,
      employeeType: draft.employeeType,
      status: draft.status,
      isArchived: draft.isArchived,
      startDate: draft.startDate,
      endDate: draft.endDate,
      notes: draft.notes,
      pieceUnitRate: draft.pieceUnitRate,
      createdAt: employee.createdAt,
      updatedAt: now,
    );

    final payload = <String, dynamic>{
      'id': employee.id,
      'employeeCode': draft.employeeCode,
      'name': draft.name,
      'phone': draft.phone,
      'whatsApp': draft.whatsApp,
      'email': draft.email,
      'employeeType': draft.employeeType,
      'status': draft.status,
      'isArchived': draft.isArchived,
      'startDate': employeeDateOnly(draft.startDate),
      'endDate': employeeDateOnly(draft.endDate),
      'notes': draft.notes,
      'pieceUnitRate': draft.pieceUnitRate,
      'updatedAt': now.toIso8601String(),
    };

    await _store.saveLocalEntity(
      'employee',
      draft.employeeCode,
      payload,
      id: employee.id,
      createdAt: employee.createdAt,
      updatedAt: now,
      syncState: SyncState.pending,
    );

    await _foundation.enqueueOperation(
      entityType: 'employee',
      entityId: employee.id,
      operationType: 'update',
      payload: payload,
      baseVersion: '',
      correlationId: 'employee-update-${employee.id}',
      idempotencyKey: 'employee-update-${employee.id}-${now.microsecondsSinceEpoch}',
    );

    return updated;
  }

  Future<List<Employee>> getLocalEmployees() async {
    final rows = await _store.getLocalEntities('employee');
    return rows
        .map((row) {
          final payload = jsonDecode(row['payload'] as String) as Map<String, dynamic>;
          return Employee.fromJson(payload);
        })
        .toList(growable: false);
  }

  Future<List<SyncOutboxOperation>> getPendingOperations() async {
    return _foundation.getPendingOperations(entityType: 'employee');
  }

  Future<int> pushPendingEmployees({
    required String baseUrl,
    String authToken = '',
    required String userName,
    http.Client? client,
  }) async {
    final clientToUse = client ?? http.Client();
    final operations = await _foundation.getPendingOperations(entityType: 'employee');
    var syncCount = 0;
    final blockedEmployeeIds = <String>{};

    for (final operation in operations) {
      if (blockedEmployeeIds.contains(operation.entityId)) continue;
      if (await _store.hasEarlierUnresolvedOperation(operation)) continue;
      final payloadMap = jsonDecode(operation.payload) as Map<String, dynamic>;
      final requestBody = {
        'operationId': _newGuid(),
        'clientId': _newGuid(),
        'entityType': 'employee',
        'entityId': operation.entityId,
        'operationType': operation.operationType.name,
        'payload': jsonEncode(payloadMap),
        'baseVersion': '',
        'idempotencyKey': operation.idempotencyKey,
      };

      final response = await clientToUse
          .post(
            Uri.parse('$baseUrl/api/employee-sync/push'),
            headers: {
              'Content-Type': 'application/json',
              if (authToken.isNotEmpty)
                'Authorization': 'Bearer $authToken'
              else
                'X-User-Name': userName,
            },
            body: jsonEncode(requestBody),
          )
          .timeout(const Duration(seconds: 8));

      if (response.statusCode >= 200 && response.statusCode < 300) {
        await _store.deleteOutboxOperation(operation.operationId);
        final remaining = await _foundation.getPendingOperations(entityType: 'employee');
        if (!remaining.any((item) => item.entityId == operation.entityId)) {
          final employeeCode = payloadMap['employeeCode']?.toString() ?? '';
          await _store.saveLocalEntity(
            'employee',
            employeeCode,
            payloadMap,
            id: operation.entityId,
            syncState: SyncState.synced,
          );
        }
        syncCount += 1;
      } else {
        await _foundation.updateOperationState(
          operation.operationId,
          response.statusCode == 409 ? SyncState.conflict : SyncState.failed,
          lastError: response.body,
        );
        blockedEmployeeIds.add(operation.entityId);
      }
    }

    return syncCount;
  }

  Future<int> pullEmployees({
    required String baseUrl,
    String authToken = '',
    required String userName,
    String fromVersion = '',
    http.Client? client,
  }) async {
    final clientToUse = client ?? http.Client();
    final uri = Uri.parse('$baseUrl/api/employee-sync/pull').replace(
      queryParameters: fromVersion.isEmpty ? null : {'fromVersion': fromVersion},
    );
    final response = await clientToUse
        .get(
          uri,
          headers: authToken.isNotEmpty
              ? {'Authorization': 'Bearer $authToken'}
              : {'X-User-Name': userName},
        )
        .timeout(const Duration(seconds: 8));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      return 0;
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) return 0;
    final items = decoded['items'];
    if (items is! List) return 0;

    var pulled = 0;
    for (final item in items.whereType<Map<String, dynamic>>()) {
      final payloadText = item['payload']?.toString();
      if (payloadText == null) continue;
      final payload = jsonDecode(payloadText);
      if (payload is! Map<String, dynamic>) continue;

      final localEntities = await _store.getLocalEntities('employee');
      final employeeCode = payload['employeeCode']?.toString() ?? '';
      final pendingConflict = localEntities.any((row) {
        final rowPayload = jsonDecode(row['payload'] as String);
        return row['sync_state'] == SyncState.pending.name &&
            rowPayload is Map<String, dynamic> &&
            rowPayload['employeeCode']?.toString() == employeeCode;
      });

      if (pendingConflict) {
        await _foundation.recordConflict(
          entityType: 'employee',
          entityId: item['entityId']?.toString() ?? '',
          localVersion: 'pending-local',
          serverVersion: item['version']?.toString() ?? '',
          conflictDetails: 'Employee local pending record conflicts with server record.',
        );
        continue;
      }

      await _store.saveLocalEntity(
        'employee',
        employeeCode,
        payload,
        id: item['entityId']?.toString(),
        syncState: SyncState.synced,
      );
      pulled += 1;
    }

    return pulled;
  }

  static String _newGuid() {
    final random = Random();
    final values = List<int>.generate(16, (_) => random.nextInt(256));
    values[6] = (values[6] & 0x0F) | 0x40;
    values[8] = (values[8] & 0x3F) | 0x80;
    final hex = values.map((value) => value.toRadixString(16).padLeft(2, '0')).join();
    return '${hex.substring(0, 8)}-${hex.substring(8, 12)}-${hex.substring(12, 16)}-${hex.substring(16, 20)}-${hex.substring(20)}';
  }

  Future<void> clear() async {
    await _store.deleteAll();
  }

  Future<void> close() async {
    await _store.close();
  }
}
