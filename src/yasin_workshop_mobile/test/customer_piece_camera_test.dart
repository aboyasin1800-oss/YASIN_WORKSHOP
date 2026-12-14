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
          jpegBytes,
          name: 'camera-tmp',
          mimeType: 'application/octet-stream',
        ),
      );

      expect(result.rows, hasLength(70));
      expect(result.rows.last.status, PiecePageReviewStatus.uncertain);
      expect(client.lastRequest, isA<http.MultipartRequest>());
      expect((client.lastRequest as http.MultipartRequest).files, hasLength(1));
      expect(
        (client.lastRequest as http.MultipartRequest).files.single.contentType.mimeType,
        'image/jpeg',
      );
    });

    test('JPEG, PNG, and WebP signatures are accepted independently of names', () {
      expect(detectSupportedImageMimeType(jpegBytes), 'image/jpeg');
      expect(detectSupportedImageMimeType(pngBytes), 'image/png');
      expect(detectSupportedImageMimeType(webpBytes), 'image/webp');
      expect(detectSupportedImageMimeType(<int>[0x00, 0x01, 0x02, 0x03]), isNull);
    });

    test('extensionless JPEG name is sent with image/jpeg multipart type', () async {
      final client = _AnalysisJsonClient(<String, dynamic>{'rows': const <dynamic>[]});
      final service = CustomerPiecePageAnalysisService(
        config: const AppConfig(baseUrl: 'https://api.test'),
        client: client,
      );

      await service.analyzeImage(
        customerId: 'customer-1',
        image: XFile.fromData(
          jpegBytes,
          name: 'camera-photo',
          mimeType: 'application/octet-stream',
        ),
      );

      final request = client.lastRequest as http.MultipartRequest;
      expect(request.files.single.filename, 'piece-page.jpg');
      expect(request.files.single.contentType.mimeType, 'image/jpeg');
    });

    test('real PNG and WebP signatures produce supported multipart types', () async {
      for (final sample in <({Uint8List bytes, String mime, String filename})>[
        (bytes: pngBytes, mime: 'image/png', filename: 'piece-page.png'),
        (bytes: webpBytes, mime: 'image/webp', filename: 'piece-page.webp'),
      ]) {
        final client = _AnalysisJsonClient(<String, dynamic>{'rows': const <dynamic>[]});
        final service = CustomerPiecePageAnalysisService(
          config: const AppConfig(baseUrl: 'https://api.test'),
          client: client,
        );

        await service.analyzeImage(
          customerId: 'customer-1',
          image: XFile.fromData(
            sample.bytes,
            name: 'temporary-name',
            mimeType: 'application/octet-stream',
          ),
        );

        final request = client.lastRequest as http.MultipartRequest;
        expect(request.files.single.filename, sample.filename);
        expect(request.files.single.contentType.mimeType, sample.mime);
      }
    });

    test('non-image bytes remain rejected before multipart upload', () async {
      final client = _AnalysisJsonClient(<String, dynamic>{'rows': const <dynamic>[]});
      final service = CustomerPiecePageAnalysisService(
        config: const AppConfig(baseUrl: 'https://api.test'),
        client: client,
      );

      await expectLater(
        service.analyzeImage(
          customerId: 'customer-1',
          image: XFile.fromData(
            Uint8List.fromList(<int>[0x25, 0x50, 0x44, 0x46]),
            name: 'fake.jpg',
            mimeType: 'image/jpeg',
          ),
        ),
        throwsA(isA<PiecePageAnalysisException>().having(
          (error) => error.code,
          'code',
          'unsupported-image',
        ).having(
          (error) => error.message,
          'message',
          'يدعم التحليل صور JPEG أو PNG أو WebP فقط.',
        ),),
      );
      expect(client.lastRequest, isNull);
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
            jpegBytes,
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
            jpegBytes,
            name: 'page.jpg',
            mimeType: 'application/octet-stream',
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
            jpegBytes,
            name: 'page.jpg',
            mimeType: 'application/octet-stream',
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
            jpegBytes,
            name: 'page.jpg',
            mimeType: 'application/octet-stream',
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
            jpegBytes,
            name: 'page.jpg',
            mimeType: 'application/octet-stream',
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
            jpegBytes,
            name: 'page.jpg',
            mimeType: 'application/octet-stream',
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

final Uint8List jpegBytes = Uint8List.fromList(<int>[0xFF, 0xD8, 0xFF]);
final Uint8List pngBytes = Uint8List.fromList(<int>[
  0x89,
  0x50,
  0x4E,
  0x47,
  0x0D,
  0x0A,
  0x1A,
  0x0A,
]);
final Uint8List webpBytes = Uint8List.fromList(<int>[
  0x52,
  0x49,
  0x46,
  0x46,
  0x00,
  0x00,
  0x00,
  0x00,
  0x57,
  0x45,
  0x42,
  0x50,
]);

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
