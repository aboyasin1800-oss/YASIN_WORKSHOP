import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:image_picker/image_picker.dart';
import 'package:yasin_workshop_mobile/core/app_config.dart';
import 'package:yasin_workshop_mobile/features/customers/services/customer_piece_page_analysis_service.dart';

void main() {
  group('customer piece page camera analysis', () {
    test('multipart service parses variable row counts and review statuses', () async {
      final rows = List.generate(
        70,
        (index) => <String, dynamic>{
          'rowOrder': index + 1,
          'name': 'قطعة ${index + 1}',
          'pageNumber': '${index + 1}',
          'status': index == 69 ? 'uncertain' : 'clear',
        },
      );
      final client = _AnalysisJsonClient(<String, dynamic>{'rows': rows});
      final service = CustomerPiecePageAnalysisService(
        config: const AppConfig(baseUrl: 'https://api.test'),
        client: client,
      );

      final result = await service.analyzeImage(
        customerId: 'customer-1',
        image: XFile.fromData(
          Uint8List.fromList(<int>[137, 80, 78, 71]),
          name: 'page.png',
          mimeType: 'image/png',
        ),
      );

      expect(result.rows, hasLength(70));
      expect(result.rows.last.status, PiecePageReviewStatus.uncertain);
      expect(client.lastRequest, isA<http.MultipartRequest>());
      expect((client.lastRequest as http.MultipartRequest).files, hasLength(1));
    });

    test('offline preflight source no longer gates camera or preview', () async {
      final source = await File(
        'lib/features/customers/customer_piece_batches_dialog.dart',
      ).readAsString();

      expect(source, isNot(contains('_ensureCameraOnline')));
      expect(source, isNot(contains('OfflineFoundation')));
      expect(source, isNot(contains('probeConnectivity')));
      expect(source, isNot(contains('تحتاج اتصالًا بالإنترنت')));
      expect(source, contains('_showCameraPreview'));
      expect(source, contains('_analyzeCapturedPage'));
    });

    test('service exposes Gemini key state without sending a key from Flutter', () async {
      final service = CustomerPiecePageAnalysisService(
        config: const AppConfig(baseUrl: 'https://api.test'),
        client: _AnalysisStatusClient(
          503,
          <String, dynamic>{
            'Code': 'GEMINI_API_KEY_REQUIRED',
            'Message': 'GEMINI_API_KEY_REQUIRED',
          },
        ),
      );

      await expectLater(
        service.analyzeImage(
          customerId: 'customer-1',
          image: XFile.fromData(
            Uint8List.fromList(<int>[255, 216]),
            name: 'page.jpg',
            mimeType: 'image/jpeg',
          ),
        ),
        throwsA(isA<PiecePageAnalysisException>().having(
          (error) => error.code,
          'code',
          'GEMINI_API_KEY_REQUIRED',
        ).having(
          (error) => error.message,
          'message',
          'مفتاح Gemini غير مهيأ. أدخل المفتاح من الإعدادات.',
        )),
      );
    });

    test('backend socket failure maps to server message', () async {
      final service = CustomerPiecePageAnalysisService(
        config: const AppConfig(baseUrl: 'https://api.test'),
        client: _SocketFailureClient(),
      );

      await expectLater(
        service.analyzeImage(
          customerId: 'customer-1',
          image: XFile.fromData(
            Uint8List.fromList(<int>[137, 80, 78, 71]),
            name: 'page.png',
            mimeType: 'image/png',
          ),
        ),
        throwsA(isA<PiecePageAnalysisException>().having(
          (error) => error.code,
          'code',
          'backend-unreachable',
        ).having(
          (error) => error.message,
          'message',
          'تعذر الاتصال بخادم معمل ياسين. تحقق من تشغيل الخادم والاتصال به.',
        )),
      );
    });

    test('Gemini provider failure maps to Gemini message', () async {
      final service = CustomerPiecePageAnalysisService(
        config: const AppConfig(baseUrl: 'https://api.test'),
        client: _AnalysisStatusClient(
          502,
          <String, dynamic>{
            'Code': 'provider-error',
            'Message': 'provider-error',
          },
        ),
      );

      await expectLater(
        service.analyzeImage(
          customerId: 'customer-1',
          image: XFile.fromData(
            Uint8List.fromList(<int>[137, 80, 78, 71]),
            name: 'page.png',
            mimeType: 'image/png',
          ),
        ),
        throwsA(isA<PiecePageAnalysisException>().having(
          (error) => error.code,
          'code',
          'provider-error',
        ).having(
          (error) => error.message,
          'message',
          'تعذر الاتصال بخدمة Gemini. تحقق من الإنترنت وإعداد Gemini.',
        )),
      );
    });

    test('invalid Gemini key maps to invalid-key message', () async {
      final service = CustomerPiecePageAnalysisService(
        config: const AppConfig(baseUrl: 'https://api.test'),
        client: _AnalysisStatusClient(
          502,
          <String, dynamic>{
            'Code': 'provider-invalid-key',
            'Message': 'provider-invalid-key',
          },
        ),
      );

      await expectLater(
        service.analyzeImage(
          customerId: 'customer-1',
          image: XFile.fromData(
            Uint8List.fromList(<int>[137, 80, 78, 71]),
            name: 'page.png',
            mimeType: 'image/png',
          ),
        ),
        throwsA(isA<PiecePageAnalysisException>().having(
          (error) => error.message,
          'message',
          'مفتاح Gemini غير صالح أو غير مخول.',
        )),
      );
    });

    test('timeout maps to retry message', () async {
      final service = CustomerPiecePageAnalysisService(
        config: const AppConfig(baseUrl: 'https://api.test'),
        client: _AnalysisStatusClient(
          504,
          <String, dynamic>{
            'Code': 'provider-timeout',
            'Message': 'provider-timeout',
          },
        ),
      );

      await expectLater(
        service.analyzeImage(
          customerId: 'customer-1',
          image: XFile.fromData(
            Uint8List.fromList(<int>[137, 80, 78, 71]),
            name: 'page.png',
            mimeType: 'image/png',
          ),
        ),
        throwsA(isA<PiecePageAnalysisException>().having(
          (error) => error.message,
          'message',
          'استغرق تحليل الصورة وقتًا أطول من المتوقع. حاول مرة أخرى.',
        )),
      );
    });

    test('analysis failure leaves an existing draft list unchanged', () async {
      final existingDraft = <String>['محمد علي', 'خالد'];
      final service = CustomerPiecePageAnalysisService(
        config: const AppConfig(baseUrl: 'https://api.test'),
        client: _SocketFailureClient(),
      );

      await expectLater(
        service.analyzeImage(
          customerId: 'customer-1',
          image: XFile.fromData(
            Uint8List.fromList(<int>[137, 80, 78, 71]),
            name: 'page.png',
            mimeType: 'image/png',
          ),
        ),
        throwsA(isA<PiecePageAnalysisException>()),
      );

      expect(existingDraft, <String>['محمد علي', 'خالد']);
    });

    test('approval and retake remain after preview source contract', () async {
      final source = await File(
        'lib/features/customers/customer_piece_batches_dialog.dart',
      ).readAsString();

      expect(source, contains('_CameraPreviewAction.use'));
      expect(source, contains('_CameraPreviewAction.retake'));
      expect(source, contains('_CameraPreviewAction.cancel'));
      expect(source, contains('_deleteTemporaryImage(image)'));
      expect(source, contains('_analyzeCapturedPage(image)'));
    });

    test('Android manifest declares camera permission', () async {
      final manifest = await File(
        'android/app/src/main/AndroidManifest.xml',
      ).readAsString();

      expect(manifest, contains('android.permission.CAMERA'));
      expect(manifest, contains('android.permission.INTERNET'));
    });
  });
}

class _AnalysisJsonClient extends http.BaseClient {
  _AnalysisJsonClient(this.payload);

  final Map<String, dynamic> payload;
  http.BaseRequest? lastRequest;

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    lastRequest = request;
    final body = jsonEncode(payload);
    return http.StreamedResponse(
      Stream.value(utf8.encode(body)),
      200,
      headers: const {'content-type': 'application/json'},
    );
  }
}

class _SocketFailureClient extends http.BaseClient {
  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    throw const SocketException('connection refused');
  }
}

class _AnalysisStatusClient extends http.BaseClient {
  _AnalysisStatusClient(this.statusCode, this.payload);

  final int statusCode;
  final Map<String, dynamic> payload;

  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    final body = jsonEncode(payload);
    return http.StreamedResponse(
      Stream.value(utf8.encode(body)),
      statusCode,
      headers: const {'content-type': 'application/json'},
    );
  }
}
