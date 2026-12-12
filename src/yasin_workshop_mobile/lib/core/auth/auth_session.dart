import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:http/http.dart' as http;

import '../app_config.dart';
import '../offline/local_sync_store.dart';
import '../operational_api_error.dart';

class AuthUser {
  const AuthUser({
    required this.id,
    required this.userName,
    this.displayName,
    this.email,
    this.isActive = true,
    this.sessionToken = '',
    this.isOwner = false,
    this.allowedScreenKeys = const [],
  });

  final String id;
  final String userName;
  final String? displayName;
  final String? email;
  final bool isActive;
  final String sessionToken;
  final bool isOwner;
  final List<String> allowedScreenKeys;

  factory AuthUser.fromJson(Map<String, dynamic> json) {
    final rawScreenKeys =
        json['AllowedScreenKeys'] ?? json['allowedScreenKeys'];
    final allowedScreenKeys = rawScreenKeys is List
        ? rawScreenKeys
            .map((key) => key.toString().trim().toLowerCase())
            .where((key) => key.isNotEmpty)
            .toSet()
            .toList(growable: false)
        : const <String>[];

    return AuthUser(
      id: (json['Id'] ?? json['id'] ?? '').toString(),
      userName: (json['UserName'] ?? json['userName'] ?? '').toString(),
      displayName: _stringValue(json['DisplayName'] ?? json['displayName']),
      email: _stringValue(json['Email'] ?? json['email']),
      isActive: json['IsActive'] == true || json['isActive'] == true,
      sessionToken: (json['SessionToken'] ?? json['sessionToken'] ?? '')
          .toString(),
      isOwner: json['IsOwner'] == true || json['isOwner'] == true,
      allowedScreenKeys: allowedScreenKeys,
    );
  }

  AuthUser copyWith({
    String? sessionToken,
    bool? isOwner,
    List<String>? allowedScreenKeys,
  }) {
    return AuthUser(
      id: id,
      userName: userName,
      displayName: displayName,
      email: email,
      isActive: isActive,
      sessionToken: sessionToken ?? this.sessionToken,
      isOwner: isOwner ?? this.isOwner,
      allowedScreenKeys: allowedScreenKeys ?? this.allowedScreenKeys,
    );
  }

  Map<String, dynamic> toJson() => {
        'Id': id,
        'UserName': userName,
        'DisplayName': displayName,
        'Email': email,
        'IsActive': isActive,
        'SessionToken': sessionToken,
        'IsOwner': isOwner,
        'AllowedScreenKeys': allowedScreenKeys,
      };

  static String? _stringValue(Object? value) {
    if (value == null) {
      return null;
    }
    final text = value.toString().trim();
    return text.isEmpty ? null : text;
  }
}

class AuthApiException implements Exception {
  const AuthApiException(this.statusCode, this.message);

  final int statusCode;
  final String message;

  @override
  String toString() => message;
}

class AuthApiService {
  AuthApiService({
    required this.config,
    http.Client? client,
  }) : client = client ?? http.Client();

  final AppConfig config;
  final http.Client client;

