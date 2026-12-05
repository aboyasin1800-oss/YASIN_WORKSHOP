import 'dart:convert';

import 'package:http/http.dart' as http;

import '../../core/app_config.dart';
import '../../core/operational_api_error.dart';

class StatementsApiService {
  StatementsApiService({
    required this.config,
    http.Client? client,
    String? userName,
  })  : client = client ?? http.Client(),
        userName = userName ?? config.defaultUserName;

  final AppConfig config;
  final http.Client client;
  final String userName;

  Map<String, String> get _headers => {
        'Content-Type': 'application/json',
        'X-User-Name': userName,
      };

  Future<Map<String, dynamic>> customer({
    required String customerId,
    required int year,
    required int month,
  }) async {
    final uri = Uri.parse(
      '${config.baseUrl}/api/customers/$customerId/statement',
    ).replace(queryParameters: {'year': '$year', 'month': '$month'});
    return _getMap(uri, 'استجابة كشف العميل غير صالحة.');
  }

  Future<Map<String, dynamic>> employee({
    required String employeeId,
    required int year,
    required int month,
  }) async {
    final uri = Uri.parse(
      '${config.baseUrl}/api/employees/$employeeId/statement',
    ).replace(queryParameters: {'year': '$year', 'month': '$month'});
    return _getMap(uri, 'استجابة كشف الموظف غير صالحة.');
  }

  Future<Map<String, dynamic>> supplier({
    required String supplierId,
    DateTime? from,
    DateTime? to,
  }) async {
    final uri = Uri.parse(
      '${config.baseUrl}/api/suppliers/$supplierId/statement',
    ).replace(
      queryParameters: {
        if (from != null) 'from': from.toUtc().toIso8601String(),
        if (to != null) 'to': to.toUtc().toIso8601String(),
      },
    );
    return _getMap(uri, 'استجابة كشف المورد غير صالحة.');
  }

  Future<Map<String, dynamic>> _getMap(Uri uri, String invalidMessage) async {
    final response = await client
        .get(uri, headers: _headers)
        .timeout(const Duration(seconds: 8));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw operationalApiError(response);
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw OperationalApiException(500, invalidMessage);
    }
    return decoded;
  }
}
