import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;
import 'package:http/io_client.dart';
import 'package:yasin_workshop_mobile/core/app_config.dart';
import 'package:yasin_workshop_mobile/core/offline/local_sync_store.dart';
import 'package:yasin_workshop_mobile/features/employees/employee_financial_dialogs.dart';
import 'package:yasin_workshop_mobile/features/employees/models/employee.dart';
import 'package:yasin_workshop_mobile/features/employees/services/employee_financial_api_service.dart';
import 'package:yasin_workshop_mobile/features/employees/services/employee_financial_offline_service.dart';

void check(bool condition, String label) {
  if (!condition) throw StateError(label);
  debugPrint('T14 PASS $label');
}

Iterable<Widget> widgets() sync* {
  final elements = [WidgetsBinding.instance.rootElement!];
  while (elements.isNotEmpty) {
    final element = elements.removeLast();
    yield element.widget;
    element.visitChildren(elements.add);
  }
}

Future<void> expectText(String fragment) async {
  final deadline = DateTime.now().add(const Duration(seconds: 12));
  while (DateTime.now().isBefore(deadline)) {
    await WidgetsBinding.instance.endOfFrame;
    for (final text in widgets().whereType<Text>()) {
      if (text.data?.contains(fragment) == true) {
        check(true, text.data!);
        return;
      }
    }
  }
  throw StateError('Missing $fragment');
}

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  const base = AppConfig.defaultBackendUrl;
  const database = String.fromEnvironment('T14_DB');
  const user = String.fromEnvironment('T14_USER');
  const queueId = String.fromEnvironment('T14_QUEUE');
  check(base == 'http://127.0.0.1:5200' &&
      RegExp(r'^YASIN_TASK14_HTTP_TEST_[a-f0-9]{32}$').hasMatch(database) &&
      RegExp(r'^t14-[a-f0-9]{16}$').hasMatch(user), 'local test only');
  final identity = jsonDecode((await http.get(Uri.parse('$base/api/identity'))).body);
  check(identity['isAllowed'] == true && identity['databaseName'] == database &&
      identity['serverName'] == r'(localdb)\YasinTask14CorrectionTest_20261222', 'identity');
  final login = await http.post(Uri.parse('$base/api/auth/login'),
      headers: {'Content-Type': 'application/json'},
      body: jsonEncode({'userName': user, 'password': Platform.environment['T14_PASSWORD']}));
  check(login.statusCode == 200, 'login');
  final config = AppConfig(defaultUserName: user, authToken: jsonDecode(login.body)['sessionToken']);
  final api = EmployeeFinancialApiService(config: config);
  final path = '${Directory.systemTemp.path}/task14-${DateTime.now().microsecondsSinceEpoch}.db';
  EmployeeFinancialOfflineService open() => EmployeeFinancialOfflineService(store: LocalSqliteStore(databasePath: path));
  final offline = open();
  Future<Employee> employee(String id) async {
    final response = await http.get(Uri.parse(config.employeeUrl(id)), headers: config.authHeaders);
    final result = Employee.fromJson(jsonDecode(response.body));
    check(result.id == id && result.employeeCode.startsWith('T14-'), 'fixture $id');
    return result;
  }

  Future<void> show(Widget child) async {
    runApp(MaterialApp(key: UniqueKey(), home: Scaffold(body: child)));
    await WidgetsBinding.instance.endOfFrame;
  }

  final positive = await employee(const String.fromEnvironment('T14_PLUS'));
  final negative = await employee(const String.fromEnvironment('T14_MINUS'));
  final queue = await employee(queueId);
  for (final person in [positive, negative]) {
    await show(SingleChildScrollView(child: EmployeeAccountSummary(employee: person, apiService: api, offlineService: offline)));
    await expectText(person == positive ? 'دائن (لصالح الموظف)' : 'مدين (على الموظف)');
    await expectText('الرصيد الإجمالي للحساب: ${person == positive ? 100 : 10}.0 ');
    await show(EmployeeStatementDialog(employee: person, apiService: api));
    for (final month in [12, 11]) {
      widgets().whereType<DropdownButtonFormField<int>>().firstWhere((field) => field.initialValue! <= 12).onChanged!(month);
      await WidgetsBinding.instance.endOfFrame;
      widgets().whereType<FilledButton>().firstWhere((button) => button.onPressed != null).onPressed!();
      final balance = person == positive ? 100 : month == 12 ? -10 : 0;
      await expectText('الرصيد التراكمي حتى نهاية الشهر: $balance');
    }
  }

  final disconnected = IOClient(HttpClient()..findProxy = (_) => 'PROXY 127.0.0.1:1');
  final unavailable = EmployeeFinancialApiService(config: config, client: disconnected);
  await show(SingleChildScrollView(child: EmployeeAccountSummary(employee: negative, apiService: unavailable, offlineService: offline)));
  await expectText('آخر نسخة معتمدة دون اتصال');
  await expectText('مدين (على الموظف)');
  disconnected.close();
  await offline.saveProductionOffline(employeeId: queue.id, operationDate: DateTime.utc(2026, 12, 26), quantity: 3, resolvedUnitRate: 10, createdBy: user);
  await offline.close();
  final reopened = open();
  check((await reopened.getPendingProduction()).length == 1, 'pending after reopen=1');
  Future<int> push() => reopened.pushPendingProduction(baseUrl: base, userName: user, authToken: config.authToken);
  check(await push() == 1 && await push() == 0 && (await reopened.getPendingProduction()).isEmpty, 'push=1 repeat=0 pending=0');
  await reopened.close();
  final statement = await api.fetchStatement(employeeId: queue.id, year: 2026, month: 12);
  check(statement['accountBalance'] == 30, 'synced balance=30');
  debugPrint('T14 COMPLETE');
}