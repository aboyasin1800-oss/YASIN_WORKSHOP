import 'dart:io';

import 'package:speech_to_text/speech_recognition_error.dart';
import 'package:speech_to_text/speech_recognition_result.dart';
import 'package:speech_to_text/speech_to_text.dart';

enum CustomerPieceVoiceSupport {
  supported,
  permissionDenied,
  unavailable,
  unsupportedPlatform,
}

class CustomerPieceVoiceInitializationResult {
  const CustomerPieceVoiceInitializationResult({
    required this.support,
    required this.message,
  });

  final CustomerPieceVoiceSupport support;
  final String message;
}

class CustomerPieceVoiceService {
  CustomerPieceVoiceService({SpeechToText? speechToText})
    : _speechToText = speechToText ?? SpeechToText();

  final SpeechToText _speechToText;
  bool _available = false;

  bool get isListening => _speechToText.isListening;
  bool get isNotListening => _speechToText.isNotListening;

  Future<CustomerPieceVoiceInitializationResult> initialize({
    void Function(String status)? onStatus,
    void Function(SpeechRecognitionError error)? onError,
  }) async {
    if (Platform.isWindows) {
      return const CustomerPieceVoiceInitializationResult(
        support: CustomerPieceVoiceSupport.unsupportedPlatform,
        message: 'الإدخال الصوتي العربي غير متاح حاليًا على Windows في هذه النسخة؛ الإدخال اليدوي يبقى متاحًا بالكامل.',
      );
    }

    if (!Platform.isAndroid) {
      return const CustomerPieceVoiceInitializationResult(
        support: CustomerPieceVoiceSupport.unsupportedPlatform,
        message: 'الإدخال الصوتي العربي غير متاح حاليًا على هذه المنصة؛ الإدخال اليدوي يبقى متاحًا بالكامل.',
      );
    }

    try {
      _available = await _speechToText.initialize(
        onStatus: (status) => onStatus?.call(status),
        onError: (error) => onError?.call(error),
      );

      if (!_available) {
        final hasPermission = await _speechToText.hasPermission;
        if (!hasPermission) {
          return const CustomerPieceVoiceInitializationResult(
            support: CustomerPieceVoiceSupport.permissionDenied,
            message: 'تم رفض إذن الميكروفون. فعّل إذن الميكروفون من إعدادات التطبيق أو أدخل البيانات يدويًا.',
          );
        }

        return const CustomerPieceVoiceInitializationResult(
          support: CustomerPieceVoiceSupport.unavailable,
          message: 'خدمة التعرف الصوتي غير متاحة حاليًا على هذا الجهاز. يمكنك إدخال اسم القطعة ورقم الصفحة يدويًا.',
        );
      }

      final locales = await _speechToText.locales();
      final supportsArabic = locales.any((locale) {
        final localeId = locale.localeId.toLowerCase().replaceAll('-', '_');
        return localeId.startsWith('ar');
      });

      if (!supportsArabic) {
        _available = false;
        return const CustomerPieceVoiceInitializationResult(
          support: CustomerPieceVoiceSupport.unavailable,
          message: 'تعرف اللغة العربية غير متوفر في إعدادات التعرف الصوتي لهذا الجهاز. يمكنك الإدخال يدويًا.',
        );
      }

      return const CustomerPieceVoiceInitializationResult(
        support: CustomerPieceVoiceSupport.supported,
        message: 'الإدخال الصوتي العربي متاح. النص الناتج يحتاج إلى مراجعة وتعديله قبل الاعتماد.',
      );
    } catch (_) {
      _available = false;
      return const CustomerPieceVoiceInitializationResult(
        support: CustomerPieceVoiceSupport.unavailable,
        message: 'تعذر تشغيل التعرف الصوتي حاليًا. لم تتأثر الدفعة أو القطع المدخلة؛ استخدم الإدخال اليدوي أو حاول لاحقًا.',
      );
    }
  }

  Future<bool> startListening({
    required void Function(SpeechRecognitionResult result) onResult,
  }) async {
    if (!_available) {
      return false;
    }

    final started = await _speechToText.listen(
      listenOptions: SpeechListenOptions(
        cancelOnError: true,
        partialResults: true,
        onDevice: false,
        listenMode: ListenMode.dictation,
        pauseFor: const Duration(seconds: 2),
        listenFor: const Duration(seconds: 25),
        localeId: 'ar_SA',
      ),
      onResult: onResult,
    );
    return started == true;
  }

  Future<void> stop() async {
    if (_speechToText.isListening) {
      await _speechToText.stop();
    }
  }

  Future<void> cancel() async {
    await _speechToText.cancel();
  }

  static bool supportsArabicLocale(List<LocaleName> locales) {
    return locales.any((locale) {
      final localeId = locale.localeId.toLowerCase().replaceAll('-', '_');
      return localeId.startsWith('ar');
    });
  }

  static String mapRecognitionError(SpeechRecognitionError error) {
    final message = error.errorMsg.toLowerCase();
    if (message.contains('permission') ||
        message.contains('insufficient') ||
        message.contains('denied')) {
      return 'تم رفض إذن الميكروفون أو تعذر الوصول إليه. فعّل الإذن من إعدادات التطبيق أو أدخل البيانات يدويًا.';
    }
    if (message.contains('network') ||
        message.contains('internet') ||
        message.contains('server')) {
      return 'تعذر التعرف الصوتي، ربما انقطع الإنترنت أو خدمة التعرف غير متاحة حاليًا. الإدخال اليدوي ما زال يعمل.';
    }
    if (message.contains('no match') ||
        message.contains('nomatch') ||
        message.contains('not recognized')) {
      return 'لم يتم التعرف على الكلام بوضوح. حاول نطق العربية بوضوح أو عدّل النص يدويًا.';
    }
    return 'تعذر تحويل الصوت إلى نص. لم تتأثر القطع المدخلة؛ راجع الإدخال يدويًا أو حاول مرة أخرى.';
  }
}
