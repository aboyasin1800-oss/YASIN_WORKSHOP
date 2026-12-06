import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:speech_to_text/speech_recognition_error.dart';
import 'package:speech_to_text/speech_to_text.dart';
import 'package:yasin_workshop_mobile/core/offline/local_sync_store.dart';
import 'package:yasin_workshop_mobile/features/customers/services/customer_piece_batch_offline_service.dart';
import 'package:yasin_workshop_mobile/features/customers/services/customer_piece_voice_service.dart';

void main() {
  group('customer piece Arabic voice input', () {
    test('detects Arabic locales safely', () {
      expect(
        CustomerPieceVoiceService.supportsArabicLocale([
          LocaleName('en_US', 'English'),
          LocaleName('ar-SA', 'Arabic'),
        ]),
        isTrue,
      );

      expect(
        CustomerPieceVoiceService.supportsArabicLocale([
          LocaleName('en_US', 'English'),
        ]),
        isFalse,
      );
    });

    test('maps permission and network failures to Arabic guidance', () {
      final permission = CustomerPieceVoiceService.mapRecognitionError(
        SpeechRecognitionError('error_permission', true),
      );
      final network = CustomerPieceVoiceService.mapRecognitionError(
        SpeechRecognitionError('network_error', true),
      );

      expect(permission, contains('إذن الميكروفون'));
      expect(permission, contains('يدوي'));
      expect(network, contains('الإنترنت'));
      expect(network, contains('يدوي'));
    });

    test('Android manifest declares microphone and speech recognizer', () async {
      final manifest = await File(
        'android/app/src/main/AndroidManifest.xml',
      ).readAsString();

      expect(manifest, contains('android.permission.RECORD_AUDIO'));
      expect(manifest, contains('android.permission.INTERNET'));
      expect(manifest, contains('android.speech.RecognitionService'));
    });

    test('Windows Arabic voice gap is explicit and manual save remains independent', () async {
      CustomerPieceVoiceInitializationResult? voiceResult;
      if (Platform.isWindows) {
        voiceResult = await CustomerPieceVoiceService().initialize();
        expect(
          voiceResult.support,
          CustomerPieceVoiceSupport.unsupportedPlatform,
        );
        expect(voiceResult.message, contains('Windows'));
        expect(voiceResult.message, contains('الإدخال اليدوي'));
      }

      final dbPath = await LocalSqliteStore.createTestDatabasePath();
      final offline = CustomerPieceBatchOfflineService(databasePath: dbPath);
      await offline.clear();

      final batch = await offline.savePieceBatchOffline(
        customerId: 'voice-failure-proof',
        operationDate: DateTime.utc(2026, 12, 6),
        appliedUnitPrice: 5000,
        currency: 'SAR',
        pieces: List.generate(
          20,
          (index) => <String, dynamic>{
            'pieceName': 'قطعة ${index + 1}',
            'pageNumber': 'P-${index + 1}',
          },
        ),
      );

      expect(batch.pieceCount, 20);
      expect(batch.totalAmount, 100000);
      expect(batch.syncState.name, 'pending');

      await offline.close();
      final reopened = CustomerPieceBatchOfflineService(databasePath: dbPath);
      final rows = await reopened.getLocalPieceBatches('voice-failure-proof');
      expect(rows, hasLength(1));
      expect(rows.first.pieces, hasLength(20));
      await reopened.close();

      if (Platform.isWindows) {
        expect(voiceResult, isNotNull);
      }
    });
  });
}
