import 'dart:async';
import 'dart:convert';

import 'package:http/http.dart' as http;

class OperationalApiException implements Exception {
  const OperationalApiException(this.statusCode, this.message);

  static Future<void> Function()? _unauthorizedHandler;

  static void registerUnauthorizedHandler(Future<void> Function() handler) {
    _unauthorizedHandler = handler;
  }

  static void clearUnauthorizedHandler() {
    _unauthorizedHandler = null;
  }

  static void notifyUnauthorized() {
    final handler = _unauthorizedHandler;
    if (handler != null) {
      unawaited(handler());
    }
  }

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

  message = arabicContractMessage(message);

  switch (response.statusCode) {
    case 401:
      OperationalApiException.notifyUnauthorized();
      return const OperationalApiException(401, 'انتهت الجلسة أو لم يتم تسجيل الدخول.');
    case 403:
      return const OperationalApiException(403, 'لا تملك صلاحية تنفيذ هذه العملية.');
    case 409:
      return OperationalApiException(
        409,
        message.isNotEmpty
            ? message
            : 'تعارضت البيانات مع نسخة الخادم الأحدث.',
      );
    case 400:
    case 422:
      return OperationalApiException(
        response.statusCode,
        message.isNotEmpty
            ? message
            : 'البيانات المدخلة غير صالحة. راجع الحقول وحاول مرة أخرى.',
      );
    default:
      return OperationalApiException(
        response.statusCode,
        'فشل الخادم في تنفيذ العملية. حاول مرة أخرى.',
      );
  }
}

String arabicContractMessage(String? rawMessage) {
  final text = (rawMessage ?? '').trim();
  if (text.isEmpty) return '';
  final lower = text.toLowerCase();

  if (lower.contains('compensation contract already exists') ||
      lower.contains('monthly compensation already exists')) {
    return 'يوجد تعويض شهري مسجل مسبقًا لهذا الموظف في الشهر المحدد.';
  }
  if (lower.contains('only piece workers') ||
      lower.contains('only piece worker')) {
    return 'لا يمكن تسجيل الإنتاج إلا لموظف يعمل بنظام أجر القطعة.';
  }
  if (lower.contains('no valid piece unit rate') ||
      lower.contains('piece unit rate')) {
    return 'لا يوجد سعر قطعة رسمي فعال لموظف القطعة في فترة العملية.';
  }
  if (lower.contains('monthly compensation') ||
      lower.contains('compensation contract')) {
    return 'تعذر حفظ تعويض الموظف الشهري. راجع بيانات العقد وحاول مرة أخرى.';
  }
  if (lower.contains('quantity cannot be negative') ||
      lower.contains('quantity must be')) {
    return 'كمية الإنتاج يجب أن تكون قيمة موجبة.';
  }
  if (lower.contains('resolved unit rate')) {
    return 'لا يجوز إدخال سعر الوحدة يدويًا؛ يستخدم النظام السعر الرسمي للموظف.';
  }
  if (lower.contains('employee was not found')) {
    return 'الموظف غير موجود.';
  }
  if (lower.contains('customer was not found')) {
    return 'العميل غير موجود.';
  }
  if (lower.contains('inactive or archived customers')) {
    return 'العميل غير نشط ولا يمكن اعتماد دفعة له.';
  }
  if (lower.contains('customer payment amount must be greater')) {
    return 'مبلغ دفعة العميل يجب أن يكون أكبر من صفر.';
  }
  if (lower.contains('overpayment') || lower.contains('exceeds the remaining balance')) {
    return 'المبلغ المدفوع يتجاوز الرصيد المستحق.';
  }
  if (lower.contains('idempotencykey is required')) {
    return 'تعذر تحديد هوية العملية لمنع التكرار.';
  }
  if (lower.contains('already exists')) {
    return 'السجل موجود مسبقًا ولا يمكن تكراره.';
  }
  if (lower.contains('conflict') || lower.contains('treat')) {
    return 'تعارضت البيانات مع نسخة الخادم الأحدث.';
  }
  if (lower.contains('successfully') || lower.contains('created')) {
    return 'تمت العملية بنجاح.';
  }
  if (RegExp(r'[A-Za-z]').hasMatch(text)) {
    return 'تعذر تنفيذ العملية. راجع البيانات وحاول مرة أخرى.';
  }
  return text;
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

bool isNetworkSaveError(Object? error) {
  if (error is TimeoutException) return true;
  if (error is OperationalApiException) return error.isNetwork;

  final text = error?.toString().toLowerCase() ?? '';
  return text.contains('timeout') ||
      text.contains('socketexception') ||
      text.contains('clientexception') ||
      text.contains('connection refused') ||
      text.contains('connection closed') ||
      text.contains('failed host lookup') ||
      text.contains('network is unreachable');
}
