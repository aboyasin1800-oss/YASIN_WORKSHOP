import 'dart:convert';

import 'package:http/http.dart' as http;

import '../../core/app_config.dart';
import '../../core/operational_api_error.dart';

class MessagingApiService {
  MessagingApiService({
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

  Future<List<Map<String, dynamic>>> fetchPending() async {
    final response = await client
        .get(
          Uri.parse('${config.baseUrl}/api/messages/outbox/pending'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    return _decodedList(response, 'استجابة رسائل Outbox غير صالحة.');
  }

  Future<List<Map<String, dynamic>>> fetchHistory() async {
    final response = await client
        .get(
          Uri.parse('${config.baseUrl}/api/messages/history'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    return _decodedList(response, 'استجابة سجل الرسائل غير صالحة.');
  }

  Future<Map<String, dynamic>> fetchHistorySummary() async {
    final response = await client
        .get(
          Uri.parse('${config.baseUrl}/api/messages/history/summary'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة عدادات سجل الرسائل غير صالحة.');
  }

  Future<List<Map<String, dynamic>>> fetchTemplates() async {
    final response = await client
        .get(
          Uri.parse('${config.baseUrl}/api/messages/templates'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    return _decodedList(response, 'استجابة القوالب غير صالحة.');
  }

  Future<List<Map<String, dynamic>>> processPending() async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/messages/outbox/process'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    return _decodedList(response, 'استجابة معالجة الرسائل غير صالحة.');
  }

  Future<Map<String, dynamic>> createTemplate({
    required String templateCode,
    required String templateName,
    String? subject,
    required String bodyTemplate,
    bool isActive = true,
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/messages/templates'),
          headers: _headers,
          body: jsonEncode({
            'TemplateCode': templateCode,
            'TemplateName': templateName,
            'Subject': subject,
            'Channel': 'WhatsApp',
            'BodyTemplate': bodyTemplate,
            'IsActive': isActive,
          }),
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة إنشاء قالب الرسالة غير صالحة.');
  }

  Future<Map<String, dynamic>> updateTemplate({
    required String templateId,
    required String templateName,
    String? subject,
    required String bodyTemplate,
    required bool isActive,
  }) async {
    final response = await client
        .patch(
          Uri.parse('${config.baseUrl}/api/messages/templates/$templateId'),
          headers: _headers,
          body: jsonEncode({
            'TemplateName': templateName,
            'Subject': subject,
            'Channel': 'WhatsApp',
            'BodyTemplate': bodyTemplate,
            'IsActive': isActive,
          }),
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة تحديث قالب الرسالة غير صالحة.');
  }

  Future<Map<String, dynamic>> fetchGatewayStatus() async {
    final response = await client
        .get(
          Uri.parse('${config.baseUrl}/api/messages/whatsapp/gateway/status'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة حالة قناة واتساب غير صالحة.');
  }

  Future<Map<String, dynamic>> fetchLinkMaterial() async {
    final response = await client
        .get(
          Uri.parse('${config.baseUrl}/api/messages/whatsapp/session/link-material'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة مادة الربط غير صالحة.');
  }

  Future<Map<String, dynamic>> gatewaySessionAction(String action) async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/messages/whatsapp/session/$action'),
          headers: _headers,
          body: '{}',
        )
        .timeout(const Duration(seconds: 35));
    return _decodedMap(response, 'تعذر تنفيذ إجراء قناة واتساب المحلية.');
  }

  Future<Map<String, dynamic>> retry(String messageId) async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/messages/outbox/$messageId/retry'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة إعادة المحاولة غير صالحة.');
  }

  Future<Map<String, dynamic>> queueSupplierStatement({
    required String supplierId,
    DateTime? from,
    DateTime? to,
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/messages/suppliers/$supplierId/statement/queue'),
          headers: _headers,
          body: jsonEncode({
            'From': from?.toUtc().toIso8601String(),
            'To': to?.toUtc().toIso8601String(),
          }),
        )
        .timeout(const Duration(seconds: 12));
    return _decodedMap(response, 'استجابة وضع كشف المورد في الرسائل غير صالحة.');
  }

  Future<Map<String, dynamic>> queueStatement({
    required String sourceType,
    required String sourceReference,
    required int year,
    required int month,
    String? templateCode,
    String? idempotencyKey,
  }) async {
    final key = idempotencyKey ??
        'statement-$sourceType-$sourceReference-$year-${month.toString().padLeft(2, '0')}-${DateTime.now().microsecondsSinceEpoch}';
    final response = await client
        .post(
          Uri.parse(
            '${config.baseUrl}/api/messages/statements/$sourceType/$sourceReference/queue',
          ),
          headers: {..._headers, 'Idempotency-Key': key},
          body: jsonEncode({
            'IdempotencyKey': key,
            'TemplateCode': templateCode,
            'Year': year,
            'Month': month,
          }),
        )
        .timeout(const Duration(seconds: 8));
    return _decodedMap(response, 'استجابة وضع كشف في الرسائل غير صالحة.');
  }

  List<Map<String, dynamic>> _decodedList(
    http.Response response,
    String invalidMessage,
  ) {
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw operationalApiError(response);
    }
    final decoded = jsonDecode(response.body);
    if (decoded is! List) {
      throw OperationalApiException(500, invalidMessage);
    }
    return decoded.whereType<Map<String, dynamic>>().toList(growable: false);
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
