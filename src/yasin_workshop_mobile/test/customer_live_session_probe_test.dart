import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:yasin_workshop_mobile/core/offline/local_sync_store.dart';

void main() {
  test('customer live session probe', () async {
    configureSqliteForDesktop();
    final dbPath = File('${Directory.systemTemp.path}/yasin_workshop_local.db').path;
    final store = LocalSqliteStore(databasePath: dbPath);

    final raw = await store.readAppSetting('current_user');
    var sessionToken = '';
    if (raw != null) {
      try {
        final value = jsonDecode(raw);
        if (value is Map<String, dynamic>) {
          sessionToken = (value['SessionToken'] ?? value['sessionToken'] ?? '')
              .toString()
              .trim();
        }
      } catch (_) {}
    }

    if (sessionToken.isEmpty) {
      print('CUSTOMER_LIVE_PROBE session=false status=none');
      await store.close();
      return;
    }

    final response = await http
        .get(
          Uri.parse('https://workshop.yasin-systems.com/api/customers'),
          headers: {
            'Authorization': 'Bearer $sessionToken',
          },
        )
        .timeout(const Duration(seconds: 10));

    print('CUSTOMER_LIVE_PROBE session=true status=${response.statusCode}');
    await store.close();
  });
}
