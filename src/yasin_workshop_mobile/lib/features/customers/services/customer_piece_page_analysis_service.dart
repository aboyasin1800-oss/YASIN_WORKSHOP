import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:http/http.dart' as http;
import 'package:http_parser/http_parser.dart';
import 'package:image_picker/image_picker.dart';

import '../../../../core/app_config.dart';

enum PiecePageReviewStatus { clear, review, uncertain }

PiecePageReviewStatus piecePageReviewStatusFromJson(dynamic value) {
  switch (value?.toString().toLowerCase().trim()) {
    case 'clear':
      return PiecePageReviewStatus.clear;
    case 'review':
      return PiecePageReviewStatus.review;
    default:
      return PiecePageReviewStatus.uncertain;
  }
}

class PiecePageAnalysisRow {
  const PiecePageAnalysisRow({
    required this.rowOrder,
    required this.name,
    required this.pageNumber,
    required this.status,
  });

  final int rowOrder;
  final String name;
  final String pageNumber;
  final PiecePageReviewStatus status;
}

class PiecePageAnalysisResponse {
  const PiecePageAnalysisResponse({required this.rows});

  final List<PiecePageAnalysisRow> rows;
}

class PiecePageAnalysisException implements Exception {
  const PiecePageAnalysisException(this.code, this.message);

  final String code;
  final String message;

  @override
  String toString() => message;
}

String? detectSupportedImageMimeType(List<int> bytes) {
  if (bytes.length >= 3 &&
      bytes[0] == 0xFF &&
      bytes[1] == 0xD8 &&
      bytes[2] == 0xFF) {
    return 'image/jpeg';
  }

  if (bytes.length >= 8 &&
      bytes[0] == 0x89 &&
      bytes[1] == 0x50 &&
      bytes[2] == 0x4E &&
      bytes[3] == 0x47 &&
      bytes[4] == 0x0D &&
      bytes[5] == 0x0A &&
      bytes[6] == 0x1A &&
      bytes[7] == 0x0A) {
    return 'image/png';
  }

  if (bytes.length >= 12 &&
      bytes[0] == 0x52 &&
      bytes[1] == 0x49 &&
      bytes[2] == 0x46 &&
      bytes[3] == 0x46 &&
      bytes[8] == 0x57 &&
      bytes[9] == 0x45 &&
      bytes[10] == 0x42 &&
      bytes[11] == 0x50) {
    return 'image/webp';
  }

  return null;
}

class CustomerPiecePageAnalysisService {
  CustomerPiecePageAnalysisService({
    required this.config,
    http.Client? client,
  }) : client = client ?? http.Client();

  final AppConfig config;
  final http.Client client;