  Future<AuthUser> login({
    required String userName,
    required String password,
  }) async {
    try {
      final response = await client
          .post(
            Uri.parse(config.loginUrl),
            headers: const {'Content-Type': 'application/json'},
            body: jsonEncode({
              'UserName': userName.trim(),
              'Password': password,
            }),
          )
          .timeout(const Duration(seconds: 8));

      if (response.statusCode == 401) {
        throw const AuthApiException(
          401,
          'اسم المستخدم أو كلمة المرور غير صحيحة.',
        );
      }
      if (response.statusCode == 403) {
        throw const AuthApiException(403, 'لا تملك صلاحية الدخول إلى النظام.');
      }
      if (response.statusCode < 200 || response.statusCode >= 300) {
        final message = _serverMessage(response.body);
        throw AuthApiException(
          response.statusCode,
          message ?? 'تعذر تسجيل الدخول. حاول مرة أخرى.',
        );
      }

      final decoded = jsonDecode(response.body);
      if (decoded is! Map<String, dynamic>) {
        throw const AuthApiException(
          500,
          'استجابة الخادم لتسجيل الدخول غير صالحة.',
        );
      }

      final user = AuthUser.fromJson(decoded);
      if (user.userName.isEmpty || !user.isActive) {
        throw const AuthApiException(
          401,
          'الحساب غير نشط أو لا يمكن استخدامه الآن.',
        );
      }
      return user;
    } on TimeoutException {
      throw const AuthApiException(
        0,
        'انتهت مهلة الاتصال بالخادم. حاول مرة أخرى.',
      );
    } on http.ClientException {
      throw const AuthApiException(
        0,
        'تعذر الاتصال بالخادم. تحقق من الشبكة وحاول مرة أخرى.',
      );
    } on AuthApiException {
      rethrow;
    } catch (_) {
      throw const AuthApiException(
        0,
        'تعذر تسجيل الدخول بسبب مشكلة اتصال أو استجابة غير صالحة.',
      );
    }
  }

  Future<AuthUser> refreshSession({
    required String sessionToken,
  }) async {
    try {
      final response = await client
          .get(
            Uri.parse('${config.baseUrl}/api/auth/session'),
            headers: {
              'Authorization': 'Bearer $sessionToken',
            },
          )
          .timeout(const Duration(seconds: 8));

      if (response.statusCode == 401) {
        throw const AuthApiException(401, 'انتهت الجلسة أو تم تعطيل الحساب.');
      }
      if (response.statusCode == 403) {
        throw const AuthApiException(403, 'لا تملك صلاحية الدخول إلى النظام.');
      }
      if (response.statusCode < 200 || response.statusCode >= 300) {
        throw AuthApiException(
          response.statusCode,
          _serverMessage(response.body) ?? 'تعذر تحديث الجلسة والصلاحيات.',
        );
      }

      final decoded = jsonDecode(response.body);
      if (decoded is! Map<String, dynamic>) {
        throw const AuthApiException(
          500,
          'استجابة الخادم لتحديث الجلسة غير صالحة.',
        );
      }

      final user = AuthUser.fromJson(decoded).copyWith(sessionToken: sessionToken);
      if (user.userName.isEmpty || !user.isActive) {
        throw const AuthApiException(401, 'الحساب غير نشط أو لا يمكن استخدامه الآن.');
      }
      return user;
    } on TimeoutException {
      throw const AuthApiException(0, 'تعذر تحديث الجلسة بسبب انقطاع الاتصال.');
    } on http.ClientException {
      throw const AuthApiException(0, 'تعذر تحديث الجلسة بسبب انقطاع الاتصال.');
    } on AuthApiException {
      rethrow;
    } catch (_) {
      throw const AuthApiException(0, 'تعذر تحديث الجلسة بسبب مشكلة اتصال.');
    }
  }

  Future<void> logout({required String sessionToken}) async {
    if (sessionToken.isEmpty) {
      return;
    }

    try {
      await client
          .post(
            Uri.parse('${config.baseUrl}/api/auth/logout'),
            headers: {
              'Authorization': 'Bearer $sessionToken',
              'Content-Type': 'application/json',
            },
          )
          .timeout(const Duration(seconds: 4));
    } catch (_) {
      // Local logout is authoritative for the app and remains usable offline.
    }
  }

  String? _serverMessage(String body) {
    try {
      final decoded = jsonDecode(body);
      if (decoded is Map<String, dynamic>) {
        final message = decoded['message'] ?? decoded['Message'];
        if (message != null && message.toString().trim().isNotEmpty) {
          return message.toString().trim();
        }
      }
    } catch (_) {}
    return null;
  }
}

class LocalSessionStore {
  LocalSessionStore({
    LocalSqliteStore? store,
    String? databasePath,
  }) : store = store ?? LocalSqliteStore(databasePath: databasePath);

  final LocalSqliteStore store;

  static const _sessionKey = 'current_user';

  Future<void> saveUser(AuthUser user) async {
    await store.saveAppSetting(_sessionKey, jsonEncode(user.toJson()));
  }

