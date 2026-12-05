import 'dart:convert';

import 'package:http/http.dart' as http;

class OperationalApiException implements Exception {
  const OperationalApiException(this.statusCode, this.message);

  final int statusCode;
  final String message;

  bool get isUnauthorized => statusCode == 401;
  bool get isForbidden => statusCode == 403;
  bool get isConflict => statusCode == 409;
  bool get isValidation => statusCode == 400 || statusCode == 422;
  bool get isNetwork => statusCode == 0;

  @override
  String toString() => message;
}

OperationalApiException operationalApiError(http.Response response) {
  String? message;
  try {
    final decoded = jsonDecode(response.body);
    if (decoded is Map<String, dynamic>) {
      message = (decoded['message'] ?? decoded['Message'])?.toString().trim();
    }
  } catch (_) {}

  switch (response.statusCode) {
    case 401:
      return const OperationalApiException(401, 'انتهت الجلسة أو لم يتم تسجيل الدخول.');
    case 403:
      return const OperationalApiException(403, 'لا تملك صلاحية تنفيذ هذه العملية.');
    case 409:
      return OperationalApiException(409, message ?? 'تعارضت البيانات مع نسخة الخادم الأحدث.');
    case 400:
    case 422:
      return OperationalApiException(
        response.statusCode,
        message ?? 'البيانات المدخلة غير صالحة. راجع الحقول وحاول مرة أخرى.',
      );
    default:
      return OperationalApiException(
        response.statusCode,
        'فشل الخادم في تنفيذ العملية. حاول مرة أخرى.',
      );
  }
}

OperationalApiException networkOperationalApiError(Object? error) {
  final text = error?.toString().toLowerCase() ?? '';
  if (text.contains('timeout')) {
    return const OperationalApiException(0, 'انتهت مهلة الاتصال بالخادم. حاول مرة أخرى.');
  }
  return const OperationalApiException(
    0,
    'تعذر الاتصال بالخادم. تحقق من الشبكة وحاول مرة أخرى.',
  );
}
