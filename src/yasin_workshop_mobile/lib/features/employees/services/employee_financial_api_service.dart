import 'dart:convert';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

import '../../../core/app_config.dart';
import '../../../core/operational_api_error.dart';

class EmployeeFinancialApiService {
  EmployeeFinancialApiService({
    required this.config,
    http.Client? client,
    String? userName,
  })  : client = client ?? http.Client(),
        userName = userName ?? config.defaultUserName;

  final AppConfig config;
  final http.Client client;
  final String userName;

  Map<String, String> get _headers => config.authHeaders;

  Future<Map<String, dynamic>> createProduction({
    required String employeeId,
    required DateTime operationDate,
    required double quantity,
    String? notes,
    String? idempotencyKey,
  }) async {
    final key = idempotencyKey ??
        'employee-production-$employeeId-${DateTime.now().microsecondsSinceEpoch}';
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/employees/$employeeId/production'),
          headers: {..._headers, 'Idempotency-Key': key},
          body: jsonEncode({
            'EmployeeId': employeeId,
            'OperationDate': operationDate.toUtc().toIso8601String(),
            'Quantity': quantity,
            'Notes': notes,
            'IdempotencyKey': key,
          }),
        )
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);
    return _decodedMap(response.body, 'استجابة تسجيل الإنتاج غير صالحة.');
  }

  Future<Map<String, dynamic>> fetchEffectivePieceRate({
    required String employeeId,
    required int year,
    required int month,
  }) async {
    final uri = Uri.parse(
      '${config.baseUrl}/api/employees/$employeeId/effective-piece-rate',
    ).replace(queryParameters: {'year': '$year', 'month': '$month'});
    final response = await client
        .get(uri, headers: _headers)
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);
    return _decodedMap(response.body, 'استجابة سعر إنتاج الموظف غير صالحة.');
  }

  Future<Map<String, dynamic>> createExpense({
    required String employeeId,
    required DateTime operationDate,
    required double amount,
    String? notes,
    String? idempotencyKey,
  }) async {
    final key = idempotencyKey ??
        'employee-expense-$employeeId-${DateTime.now().microsecondsSinceEpoch}';
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/employees/$employeeId/expenses'),
          headers: {..._headers, 'Idempotency-Key': key},
          body: jsonEncode({
            'EmployeeId': employeeId,
            'OperationDate': operationDate.toUtc().toIso8601String(),
            'Amount': amount,
            'Notes': notes,
            'IdempotencyKey': key,
          }),
        )
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);
    return _decodedMap(response.body, 'استجابة تسجيل المصروف غير صالحة.');
  }

  Future<Map<String, dynamic>> createCompensation({
    required String employeeId,
    required int year,
    required int month,
    required String compensationType,
    required double amount,
    String? notes,
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/employees/$employeeId/compensation'),
          headers: _headers,
          body: jsonEncode({
            'Year': year,
            'Month': month,
            'CompensationType': compensationType,
            'Amount': amount,
            'Currency': 'YER',
            'Notes': notes,
          }),
        )
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);
    return _decodedMap(response.body, 'استجابة تعويض الموظف غير صالحة.');
  }

  Future<Map<String, dynamic>> updateExpense({
    required String employeeId,
    required String expenseId,
    DateTime? operationDate,
    double? amount,
    String? createdBy,
    bool acceptedByPrivilege = false,
    String? reason,
    String? notes,
  }) async {
    final response = await client
        .patch(
          Uri.parse('${config.baseUrl}/api/employees/$employeeId/expenses/$expenseId'),
          headers: _headers,
          body: jsonEncode({
            'OperationDate': operationDate?.toUtc().toIso8601String(),
            'Amount': amount,
            'CreatedBy': createdBy,
            'AcceptedByPrivilege': acceptedByPrivilege,
            'Reason': reason,
            'Notes': notes,
          }),
        )
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);
    return _decodedMap(response.body, 'استجابة تصحيح المصروف غير صالحة.');
  }

  Future<Map<String, dynamic>> createSettlement({
    required String employeeId,
    required DateTime settlementDate,
    required double amount,
    String? notes,
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/employees/$employeeId/settlements'),
          headers: _headers,
          body: jsonEncode({
            'SettlementDate': settlementDate.toUtc().toIso8601String(),
            'Amount': amount,
            'Notes': notes,
          }),
        )
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);
    return _decodedMap(response.body, 'استجابة تسوية الموظف غير صالحة.');
  }

  Future<Map<String, dynamic>> fetchStatement({
    required String employeeId,
    required int year,
    required int month,
  }) async {
    final uri = Uri.parse(
      '${config.baseUrl}/api/employees/$employeeId/statement',
    ).replace(queryParameters: {'year': '$year', 'month': '$month'});
    final response = await client
        .get(uri, headers: _headers)
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);
    return _decodedMap(response.body, 'استجابة كشف الموظف غير صالحة.');
  }

  Future<Uint8List> fetchStatementPdf({
    required String employeeId,
    required int year,
    required int month,
  }) async {
    final uri = Uri.parse(
      '${config.baseUrl}/api/employees/$employeeId/statement/pdf',
    ).replace(queryParameters: {'year': '$year', 'month': '$month'});
    final response = await client
        .get(uri, headers: _headers)
        .timeout(const Duration(seconds: 12));
    _ensureSuccess(response);
    return response.bodyBytes;
  }

  Map<String, dynamic> _decodedMap(String body, String invalidMessage) {
    final decoded = jsonDecode(body);
    if (decoded is! Map<String, dynamic>) {
      throw OperationalApiException(500, invalidMessage);
    }
    return decoded;
  }

  void _ensureSuccess(http.Response response) {
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw operationalApiError(response);
    }
  }
}
