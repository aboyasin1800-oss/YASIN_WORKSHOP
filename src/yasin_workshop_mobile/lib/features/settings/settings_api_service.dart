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

  Map<String, String> get _headers => config.authHeaders;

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

  Future<List<Map<String, dynamic>>> fetchUsers() async {
    final response = await client
        .get(Uri.parse('${config.baseUrl}/api/users'), headers: _headers)
        .timeout(const Duration(seconds: 8));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw operationalApiError(response);
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! List) {
      throw const OperationalApiException(500, 'استجابة المستخدمين غير صالحة.');
    }
    return decoded.whereType<Map<String, dynamic>>().toList(growable: false);
  }

  Future<Map<String, dynamic>> createUser({
    required String userName,
    required String displayName,
    required String password,
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/users'),
          headers: _headers,
          body: jsonEncode({
            'UserName': userName,
            'DisplayName': displayName,
            'Password': password,
            'IsActive': true,
          }),
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة إنشاء المستخدم غير صالحة.');
  }

  Future<Map<String, dynamic>> toggleUserStatus({
    required String userId,
    required bool isActive,
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/users/$userId/status'),
          headers: _headers,
          body: jsonEncode({'IsActive': isActive}),
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة حالة المستخدم غير صالحة.');
  }

  Future<List<String>> fetchUserScreens({required String userId}) async {
    final response = await client
        .get(
          Uri.parse('${config.baseUrl}/api/users/$userId/screens'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw operationalApiError(response);
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const OperationalApiException(500, 'استجابة صلاحيات الشاشات غير صالحة.');
    }
    final raw = decoded['ScreenKeys'] ?? decoded['screenKeys'];
    if (raw is! List) {
      return const <String>[];
    }
    return raw
        .map((key) => key.toString().trim().toLowerCase())
        .where((key) => key.isNotEmpty)
        .toSet()
        .toList(growable: false);
  }

  Future<Map<String, dynamic>> saveUserScreens({
    required String userId,
    required List<String> screenKeys,
  }) async {
    final response = await client
        .put(
          Uri.parse('${config.baseUrl}/api/users/$userId/screens'),
          headers: _headers,
          body: jsonEncode({'ScreenKeys': screenKeys}),
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة حفظ صلاحيات الشاشات غير صالحة.');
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

  Future<Map<String, dynamic>> fetchGeminiStatus() async {
    final response = await client
        .get(
          Uri.parse('${config.baseUrl}/api/settings/gemini/status'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw operationalApiError(response);
    }
    return _decodedMap(response, 'استجابة حالة Gemini غير صالحة.');
  }

  Future<Map<String, dynamic>> saveGeminiKey({required String apiKey}) async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/settings/gemini/key'),
          headers: _headers,
          body: jsonEncode({'ApiKey': apiKey}),
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'تعذر حفظ مفتاح Gemini.');
  }

  Future<Map<String, dynamic>> deleteGeminiKey() async {
    final response = await client
        .delete(
          Uri.parse('${config.baseUrl}/api/settings/gemini/key'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'تعذر حذف مفتاح Gemini.');
  }

  Future<Map<String, dynamic>> testGeminiConnection() async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/settings/gemini/test'),
          headers: _headers,
          body: '{}',
        )
        .timeout(const Duration(seconds: 20));

    if (response.statusCode < 200 || response.statusCode >= 300) {
      try {
        final decoded = jsonDecode(response.body);
        if (decoded is Map<String, dynamic>) {
          final code = (decoded['Code'] ?? decoded['code'])?.toString().trim() ?? '';
          var message = (decoded['Message'] ?? decoded['message'])?.toString().trim() ?? '';
          if (code == 'GEMINI_API_KEY_REQUIRED') {
            message = 'مفتاح Gemini غير مهيأ. أدخل المفتاح من الإعدادات.';
          } else if (code == 'provider-invalid-key') {
            message = 'مفتاح Gemini غير صالح أو غير مخول.';
          } else if (code == 'provider-timeout') {
            message = 'استغرق تحليل الصورة وقتًا أطول من المتوقع. حاول مرة أخرى.';
          } else if (code == 'provider-quota' || code == 'provider-rate-limited') {
            message = 'تم تجاوز حد Gemini أو حصة Free Tier. راجع إعداد الحصة.';
          } else if (code == 'provider-model-unavailable') {
            message = 'نموذج Gemini غير متاح حاليًا.';
          } else if (code == 'provider-schema-unsupported') {
            message = 'النموذج لا يدعم Structured Output للصورة حاليًا.';
          } else if (code == 'provider-payload-invalid') {
            message = 'تعذر إرسال صورة التحليل إلى Gemini بصورة صالحة.';
          } else if (code == 'provider-network') {
            message = 'تعذر الاتصال بخدمة Gemini. تحقق من الإنترنت وإعداد Gemini.';
          } else if (code == 'provider-error' || code == 'invalid-provider-json') {
            message = 'تعذر الاتصال بخدمة Gemini. تحقق من الإنترنت وإعداد Gemini.';
          }
          throw OperationalApiException(response.statusCode, message.isEmpty ? 'تعذر اختبار اتصال Gemini.' : message);
        }
      } catch (error) {
        if (error is OperationalApiException) rethrow;
      }
      throw operationalApiError(response);
    }

    return _decodedMap(response, 'استجابة اختبار اتصال Gemini غير صالحة.');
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
