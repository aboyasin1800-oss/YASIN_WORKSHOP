import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:yasin_workshop_mobile/core/app_config.dart';
import 'package:yasin_workshop_mobile/core/auth/auth_session.dart';
import 'package:yasin_workshop_mobile/core/offline/local_sync_store.dart';
import 'package:yasin_workshop_mobile/main.dart';

class _NoNetworkClient extends http.BaseClient {
  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) async {
    return http.StreamedResponse(
      Stream.value(utf8.encode('{}')),
      503,
    );
  }
}

AuthController _controllerForUser(AuthUser user) {
  final store = LocalSessionStore(
    databasePath: 'task15_${user.userName}_${DateTime.now().microsecondsSinceEpoch}.db',
  );
  final controller = AuthController(
    loginService: AuthApiService(
      config: const AppConfig(baseUrl: 'https://localhost:7262'),
      client: _NoNetworkClient(),
    ),
    sessionStore: store,
  );
  controller.currentUser = user;
  controller.isRestoring = false;
  return controller;
}

void main() {
  test('normal session caches customers and revenue without owner elevation',
      () async {
    final dbPath = await LocalSqliteStore.createTestDatabasePath();
    final store = LocalSessionStore(databasePath: dbPath);

    await store.saveUser(const AuthUser(
      id: '22222222-2222-2222-2222-222222222222',
      userName: 'limited-user',
      displayName: 'Limited User',
      isActive: true,
      sessionToken: 'cached-session-token',
      isOwner: false,
      allowedScreenKeys: ['customers', 'revenue'],
    ));

    final restored = await store.restoreUser();

    expect(restored, isNotNull);
    expect(restored!.sessionToken, 'cached-session-token');
    expect(restored.isOwner, isFalse);
    expect(restored.allowedScreenKeys, ['customers', 'revenue']);
    expect(restored.allowedScreenKeys, isNot(contains('settings')));

    await store.close();
  });

  test('owner session caches all six screens', () async {
    final dbPath = await LocalSqliteStore.createTestDatabasePath();
    final store = LocalSessionStore(databasePath: dbPath);

    await store.saveUser(const AuthUser(
      id: '11111111-1111-1111-1111-111111111111',
      userName: 'yasin',
      displayName: 'مدير المعمل',
      isActive: true,
      sessionToken: 'owner-session-token',
      isOwner: true,
      allowedScreenKeys: [
        'customers',
        'employees',
        'suppliers',
        'statements_messages',
        'revenue',
        'settings',
      ],
    ));

    final restored = await store.restoreUser();

    expect(restored!.isOwner, isTrue);
    expect(restored.allowedScreenKeys, hasLength(6));

    await store.close();
  });

  test('logout clears local session and cached screen permissions', () async {
    final dbPath = await LocalSqliteStore.createTestDatabasePath();
    final store = LocalSessionStore(databasePath: dbPath);
    await store.saveUser(const AuthUser(
      id: '22222222-2222-2222-2222-222222222222',
      userName: 'limited-user',
      isActive: true,
      sessionToken: 'logout-session-token',
      allowedScreenKeys: ['customers'],
    ));

    final controller = AuthController(
      loginService: AuthApiService(
        config: const AppConfig(baseUrl: 'https://localhost:7262'),
        client: _NoNetworkClient(),
      ),
      sessionStore: store,
    );
    controller.currentUser = await store.restoreUser();

    await controller.logout();

    expect(controller.currentUser, isNull);
    expect(await store.restoreUser(), isNull);

    controller.dispose();
    await store.close();
  });

  testWidgets('owner sees all six navigation destinations', (tester) async {
    final controller = _controllerForUser(const AuthUser(
      id: '11111111-1111-1111-1111-111111111111',
      userName: 'yasin',
      isActive: true,
      sessionToken: 'owner-session-token',
      isOwner: true,
      allowedScreenKeys: [
        'customers',
        'employees',
        'suppliers',
        'statements_messages',
        'revenue',
        'settings',
      ],
    ))
;

    await tester.pumpWidget(
      MaterialApp(home: FoundationHomeScreen(authController: controller)),
    );
    await tester.pump();

    expect(find.text('العملاء'), findsWidgets);
    expect(find.text('الموظفون'), findsOneWidget);
    expect(find.text('الموردون'), findsOneWidget);
    expect(find.text('الكشوف والرسائل'), findsOneWidget);
    expect(find.text('إيرادات المعمل'), findsOneWidget);
    expect(find.text('الإعدادات'), findsOneWidget);

    controller.dispose();
    await controller.sessionStore.close();
  });

  testWidgets('single customers permission opens customers without NavigationBar',
      (tester) async {
    final controller = _controllerForUser(const AuthUser(
      id: '33333333-3333-3333-3333-333333333333',
      userName: 'customers-only',
      isActive: true,
      sessionToken: 'customers-only-token',
      isOwner: false,
      allowedScreenKeys: ['customers'],
    ));

    await tester.pumpWidget(
      MaterialApp(home: FoundationHomeScreen(authController: controller)),
    );
    await tester.pump();

    expect(tester.takeException(), isNull);
    expect(find.byType(NavigationBar), findsNothing);
    expect(find.byType(CustomerModuleView), findsOneWidget);

    controller.dispose();
    await controller.sessionStore.close();
  });

  testWidgets('two permissions use NavigationBar normally', (tester) async {
    final controller = _controllerForUser(const AuthUser(
      id: '44444444-4444-4444-4444-444444444444',
      userName: 'two-screens',
      isActive: true,
      sessionToken: 'two-screens-token',
      isOwner: false,
      allowedScreenKeys: ['customers', 'revenue'],
    ));

    await tester.pumpWidget(
      MaterialApp(home: FoundationHomeScreen(authController: controller)),
    );
    await tester.pump();

    expect(tester.takeException(), isNull);
    expect(find.byType(NavigationBar), findsOneWidget);
    expect(find.text('العملاء'), findsWidgets);
    expect(find.text('إيرادات المعمل'), findsOneWidget);

    controller.dispose();
    await controller.sessionStore.close();
  });

  testWidgets('no permissions shows safe Arabic message without Crash',
      (tester) async {
    final controller = _controllerForUser(const AuthUser(
      id: '55555555-5555-5555-5555-555555555555',
      userName: 'no-screens',
      isActive: true,
      sessionToken: 'no-screens-token',
      isOwner: false,
      allowedScreenKeys: const [],
    ));

    await tester.pumpWidget(
      MaterialApp(home: FoundationHomeScreen(authController: controller)),
    );
    await tester.pump();

    expect(tester.takeException(), isNull);
    expect(find.byType(NavigationBar), findsNothing);
    expect(
      find.text('لا توجد شاشات متاحة لهذا الحساب. راجع المدير.'),
      findsOneWidget,
    );

    controller.dispose();
    await controller.sessionStore.close();
  });

  test('offline-restored single-screen session matches the direct branch',
      () async {
    final dbPath = await LocalSqliteStore.createTestDatabasePath();
    final store = LocalSessionStore(databasePath: dbPath);
    await store.saveUser(const AuthUser(
      id: '66666666-6666-6666-6666-666666666666',
      userName: 'offline-single',
      isActive: true,
      sessionToken: 'offline-single-token',
      isOwner: false,
      allowedScreenKeys: ['customers'],
    ));

    final restored = await store.restoreUser();
    expect(restored, isNotNull);
    expect(restored!.isOwner, isFalse);
    expect(restored.allowedScreenKeys, ['customers']);

    await store.close();
  });

  testWidgets('normal user sees only customers and revenue destinations',
      (tester) async {
    final controller = _controllerForUser(const AuthUser(
      id: '22222222-2222-2222-2222-222222222222',
      userName: 'limited-user',
      isActive: true,
      sessionToken: 'limited-session-token',
      isOwner: false,
      allowedScreenKeys: ['customers', 'revenue'],
    ))
;

    await tester.pumpWidget(
      MaterialApp(home: FoundationHomeScreen(authController: controller)),
    );
    await tester.pump();

    expect(find.text('العملاء'), findsWidgets);
    expect(find.text('إيرادات المعمل'), findsOneWidget);
    expect(find.text('الموظفون'), findsNothing);
    expect(find.text('الموردون'), findsNothing);
    expect(find.text('الكشوف والرسائل'), findsNothing);
    expect(find.text('الإعدادات'), findsNothing);

    controller.dispose();
    await controller.sessionStore.close();
  });
}