  Future<AuthUser?> restoreUser() async {
    final raw = await store.readAppSetting(_sessionKey);
    if (raw == null || raw.trim().isEmpty) {
      return null;
    }

    try {
      final decoded = jsonDecode(raw);
      if (decoded is! Map<String, dynamic>) {
        await clear();
        return null;
      }

      final user = AuthUser.fromJson(decoded);
      if (user.userName.isEmpty || !user.isActive) {
        await clear();
        return null;
      }
      return user;
    } catch (_) {
      await clear();
      return null;
    }
  }

  Future<void> clear() async {
    await store.deleteAppSetting(_sessionKey);
  }

  Future<void> close() async {
    await store.close();
  }
}

class AuthController extends ChangeNotifier {
  AuthController({
    required this.loginService,
    required this.sessionStore,
  }) {
    OperationalApiException.registerUnauthorizedHandler(handleUnauthorized);
  }

  final AuthApiService loginService;
  final LocalSessionStore sessionStore;

  AuthUser? currentUser;
  bool isRestoring = true;
  bool isLoggingIn = false;
  String? errorMessage;

  @override
  void dispose() {
    OperationalApiException.clearUnauthorizedHandler();
    super.dispose();
  }

  Future<void> restoreSession() async {
    isRestoring = true;
    errorMessage = null;
    notifyListeners();

    try {
      currentUser = await sessionStore.restoreUser();
      if (currentUser != null && currentUser!.sessionToken.isNotEmpty) {
        try {
          final refreshed = await loginService.refreshSession(
            sessionToken: currentUser!.sessionToken,
          );
          await sessionStore.saveUser(refreshed);
          currentUser = refreshed;
        } on AuthApiException catch (error) {
          if (error.statusCode == 401 || error.statusCode == 403) {
            await sessionStore.clear();
            currentUser = null;
          }
        }
      }
    } catch (_) {
      currentUser = null;
      errorMessage = 'تعذر استعادة الجلسة المحلية.';
    } finally {
      isRestoring = false;
      notifyListeners();
    }
  }

  Future<void> refreshSession() async {
    final user = currentUser;
    if (user == null || user.sessionToken.isEmpty) {
      return;
    }

    try {
      final refreshed = await loginService.refreshSession(
        sessionToken: user.sessionToken,
      );
      await sessionStore.saveUser(refreshed);
      currentUser = refreshed;
      notifyListeners();
    } on AuthApiException catch (error) {
      if (error.statusCode == 401 || error.statusCode == 403) {
        await sessionStore.clear();
        currentUser = null;
        errorMessage = 'انتهت الجلسة أو تم تعطيل الحساب.';
        notifyListeners();
      }
    }
  }

  Future<bool> login({
    required String userName,
    required String password,
  }) async {
    if (isLoggingIn) {
      return false;
    }

    isLoggingIn = true;
    errorMessage = null;
    notifyListeners();

    try {
      final user = await loginService.login(
        userName: userName,
        password: password,
      );
      await sessionStore.saveUser(user);
      currentUser = user;
      notifyListeners();
      return true;
    } on AuthApiException catch (error) {
      if (error.statusCode == 401) {
        await sessionStore.clear();
        currentUser = null;
      }
      errorMessage = error.message;
      return false;
    } catch (_) {
      errorMessage = 'تعذر تسجيل الدخول. حاول مرة أخرى.';
      return false;
    } finally {
      isLoggingIn = false;
      notifyListeners();
    }
  }

  Future<void> handleUnauthorized() async {
    await sessionStore.clear();
    currentUser = null;
    isLoggingIn = false;
    errorMessage = 'انتهت الجلسة أو لم يتم تسجيل الدخول.';
    notifyListeners();
  }

  Future<void> logout() async {
    final sessionToken = currentUser?.sessionToken ?? '';
    await sessionStore.clear();
    currentUser = null;
    errorMessage = null;
    notifyListeners();

    await loginService.logout(sessionToken: sessionToken);
  }
}