  Future<PiecePageAnalysisResponse> analyzeImage({
    required String customerId,
    required XFile image,
  }) async {
    final bytes = await image.readAsBytes();
    if (bytes.isEmpty) {
      throw const PiecePageAnalysisException(
        'invalid-image',
        'الصورة غير صحيحة أو فارغة.',
      );
    }

    if (bytes.lengthInBytes > 10 * 1024 * 1024) {
      throw const PiecePageAnalysisException(
        'image-too-large',
        'حجم الصورة يتجاوز الحد المسموح للتحليل.',
      );
    }

    final detectedMimeType = detectSupportedImageMimeType(bytes);
    if (detectedMimeType == null) {
      throw const PiecePageAnalysisException(
        'unsupported-image',
        'يدعم التحليل صور JPEG أو PNG أو WebP فقط.',
      );
    }

    final fileExtension = switch (detectedMimeType) {
      'image/jpeg' => 'jpg',
      'image/png' => 'png',
      'image/webp' => 'webp',
      _ => 'jpg',
    };

    final request = http.MultipartRequest(
      'POST',
      Uri.parse(
        '${config.customerUrl(customerId)}/piece-batches/analyze-page',
      ),
    );

    request.headers.addAll(config.authHeaders);
    request.headers.remove('Content-Type');
    request.files.add(
      http.MultipartFile.fromBytes(
        'file',
        bytes,
        filename: 'piece-page.$fileExtension',
        contentType: MediaType.parse(detectedMimeType),
      ),
    );

    http.Response response;
    try {
      final streamedResponse = await client
          .send(request)
          .timeout(const Duration(seconds: 60));
      response = await http.Response.fromStream(streamedResponse)
          .timeout(const Duration(seconds: 60));
    } on TimeoutException {
      throw const PiecePageAnalysisException(
        'provider-timeout',
        'استغرق تحليل الصورة وقتًا أطول من المتوقع. حاول مرة أخرى.',
      );
    } on SocketException {
      throw const PiecePageAnalysisException(
        'backend-unreachable',
        'تعذر الاتصال بخادم معمل ياسين. تحقق من تشغيل الخادم والاتصال به.',
      );
    } on http.ClientException {
      throw const PiecePageAnalysisException(
        'backend-unreachable',
        'تعذر الاتصال بخادم معمل ياسين. تحقق من تشغيل الخادم والاتصال به.',
      );
    } catch (_) {
      throw const PiecePageAnalysisException(
        'backend-unreachable',
        'تعذر الاتصال بخادم معمل ياسين. تحقق من تشغيل الخادم والاتصال به.',
      );
    }

    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw piecePageAnalysisExceptionFromResponse(response);
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const PiecePageAnalysisException(
        'invalid-response',
        'استجابة التحليل غير صالحة.',
      );
    }

    final rowsValue = decoded['rows'];
    if (rowsValue is! List) {
      throw const PiecePageAnalysisException(
        'invalid-response',
        'استجابة التحليل لا تحتوي صفوفًا منظمة.',
      );
    }

    final rows = <PiecePageAnalysisRow>[];
    var fallbackOrder = 1;
    for (final rowValue in rowsValue) {
      if (rowValue is! Map) continue;

      final row = Map<String, dynamic>.from(rowValue);
      final parsedOrder = int.tryParse(row['rowOrder']?.toString() ?? '') ?? 0;
      final rowOrder = parsedOrder > 0 ? parsedOrder : fallbackOrder;
      final name = row['name']?.toString().trim() ?? '';
      final pageNumber = row['pageNumber']?.toString().trim() ?? '';
      var status = piecePageReviewStatusFromJson(row['status']);

      if (name.isEmpty || pageNumber.isEmpty) {
        status = PiecePageReviewStatus.uncertain;
      }

      rows.add(PiecePageAnalysisRow(
        rowOrder: rowOrder,
        name: name,
        pageNumber: pageNumber,
        status: status,
      ));
      fallbackOrder++;
    }

    return PiecePageAnalysisResponse(rows: rows);
  }

  PiecePageAnalysisException piecePageAnalysisExceptionFromResponse(
    http.Response response,
  ) {
    String code = 'provider-error';
    String message = 'تعذر تحليل الصورة حاليًا.';

    try {
      final decoded = jsonDecode(response.body);
      if (decoded is Map<String, dynamic>) {
        code = decoded['Code']?.toString().trim().isNotEmpty == true
            ? decoded['Code'].toString().trim()
            : decoded['code']?.toString().trim().isNotEmpty == true
            ? decoded['code'].toString().trim()
            : code;
        message = decoded['Message']?.toString().trim().isNotEmpty == true
            ? decoded['Message'].toString().trim()
            : decoded['message']?.toString().trim().isNotEmpty == true
            ? decoded['message'].toString().trim()
            : message;
      }
    } catch (_) {}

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
    } else if (response.statusCode == 504) {
      message = 'استغرق تحليل الصورة وقتًا أطول من المتوقع. حاول مرة أخرى.';
      code = 'provider-timeout';
    } else if (response.statusCode == 502) {
      message = 'تعذر الاتصال بخدمة Gemini. تحقق من الإنترنت وإعداد Gemini.';
    }

    return PiecePageAnalysisException(code, message);
  }
}
