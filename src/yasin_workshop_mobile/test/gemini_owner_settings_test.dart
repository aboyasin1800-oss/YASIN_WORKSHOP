import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:yasin_workshop_mobile/core/app_config.dart';
import 'package:yasin_workshop_mobile/core/operational_api_error.dart';
import 'package:yasin_workshop_mobile/features/settings/settings_api_service.dart';

void main() {
  group('Gemini owner settings API client', () {
    test('status response exposes configured state without a key', () async {
      final client = _GeminiSettingsClient();
      final service = SettingsApiService(
        config: const AppConfig(baseUrl: 'https://api.test'),
        client: client,
      );

      final status = await service.fetchGeminiStatus();

      expect(status['isConfigured'], isTrue);
      expect(status.containsKey('apiKey'), isFalse);
      expect(status.containsKey('ApiKey'), isFalse);
    });

    test('save sends key once and delete returns not configured', () async {
      final client = _GeminiSettingsClient();
      final service = SettingsApiService(
        config: const AppConfig(baseUrl: 'https://api.test'),
        client: client,
      );

      final saved = await service.saveGeminiKey(apiKey: 'AIza-test-key-once');
      expect(saved['isConfigured'], isTrue);
      expect(client.lastApiKeyPostCount, 1);
      expect(client.lastSavedBody, contains('AIza-test-key-once'));

      final deleted = await service.deleteGeminiKey();
      expect(deleted['isConfigured'], isFalse);
    });

    test('test connection without key maps GEMINI_API_KEY_REQUIRED clearly', () async {
      final client = _GeminiSettingsClient(testStatusCode: 503);
      final service = SettingsApiService(
        config: const AppConfig(baseUrl: 'https://api.test'),
        client: client,
      );

      await expectLater(
        service.testGeminiConnection(),
        throwsA(isA<OperationalApiException>().having(
          (error) => error.message,
          'message',
          'GEMINI_API_KEY_REQUIRED',
        ).having(
          (error) => error.statusCode,
          'statusCode',
          503,
        )),
      );
    });
  });
}

class _GeminiSettingsClient extends http.BaseClient {
  _GeminiSettingsClient({this.testStatusCode = 200});

  final int testStatusCode;
  int lastApiKeyPostCount = 0;
  String lastSavedBody = '';

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    if (request is http.Request) {
      if (request.method == 'POST' &&
          request.url.path.endsWith('/api/settings/gemini/key')) {
        lastApiKeyPostCount++;
        lastSavedBody = request.body;
        return _response(200, {'isConfigured': true});
      }

      if (request.method == 'POST' &&
          request.url.path.endsWith('/api/settings/gemini/test')) {
        if (testStatusCode == 503) {
          return _response(503, {
            'Code': 'GEMINI_API_KEY_REQUIRED',
            'Message': 'GEMINI_API_KEY_REQUIRED',
          });
        }
        return _response(200, {
          'Code': 'gemini-test-success',
          'Configured': true,
        });
      }
    }

    if (request.method == 'DELETE' &&
        request.url.path.endsWith('/api/settings/gemini/key')) {
      return _response(200, {'isConfigured': false});
    }

    if (request.method == 'GET' &&
        request.url.path.endsWith('/api/settings/gemini/status')) {
      return _response(200, {'isConfigured': true});
    }

    return _response(404, {'message': 'Unexpected URL'});
  }

  http.StreamedResponse _response(int statusCode, Map<String, dynamic> body) {
    final bytes = utf8.encode(jsonEncode(body));
    return http.StreamedResponse(
      Stream.value(bytes),
      statusCode,
      headers: const {'content-type': 'application/json'},
    );
  }
}
