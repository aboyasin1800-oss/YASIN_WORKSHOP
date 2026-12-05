import 'dart:convert';

import 'package:http/http.dart' as http;

import '../../core/app_config.dart';
import '../../core/operational_api_error.dart';

class SettingsApiService {
  SettingsApiService({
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

  Future<Map<String, dynamic>> fetchStatus() async {
    final response = await client
        .get(Uri.parse(config.statusUrl), headers: const {})
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة حالة البيئة غير صالحة.');
  }

  Future<List<Map<String, dynamic>>> fetchSettings() async {
    final response = await client
        .get(
          Uri.parse('${config.baseUrl}/api/settings'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw operationalApiError(response);
    }
    final decoded = jsonDecode(response.body);
    if (decoded is! List) {
      throw const OperationalApiException(500, 'استجابة الإعدادات غير صالحة.');
    }
    return decoded.whereType<Map<String, dynamic>>().toList(growable: false);
  }

  Future<Map<String, dynamic>> saveSetting({
    required String key,
    required String value,
    String valueType = 'string',
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/settings'),
          headers: _headers,
          body: jsonEncode({
            'Key': key,
            'Value': value,
            'ValueType': valueType,
          }),
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة حفظ الإعداد غير صالحة.');
  }

  Future<Map<String, dynamic>> resetPreview() async {
    final response = await client
        .get(
          Uri.parse(
            '${config.baseUrl}/api/development/reset-operational-data/preview',
          ),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة معاينة إعادة التصفير غير صالحة.');
  }

  Future<Map<String, dynamic>> resetExecute({
    required String confirmationToken,
  }) async {
    final response = await client
        .post(
          Uri.parse(
            '${config.baseUrl}/api/development/reset-operational-data',
          ),
          headers: _headers,
          body: jsonEncode({
            'ConfirmationToken': confirmationToken,
            'IsConfirmed': true,
            'IsDryRun': false,
          }),
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة تنفيذ إعادة التصفير غير صالحة.');
  }

  Map<String, dynamic> _decodedMap(
    http.Response response,
    String invalidMessage,
  ) {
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
