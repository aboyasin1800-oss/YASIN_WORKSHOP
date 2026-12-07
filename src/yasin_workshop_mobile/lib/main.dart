import 'package:flutter/material.dart';
import 'package:flutter_localizations/flutter_localizations.dart';

import 'core/app_config.dart';
import 'core/auth/auth_session.dart';
import 'core/offline/local_sync_store.dart';
import 'features/auth/login_screen.dart';
import 'features/customers/models/customer.dart';
import 'features/customers/customer_piece_batches_dialog.dart';
import 'features/customers/customer_add_payment_screen.dart';
import 'features/customers/customer_pieces_screen.dart';
import 'features/revenue/revenue_summary_screen.dart';
import 'features/customers/services/customer_api_service.dart';
import 'features/customers/services/customer_monthly_price_offline_service.dart';
import 'features/customers/services/customer_piece_batch_offline_service.dart';
import 'features/customers/services/customer_offline_service.dart';
import 'features/customers/services/customer_payment_offline_service.dart';
import 'features/employees/models/employee.dart';
import 'features/employees/services/employee_api_service.dart';
import 'features/employees/services/employee_financial_api_service.dart';
import 'features/employees/services/employee_financial_offline_service.dart';
import 'features/employees/services/employee_offline_service.dart';
import 'features/employees/employee_financial_dialogs.dart';
import 'features/suppliers/services/supplier_api_service.dart';
import 'features/suppliers/services/supplier_offline_service.dart';
import 'features/suppliers/supplier_module.dart';
import 'features/statements/statements_api_service.dart';
import 'features/statements/statement_module.dart';
import 'features/messaging/messaging_api_service.dart';
import 'features/messaging/messaging_module.dart';
import 'features/settings/settings_api_service.dart';
import 'features/settings/settings_module.dart';

void main() {
  configureSqliteForDesktop();
  runApp(const YasinWorkshopApp());
}

class YasinWorkshopApp extends StatefulWidget {
  const YasinWorkshopApp({
    super.key,
    this.authController,
  });

  final AuthController? authController;

  @override
  State<YasinWorkshopApp> createState() => _YasinWorkshopAppState();
}

class _YasinWorkshopAppState extends State<YasinWorkshopApp> {
  late final AuthController _authController;

  @override
  void initState() {
    super.initState();
    if (widget.authController != null) {
      _authController = widget.authController!;
    } else {
      final sessionStore = LocalSessionStore();
      _authController = AuthController(
        loginService: AuthApiService(
          config: const AppConfig(),
        ),
        sessionStore: sessionStore,
      );
      _authController.restoreSession();
    }
  }

  @override
  void dispose() {
    _authController.sessionStore.close();
    _authController.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'معمل ياسين',
      debugShowCheckedModeBanner: false,
      locale: const Locale('ar'),
      supportedLocales: const [Locale('ar')],
      localizationsDelegates: const [
        GlobalMaterialLocalizations.delegate,
        GlobalWidgetsLocalizations.delegate,
        GlobalCupertinoLocalizations.delegate,
      ],
      theme: ThemeData(
        useMaterial3: true,
        brightness: Brightness.light,
        colorScheme: ColorScheme.fromSeed(seedColor: const Color(0xFF1E5F74)),
        textTheme: ThemeData.light().textTheme.apply(fontFamily: 'Roboto'),
      ),
      darkTheme: ThemeData(
        useMaterial3: true,
        brightness: Brightness.dark,
        colorScheme: ColorScheme.fromSeed(
          seedColor: const Color(0xFF1E5F74),
          brightness: Brightness.dark,
        ),
        textTheme: ThemeData.dark().textTheme.apply(fontFamily: 'Roboto'),
      ),
      themeMode: ThemeMode.system,
      home: AnimatedBuilder(
        animation: _authController,
        builder: (context, _) {
          if (_authController.isRestoring) {
            return const Scaffold(
              body: Center(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    CircularProgressIndicator(),
                    SizedBox(height: 16),
                    Text('جارٍ استعادة الجلسة...'),
                  ],
                ),
              ),
            );
          }

          if (_authController.currentUser == null) {
            return LoginScreen(authController: _authController);
          }

          return FoundationHomeScreen(authController: _authController);
        },
      ),
    );
  }
}

class FoundationHomeScreen extends StatefulWidget {
  const FoundationHomeScreen({
    super.key,
    required this.authController,
  });

  final AuthController authController;

  @override
  State<FoundationHomeScreen> createState() => _FoundationHomeScreenState();
}

class _FoundationHomeScreenState extends State<FoundationHomeScreen> {
  int _selectedIndex = 0;
  late final AppConfig _authenticatedConfig = AppConfig(
    defaultUserName:
        widget.authController.currentUser?.userName ?? '',
  );
  late final CustomerApiService _customerApiService = CustomerApiService(
    config: _authenticatedConfig,
  );
  late final EmployeeApiService _employeeApiService = EmployeeApiService(
    config: _authenticatedConfig,
  );
  late final EmployeeFinancialApiService _employeeFinancialApiService =
      EmployeeFinancialApiService(
    config: _authenticatedConfig,
  );
  late final SupplierApiService _supplierApiService = SupplierApiService(
    config: _authenticatedConfig,
  );
  late final SupplierOfflineService _supplierOfflineService =
      SupplierOfflineService();
  late final StatementsApiService _statementsApiService =
      StatementsApiService(config: _authenticatedConfig);
  late final MessagingApiService _messagingApiService =
      MessagingApiService(config: _authenticatedConfig);
  late final SettingsApiService _settingsApiService =
      SettingsApiService(config: _authenticatedConfig);

  @override
  Widget build(BuildContext context) {
    final pages = <Widget>[
      CustomerModuleView(
        key: _customerModuleKey,
        apiService: _customerApiService,
      ),
      EmployeeModuleView(
        key: _employeeModuleKey,
        apiService: _employeeApiService,
        financialApiService: _employeeFinancialApiService,
        baseUrl: _authenticatedConfig.baseUrl,
        userName: _authenticatedConfig.defaultUserName,
      ),
      SupplierModuleView(
        apiService: _supplierApiService,
        offlineService: _supplierOfflineService,
      ),
      _MessagingAndStatementsView(
        customerApiService: _customerApiService,
        employeeApiService: _employeeApiService,
        supplierApiService: _supplierApiService,
        statementsApiService: _statementsApiService,
        messagingApiService: _messagingApiService,
      ),
      RevenueSummaryScreen(apiService: _customerApiService),
      SettingsModuleView(apiService: _settingsApiService),
    ];

    final destinations = const [
      NavigationDestination(
        icon: Icon(Icons.people_alt_rounded),
        label: 'العملاء',
      ),
      NavigationDestination(icon: Icon(Icons.badge_rounded), label: 'الموظفون'),
      NavigationDestination(
        icon: Icon(Icons.local_shipping_rounded),
        label: 'الموردون',
      ),
      NavigationDestination(
        icon: Icon(Icons.message_rounded),
        label: 'الكشوف والرسائل',
      ),
      NavigationDestination(
        icon: Icon(Icons.trending_up_rounded),
        label: 'إيرادات المعمل',
      ),
      NavigationDestination(
        icon: Icon(Icons.settings_rounded),
        label: 'الإعدادات',
      ),
    ];

    return Scaffold(
      appBar: AppBar(
        title: const Text('معمل ياسين'),
        centerTitle: true,
        actions: [
          IconButton(
            onPressed: () {
              switch (_selectedIndex) {
                case 0:
                  _customerModuleKey.currentState?._loadCustomers();
                  break;
                case 1:
                  _employeeModuleKey.currentState?._loadEmployees();
                  break;
                default:
                  break;
              }
            },
            icon: const Icon(Icons.refresh),
            tooltip: 'تحديث',
          ),
          IconButton(
            onPressed: () => widget.authController.logout(),
            icon: const Icon(Icons.logout_rounded),
            tooltip: 'تسجيل الخروج',
          ),
        ],
      ),
      body: IndexedStack(index: _selectedIndex, children: pages),
      bottomNavigationBar: NavigationBar(
        selectedIndex: _selectedIndex,
        onDestinationSelected: (index) =>
            setState(() => _selectedIndex = index),
        destinations: destinations,
      ),
    );
  }

  final GlobalKey<CustomerModuleViewState> _customerModuleKey = GlobalKey();
  final GlobalKey<EmployeeModuleViewState> _employeeModuleKey = GlobalKey();
}

class _MessagingAndStatementsView extends StatelessWidget {
  const _MessagingAndStatementsView({
    required this.customerApiService,
    required this.employeeApiService,
    required this.supplierApiService,
    required this.statementsApiService,
    required this.messagingApiService,
  });

  final CustomerApiService customerApiService;
  final EmployeeApiServiceContract employeeApiService;
  final SupplierApiService supplierApiService;
  final StatementsApiService statementsApiService;
  final MessagingApiService messagingApiService;

  @override
  Widget build(BuildContext context) {
    return DefaultTabController(
      length: 2,
      child: Scaffold(
        appBar: AppBar(
          toolbarHeight: 0,
          bottom: const TabBar(
            tabs: [
              Tab(text: 'الكشوف'),
              Tab(text: 'الرسائل'),
            ],
          ),
        ),
        body: TabBarView(
          children: [
            StatementModuleView(
              customerApiService: customerApiService,
              employeeApiService: employeeApiService,
              supplierApiService: supplierApiService,
              statementsApiService: statementsApiService,
              messagingApiService: messagingApiService,
            ),
            MessagingModuleView(apiService: messagingApiService),
          ],
        ),
      ),
    );
  }
}

class CustomerModuleView extends StatefulWidget {
  const CustomerModuleView({
    super.key,
    required this.apiService,
    this.offlineService,
  });

  final CustomerApiService apiService;
  final CustomerOfflineService? offlineService;

  @override
  State<CustomerModuleView> createState() => CustomerModuleViewState();
}

class CustomerModuleViewState extends State<CustomerModuleView> {
  final _searchController = TextEditingController();
  late final CustomerOfflineService _customerOfflineService =
      widget.offlineService ??
      CustomerOfflineService(databasePath: 'yasin_workshop_customer_local.db');
  late final CustomerPieceBatchOfflineService _pieceBatchOfflineService =
      CustomerPieceBatchOfflineService(databasePath: 'yasin_workshop_customer_local.db');
  late final CustomerPaymentOfflineService _paymentOfflineService =
      CustomerPaymentOfflineService(store: LocalSqliteStore(databasePath: 'yasin_workshop_customer_local.db'));

  bool _isLoading = true;
  String? _errorMessage;
  List<Customer> _customers = const [];

  @override
  void initState() {
    super.initState();
    _loadCustomers();
  }

  @override
  void dispose() {
    _searchController.dispose();
    super.dispose();
  }

  Future<void> _loadCustomers({String? search}) async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });

    try {
      final customers = await widget.apiService.fetchCustomers(search: search);
      if (!mounted) {
        return;
      }
      setState(() {
        _customers = customers;
        _isLoading = false;
      });
    } catch (error) {
      debugPrint('CUSTOMER_LOAD_ERROR:$error');
      try {
        final offlineCustomers = await _customerOfflineService
            .getLocalCustomers();
        if (!mounted) {
          return;
        }

        if (offlineCustomers.isNotEmpty) {
          setState(() {
            _customers = offlineCustomers;
            _isLoading = false;
            _errorMessage = null;
          });
          return;
        }

        setState(() {
          _customers = const [];
          _isLoading = false;
          _errorMessage = _friendlyErrorMessage(error);
        });
      } catch (_) {
        debugPrint('CUSTOMER_FALLBACK_ERROR:$error');
        if (!mounted) {
          return;
        }
        setState(() {
          _isLoading = false;
          _errorMessage = _friendlyErrorMessage(error);
        });
      }
    }
  }

  String _friendlyErrorMessage(Object error) {
    final text = error.toString();
    if (text.contains('Exception') ||
        text.contains('HttpException') ||
        text.contains('ClientException')) {
      return 'تعذر الاتصال بالخادم. حاول مرة أخرى.';
    }
    return 'تعذّر تحميل البيانات. حاول مرة أخرى.';
  }

  Future<void> _showEditCustomerDialog(Customer customer) async {
    final result = await showDialog<CustomerDraft>(
      context: context,
      builder: (_) => _CustomerEditorDialog(customer: customer),
    );
    if (result == null) return;

    try {
      final updated = await widget.apiService.updateCustomer(customer.id, result);
      if (!mounted) return;
      setState(() {
        final index = _customers.indexWhere((item) => item.id == customer.id);
        if (index >= 0) _customers[index] = updated;
      });
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('تم تحديث العميل: ${updated.name}')),
      );
    } catch (error) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(_friendlyErrorMessage(error))),
      );
    }
  }

  Future<void> _showMonthlyPriceDialog(Customer customer) async {
    await showDialog<void>(
      context: context,
      builder: (_) => _CustomerMonthlyPriceDialog(
        customer: customer,
        apiService: widget.apiService,
      ),
    );
  }

  Future<void> _showPieceBatchesDialog(Customer customer) async {
    await showDialog<void>(
      context: context,
      barrierDismissible: false,
      builder: (_) => CustomerPieceBatchesDialog(
        customer: customer,
        apiService: widget.apiService,
        offlineService: _pieceBatchOfflineService,
        onSetMonthlyPrice: () => _showMonthlyPriceDialog(customer),
      ),
    );
  }

  Future<void> _openAddCustomerPayment(Customer customer, double remainingBalance) async {
    await Navigator.of(context).push<bool>(
      MaterialPageRoute<bool>(
        builder: (_) => CustomerAddPaymentScreen(
          customer: customer,
          remainingBalance: remainingBalance,
          apiService: widget.apiService,
          offlineService: _paymentOfflineService,
        ),
      ),
    );
  }

  Future<void> _openCustomerPieces(Customer customer) async {
    await Navigator.of(context).push<void>(
      MaterialPageRoute<void>(
        builder: (_) => CustomerPiecesScreen(
          customer: customer,
          apiService: widget.apiService,
          offlineService: _pieceBatchOfflineService,
        ),
      ),
    );
  }

  Future<void> _showStatementDialog(Customer customer) async {
    await showDialog<void>(
      context: context,
      barrierDismissible: false,
      builder: (_) => _CustomerStatementDialog(
        customer: customer,
        apiService: widget.apiService,
      ),
    );
  }

  Future<void> _openCustomerDetails(Customer customer) async {
    await Navigator.of(context).push<void>(
      MaterialPageRoute<void>(
        builder: (_) => CustomerDetailsScreen(
          customer: customer,
          apiService: widget.apiService,
          offlinePieceBatchService: _pieceBatchOfflineService,
          offlinePaymentService: _paymentOfflineService,
          onEdit: () => _showEditCustomerDialog(customer),
          onMonthlyPrice: () => _showMonthlyPriceDialog(customer),
          onPieceBatches: () => _showPieceBatchesDialog(customer),
          onPieces: () => _openCustomerPieces(customer),
          onAddPayment: (remaining) =>
              _openAddCustomerPayment(customer, remaining),
          onStatement: () => _showStatementDialog(customer),
        ),
      ),
    );
  }

  Future<void> _showCreateCustomerDialog() async {
    final result = await showDialog<CustomerDraft>(
      context: context,
      builder: (context) => const _CustomerEditorDialog(),
    );

    if (result == null) {
      return;
    }

    try {
      final created = await widget.apiService.createCustomer(result);
      if (!mounted) {
        return;
      }

      setState(() {
        _customers = [created, ..._customers];
      });
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('تمت إضافة العميل: ${created.name}')),
      );
    } catch (error) {
      final created = await _customerOfflineService.saveCustomerOffline(
        id: 'customer-local-${DateTime.now().microsecondsSinceEpoch}',
        name: result.name,
        contactName: result.contactName,
        phone: result.phone,
        email: result.email,
        relationshipType: result.relationshipType,
        deliveryLocation: result.deliveryLocation,
        status: result.status,
        isArchived: result.isArchived,
        notes: result.notes,
      );

      if (!mounted) {
        return;
      }

      setState(() {
        _customers = [created, ..._customers];
      });
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            'تم حفظ العميل محليًا ومراجعته لاحقًا عند توفر الإنترنت: ${created.name}',
          ),
        ),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      body: SafeArea(
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              TextField(
              controller: _searchController,
              textInputAction: TextInputAction.search,
              onSubmitted: (value) => _loadCustomers(search: value),
              decoration: InputDecoration(
                labelText: 'البحث عن عميل',
                prefixIcon: const Icon(Icons.search_rounded),
                suffixIcon: IconButton(
                  tooltip: 'مسح البحث',
                  onPressed: () {
                    _searchController.clear();
                    _loadCustomers();
                  },
                  icon: const Icon(Icons.clear_rounded),
                ),
              ),
            ),
            const SizedBox(height: 12),
            if (_isLoading)
              const Flexible(child: Center(child: CircularProgressIndicator()))
            else if (_errorMessage != null)
              Flexible(
                child: Center(
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: SingleChildScrollView(
                      child: Column(
                        mainAxisSize: MainAxisSize.min,
                        children: [
                          const Icon(Icons.wifi_off_rounded, size: 40),
                          const SizedBox(height: 12),
                          Text(_errorMessage!, textAlign: TextAlign.center),
                          const SizedBox(height: 16),
                          ElevatedButton.icon(
                            onPressed: _loadCustomers,
                            icon: const Icon(Icons.refresh_rounded),
                            label: const Text('إعادة المحاولة'),
                          ),
                        ],
                      ),
                    ),
                  ),
                ),
              )
            else
              Flexible(
                child: _customers.isEmpty
                    ? const Center(
                        child: Text('لا توجد بيانات عملاء في الخادم الآن.'),
                      )
                    : ListView.separated(
                        itemCount: _customers.length,
                        separatorBuilder: (_, _) => const SizedBox(height: 12),
                        itemBuilder: (context, index) {
                          final customer = _customers[index];
                          return Card(
                            child: ListTile(
                              onTap: () => _openCustomerDetails(customer),
                              title: Text(customer.name),
                              subtitle: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  if (customer.contactName != null)
                                    Text('المتواصل: ${customer.contactName}'),
                                  if (customer.phone != null)
                                    Text('الهاتف: ${customer.phone}'),
                                  if (customer.whatsApp != null)
                                    Text('واتساب: ${customer.whatsApp}'),
                                  Text('الحالة: ${customer.status}'),
                                ],
                              ),
                              trailing: Row(
                                mainAxisSize: MainAxisSize.min,
                                children: [
                                  IconButton(
                                    tooltip: 'تعديل العميل',
                                    onPressed: () =>
                                        _showEditCustomerDialog(customer),
                                    icon: const Icon(Icons.edit_rounded),
                                  ),
                                  PopupMenuButton<String>(
                                    tooltip: 'عمليات العميل',
                                    onSelected: (value) {
                                      switch (value) {
                                        case 'monthly':
                                          _showMonthlyPriceDialog(customer);
                                          break;
                                        case 'piece_batches':
                                          _showPieceBatchesDialog(customer);
                                          break;
                                        case 'statement':
                                          _showStatementDialog(customer);
                                          break;
                                      }
                                    },
                                    itemBuilder: (_) => const [
                                      PopupMenuItem(
                                        value: 'monthly',
                                        child: Text('السعر الشهري'),
                                      ),
                                      PopupMenuItem(
                                        value: 'piece_batches',
                                        child: Text('دفعات القطع'),
                                      ),
                                      PopupMenuItem(
                                        value: 'statement',
                                        child: Text('كشف العميل'),
                                      ),
                                    ],
                                  ),
                                  Chip(
                                    label: Text(
                                      customer.isArchived ? 'مؤرشف' : 'نشط',
                                    ),
                                  ),
                                ],
                              ),
                            ),
                          );
                        },
                      ),
              ),
            const SizedBox(height: 8),
            FloatingActionButton.extended(
              onPressed: _showCreateCustomerDialog,
              icon: const Icon(Icons.person_add_alt_1_rounded),
              label: const Text('عميل جديد'),
            ),
            ],
          ),
        ),
      ),
    );
  }
}

class EmployeeModuleView extends StatefulWidget {
  const EmployeeModuleView({
    super.key,
    required this.apiService,
    this.financialApiService,
    this.offlineService,
    this.baseUrl = 'http://127.0.0.1:5200',
    this.userName = 'customer-sync-proof-user',
  });

  final EmployeeApiServiceContract apiService;
  final EmployeeFinancialApiService? financialApiService;
  final EmployeeOfflineService? offlineService;
  final String baseUrl;
  final String userName;

  @override
  State<EmployeeModuleView> createState() => EmployeeModuleViewState();
}

class EmployeeModuleViewState extends State<EmployeeModuleView> {
  late final EmployeeOfflineService _offlineService =
      widget.offlineService ?? EmployeeOfflineService();
  late final EmployeeFinancialOfflineService _financialOfflineService =
      EmployeeFinancialOfflineService();
  bool _isLoading = true;
  String? _errorMessage;
  List<Employee> _employees = const [];
  final Set<String> _pendingSyncEmployeeIds = <String>{};

  @override
  void initState() {
    super.initState();
    _loadEmployees();
  }

  Future<void> _loadEmployees() async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });

    try {
      final employees = await widget.apiService.fetchEmployees();
      if (!mounted) {
        return;
      }
      setState(() {
        _employees = employees;
        _isLoading = false;
      });

      await _offlineService.pushPendingEmployees(
        baseUrl: widget.baseUrl,
        userName: widget.userName,
      );
      await _offlineService.pullEmployees(
        baseUrl: widget.baseUrl,
        userName: widget.userName,
      );
      await _financialOfflineService.pushPendingProduction(
        baseUrl: widget.baseUrl,
        userName: widget.userName,
      );
      await _financialOfflineService.pushPendingExpenses(
        baseUrl: widget.baseUrl,
        userName: widget.userName,
      );
      final remainingOperations =
          await _offlineService.getPendingOperations();
      if (!mounted) return;
      setState(() {
        _pendingSyncEmployeeIds
          ..clear()
          ..addAll(
            remainingOperations.map((operation) => operation.entityId),
          );
      });
    } catch (error) {
      try {
        final localEmployees = await _offlineService.getLocalEmployees();
        final pendingOperations =
            await _offlineService.getPendingOperations();
        if (!mounted) return;
        setState(() {
          _employees = localEmployees;
          _pendingSyncEmployeeIds
            ..clear()
            ..addAll(pendingOperations.map((operation) => operation.entityId));
          _isLoading = false;
          _errorMessage = localEmployees.isEmpty
              ? _friendlyErrorMessage(error)
              : null;
        });
        return;
      } catch (_) {}
      if (!mounted) return;
      setState(() {
        _isLoading = false;
        _errorMessage = _friendlyErrorMessage(error);
      });
    }
  }

  String _friendlyErrorMessage(Object error) {
    final text = error.toString();
    if (text.contains('Exception') ||
        text.contains('HttpException') ||
        text.contains('ClientException')) {
      return 'تعذر الاتصال بالخادم. حاول مرة أخرى.';
    }
    return 'تعذّر تحميل البيانات. حاول مرة أخرى.';
  }

  Future<void> _showCreateEmployeeDialog() async {
    final result = await showDialog<EmployeeDraft>(
      context: context,
      builder: (context) => EmployeeEditorDialog(
        apiService: widget.apiService,
        mode: EmployeeEditorMode.create,
      ),
    );

    if (result == null) {
      return;
    }

    try {
      final created = await widget.apiService.createEmployee(result);
      if (!mounted) {
        return;
      }
      setState(() {
        _employees = [created, ..._employees];
      });
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('تمت إضافة الموظف: ${created.name}')),
      );
    } catch (error) {
      try {
        final localEmployee =
            await _offlineService.saveEmployeeOffline(result);
        if (!mounted) return;
        setState(() {
          _employees = [localEmployee, ..._employees];
          _pendingSyncEmployeeIds.add(localEmployee.id);
        });
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            content: Text(
              'تم حفظ الموظف محليًا وبانتظار المزامنة: ${localEmployee.name}',
            ),
          ),
        );
      } catch (_) {
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text('تعذر حفظ الموظف حالياً.')),
        );
      }
    }
  }

  Future<void> _showProductionDialog(Employee employee) async {
    final financialApiService = widget.financialApiService;
    if (financialApiService == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('خدمة العمليات المالية غير متاحة في هذا الاختبار.')),
      );
      return;
    }

    final saved = await showDialog<bool>(
      context: context,
      builder: (_) => EmployeeProductionDialog(
        employee: employee,
        apiService: financialApiService,
        offlineService: _financialOfflineService,
      ),
    );
    if (saved == true && mounted) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('تم حفظ إنتاج ${employee.name}.')),
      );
    }
  }

  Future<void> _showExpenseDialog(Employee employee) async {
    final financialApiService = widget.financialApiService;
    if (financialApiService == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('خدمة العمليات المالية غير متاحة في هذا الاختبار.')),
      );
      return;
    }

    final saved = await showDialog<bool>(
      context: context,
      builder: (_) => EmployeeExpenseDialog(
        employee: employee,
        apiService: financialApiService,
        offlineService: _financialOfflineService,
      ),
    );
    if (saved == true && mounted) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('تم حفظ مصروف ${employee.name}.')),
      );
    }
  }

  Future<void> _showCompensationDialog(Employee employee) async {
    final financialApiService = widget.financialApiService;
    if (financialApiService == null) return;
    final saved = await showDialog<bool>(
      context: context,
      builder: (_) => EmployeeCompensationDialog(
        employee: employee,
        apiService: financialApiService,
      ),
    );
    if (saved == true && mounted) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('تم حفظ التعويض الشهري لـ ${employee.name}.')),
      );
    }
  }

  Future<void> _showSettlementDialog(Employee employee) async {
    final financialApiService = widget.financialApiService;
    if (financialApiService == null) return;
    final saved = await showDialog<bool>(
      context: context,
      builder: (_) => EmployeeSettlementDialog(
        employee: employee,
        apiService: financialApiService,
      ),
    );
    if (saved == true && mounted) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('تم حفظ تسوية ${employee.name}.')),
      );
    }
  }

  Future<void> _showExpenseCorrectionDialog(Employee employee) async {
    final financialApiService = widget.financialApiService;
    if (financialApiService == null) return;
    await showDialog<void>(
      context: context,
      builder: (_) => EmployeeExpenseCorrectionDialog(
        employee: employee,
        apiService: financialApiService,
      ),
    );
  }

  Future<void> _openEmployeeDetails(Employee employee) async {
    await Navigator.of(context).push<void>(
      MaterialPageRoute<void>(
        builder: (_) => EmployeeDetailsScreen(
          employee: employee,
          apiService: widget.apiService,
          financialApiService: widget.financialApiService,
          onEdit: () => _showEditEmployeeDialog(employee),
          onProduction: () => _showProductionDialog(employee),
          onExpense: () => _showExpenseDialog(employee),
          onCompensation: () => _showCompensationDialog(employee),
          onCorrection: () => _showExpenseCorrectionDialog(employee),
          onSettlement: () => _showSettlementDialog(employee),
          onStatement: () => _showStatementDialog(employee),
        ),
      ),
    );
  }

  Future<void> _showStatementDialog(Employee employee) async {
    final financialApiService = widget.financialApiService;
    if (financialApiService == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('خدمة الكشوف غير متاحة في هذا الاختبار.')),
      );
      return;
    }

    await showDialog<void>(
      context: context,
      builder: (_) => EmployeeStatementDialog(
        employee: employee,
        apiService: financialApiService,
      ),
    );
  }

  Future<void> _showEditEmployeeDialog(Employee employee) async {
    final result = await showDialog<EmployeeDraft>(
      context: context,
      builder: (context) => EmployeeEditorDialog(
        apiService: widget.apiService,
        mode: EmployeeEditorMode.edit,
        employee: employee,
      ),
    );

    if (result == null) {
      return;
    }

    try {
      final updated = await widget.apiService.updateEmployee(
        employee.id,
        result,
      );
      if (!mounted) {
        return;
      }
      setState(() {
        final index = _employees.indexWhere((item) => item.id == employee.id);
        if (index >= 0) {
          _employees[index] = updated;
        }
      });
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('تم تحديث الموظف: ${updated.name}')),
      );
    } catch (error) {
      if (!mounted) {
        return;
      }
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('تعذر تحديث بيانات الموظف.')),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    return SafeArea(
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Card(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: const [
                    Text(
                      'إدارة الموظفين',
                      style: TextStyle(
                        fontSize: 20,
                        fontWeight: FontWeight.bold,
                      ),
                    ),
                    SizedBox(height: 8),
                    Row(
                      children: [
                        Icon(Icons.badge_outlined),
                        SizedBox(width: 12),
                        Expanded(child: Text('العقد الحقيقي: /api/employees')),
                      ],
                    ),
                  ],
                ),
              ),
            ),
            const SizedBox(height: 16),
            if (_isLoading)
              const Expanded(child: Center(child: CircularProgressIndicator()))
            else if (_errorMessage != null)
              Expanded(
                child: Center(
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      children: [
                        const Icon(Icons.wifi_off_rounded, size: 40),
                        const SizedBox(height: 12),
                        Text(_errorMessage!, textAlign: TextAlign.center),
                        const SizedBox(height: 16),
                        ElevatedButton.icon(
                          onPressed: _loadEmployees,
                          icon: const Icon(Icons.refresh_rounded),
                          label: const Text('إعادة المحاولة'),
                        ),
                      ],
                    ),
                  ),
                ),
              )
            else
              Expanded(
                child: _employees.isEmpty
                    ? const Center(
                        child: Text('لا توجد موظفين في الخادم الآن.'),
                      )
                    : ListView.separated(
                        itemCount: _employees.length,
                        separatorBuilder: (context, index) =>
                            const SizedBox(height: 12),
                        itemBuilder: (context, index) {
                          final employee = _employees[index];
                          return Card(
                            child: ListTile(
                              onTap: () => _openEmployeeDetails(employee),
                              title: Text(employee.name),
                              subtitle: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  if (employee.employeeCode.isNotEmpty)
                                    Text(
                                      'رمز الموظف: ${employee.employeeCode}',
                                    ),
                                  if (employee.phone != null)
                                    Text('الهاتف: ${employee.phone}'),
                                  if (employee.email != null)
                                    Text('البريد: ${employee.email}'),
                                  Text('الحالة: ${employee.status}'),
                                  Text('النوع: ${employee.employeeType}'),
                                ],
                              ),
                              trailing: Row(
                                mainAxisSize: MainAxisSize.min,
                                children: [
                                  IconButton(
                                    onPressed: () =>
                                        _showEditEmployeeDialog(employee),
                                    icon: const Icon(Icons.edit),
                                    tooltip: 'تعديل',
                                  ),
                                  PopupMenuButton<String>(
                                    tooltip: 'عمليات الموظف',
                                    onSelected: (value) {
                                      switch (value) {
                                        case 'production':
                                          _showProductionDialog(employee);
                                          break;
                                        case 'expense':
                                          _showExpenseDialog(employee);
                                          break;
                                        case 'compensation':
                                          _showCompensationDialog(employee);
                                          break;
                                        case 'correction':
                                          _showExpenseCorrectionDialog(employee);
                                          break;
                                        case 'settlement':
                                          _showSettlementDialog(employee);
                                          break;
                                        case 'statement':
                                          _showStatementDialog(employee);
                                          break;
                                      }
                                    },
                                    itemBuilder: (_) => const [
                                      PopupMenuItem(
                                        value: 'production',
                                        child: Text('إنتاج يومي'),
                                      ),
                                      PopupMenuItem(
                                        value: 'expense',
                                        child: Text('مصروف/سحب'),
                                      ),
                                      PopupMenuItem(
                                        value: 'compensation',
                                        child: Text('تعويض شهري'),
                                      ),
                                      PopupMenuItem(
                                        value: 'correction',
                                        child: Text('تصحيح مصروف'),
                                      ),
                                      PopupMenuItem(
                                        value: 'settlement',
                                        child: Text('تسوية الموظف'),
                                      ),
                                      PopupMenuItem(
                                        value: 'statement',
                                        child: Text('كشف الموظف'),
                                      ),
                                    ],
                                  ),
                                  if (_pendingSyncEmployeeIds.contains(employee.id))
                                    const Chip(
                                      label: Text('بانتظار المزامنة'),
                                    ),
                                  Chip(
                                    label: Text(
                                      employee.isArchived ? 'مؤرشف' : 'نشط',
                                    ),
                                  ),
                                ],
                              ),
                            ),
                          );
                        },
                      ),
              ),
            const SizedBox(height: 8),
            FloatingActionButton.extended(
              onPressed: _showCreateEmployeeDialog,
              icon: const Icon(Icons.person_add_alt_1_rounded),
              label: const Text('موظف جديد'),
            ),
          ],
        ),
      ),
    );
  }
}

enum EmployeeEditorMode { create, edit }

class EmployeeEditorDialog extends StatefulWidget {
  const EmployeeEditorDialog({
    super.key,
    required this.apiService,
    required this.mode,
    this.employee,
  });

  final EmployeeApiServiceContract apiService;
  final EmployeeEditorMode mode;
  final Employee? employee;

  @override
  State<EmployeeEditorDialog> createState() => _EmployeeEditorDialogState();
}

class _EmployeeEditorDialogState extends State<EmployeeEditorDialog> {
  final _employeeCodeFocus = FocusNode();
  final _nameFocus = FocusNode();
  final _phoneFocus = FocusNode();
  final _whatsAppFocus = FocusNode();
  final _emailFocus = FocusNode();
  final _employeeTypeFocus = FocusNode();
  final _statusFocus = FocusNode();
  final _notesFocus = FocusNode();
  final _pieceUnitRateFocus = FocusNode();
  final _formKey = GlobalKey<FormState>();
  final _employeeCodeController = TextEditingController();
  final _nameController = TextEditingController();
  final _phoneController = TextEditingController();
  final _whatsAppController = TextEditingController();
  final _emailController = TextEditingController();
  final _employeeTypeController = TextEditingController(text: 'Piece');
  final _statusController = TextEditingController(text: 'Active');
  final _notesController = TextEditingController();
  final _pieceUnitRateController = TextEditingController();
  bool _isSaving = false;
  String? _errorMessage;
  DateTime? _startDate;
  DateTime? _endDate;
  late String _initialEmployeeCode;
  late String _initialName;
  late String _initialPhone;
  late String _initialWhatsApp;
  late String _initialEmail;
  late String _initialEmployeeType;
  late String _initialStatus;
  late String _initialNotes;
  DateTime? _initialStartDate;
  DateTime? _initialEndDate;
  late String _initialPieceUnitRate;

  @override
  void initState() {
    super.initState();
    final employee = widget.employee;
    if (employee != null) {
      _employeeCodeController.text = employee.employeeCode;
      _nameController.text = employee.name;
      _phoneController.text = employee.phone ?? '';
      _whatsAppController.text = employee.whatsApp ?? '';
      _emailController.text = employee.email ?? '';
      _employeeTypeController.text = employee.employeeType;
      _statusController.text = employee.status;
      _notesController.text = employee.notes ?? '';
      _startDate = employee.startDate;
      _endDate = employee.endDate;
    }

    _initialEmployeeCode = _employeeCodeController.text;
    _initialName = _nameController.text;
    _initialPhone = _phoneController.text;
    _initialWhatsApp = _whatsAppController.text;
    _initialEmail = _emailController.text;
    _initialEmployeeType = _employeeTypeController.text;
    _initialStatus = _statusController.text;
    _initialNotes = _notesController.text;
    _initialPieceUnitRate = _pieceUnitRateController.text;
    _initialStartDate = _startDate;
    _initialEndDate = _endDate;

    for (final controller in <TextEditingController>[
      _employeeCodeController,
      _nameController,
      _phoneController,
      _whatsAppController,
      _emailController,
      _employeeTypeController,
      _statusController,
      _notesController,
    ]) {
      controller.addListener(_onFormChanged);
    }

    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) _employeeCodeFocus.requestFocus();
    });
  }

  bool get _isDirty {
    if (_employeeCodeController.text != _initialEmployeeCode) return true;
    if (_nameController.text != _initialName) return true;
    if (_phoneController.text != _initialPhone) return true;
    if (_whatsAppController.text != _initialWhatsApp) return true;
    if (_emailController.text != _initialEmail) return true;
    if (_employeeTypeController.text != _initialEmployeeType) return true;
    if (_statusController.text != _initialStatus) return true;
    if (_notesController.text != _initialNotes) return true;
    if (_pieceUnitRateController.text != _initialPieceUnitRate) return true;
    if (_startDate != _initialStartDate) return true;
    if (_endDate != _initialEndDate) return true;
    return false;
  }

  void _onFormChanged() {
    if (mounted) setState(() {});
  }

  Future<void> _tryClose() async {
    if (_isSaving) return;
    if (!_isDirty) {
      Navigator.of(context).pop();
      return;
    }

    final discard = await showDialog<bool>(
      context: context,
      barrierDismissible: false,
      builder: (context) => AlertDialog(
        title: const Text('تجاهل التغييرات؟'),
        content: const Text(
          'يوجد بيانات موظف غير محفوظة. هل تريد متابعة التعديل أم تجاهل التغييرات؟',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(context).pop(false),
            child: const Text('متابعة التعديل'),
          ),
          FilledButton(
            onPressed: () => Navigator.of(context).pop(true),
            child: const Text('تجاهل التغييرات'),
          ),
        ],
      ),
    );

    if (discard == true && mounted) {
      Navigator.of(context).pop();
    }
  }

  @override
  Widget build(BuildContext context) {
    final title = widget.mode == EmployeeEditorMode.edit
        ? 'تعديل الموظف'
        : 'إضافة موظف جديد';

    return PopScope(
      canPop: !_isDirty && !_isSaving,
      onPopInvokedWithResult: (didPop, result) {
        if (!didPop) _tryClose();
      },
      child: AlertDialog(
      title: Text(title),
      content: SingleChildScrollView(
        child: Form(
          key: _formKey,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (_errorMessage != null)
                Padding(
                  padding: const EdgeInsets.only(bottom: 8),
                  child: Text(
                    _errorMessage!,
                    style: const TextStyle(color: Colors.red),
                  ),
                ),
              TextFormField(
                controller: _employeeCodeController,
                focusNode: _employeeCodeFocus,
                textInputAction: TextInputAction.next,
                onFieldSubmitted: (_) => _nameFocus.requestFocus(),
                decoration: const InputDecoration(labelText: 'رمز الموظف'),
                textDirection: TextDirection.ltr,
                validator: (value) => (value == null || value.trim().isEmpty)
                    ? 'رمز الموظف مطلوب'
                    : null,
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _nameController,
                focusNode: _nameFocus,
                textInputAction: TextInputAction.next,
                onFieldSubmitted: (_) => _phoneFocus.requestFocus(),
                decoration: const InputDecoration(labelText: 'اسم الموظف'),
                validator: (value) => (value == null || value.trim().isEmpty)
                    ? 'اسم الموظف مطلوب'
                    : null,
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _phoneController,
                focusNode: _phoneFocus,
                textInputAction: TextInputAction.next,
                onFieldSubmitted: (_) => _whatsAppFocus.requestFocus(),
                decoration: const InputDecoration(labelText: 'الهاتف'),
                keyboardType: TextInputType.phone,
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _whatsAppController,
                focusNode: _whatsAppFocus,
                textInputAction: TextInputAction.next,
                onFieldSubmitted: (_) => _emailFocus.requestFocus(),
                decoration: const InputDecoration(labelText: 'واتساب'),
                keyboardType: TextInputType.phone,
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _emailController,
                focusNode: _emailFocus,
                textInputAction: TextInputAction.next,
                onFieldSubmitted: (_) => _employeeTypeFocus.requestFocus(),
                decoration: const InputDecoration(
                  labelText: 'البريد الإلكتروني',
                ),
                keyboardType: TextInputType.emailAddress,
              ),
              const SizedBox(height: 12),
              DropdownButtonFormField<String>(
                initialValue: _employeeTypeController.text,
                decoration: const InputDecoration(labelText: 'نوع الموظف'),
                items: const [
                  DropdownMenuItem(value: 'Piece', child: Text('موظف بالقطعة')),
                  DropdownMenuItem(value: 'Salary', child: Text('موظف راتب')),
                ],
                onChanged: (value) {
                  if (value == null) return;
                  _employeeTypeController.text = value;
                  setState(() {});
                },
              ),
              const SizedBox(height: 12),
              if (_employeeTypeController.text.toLowerCase() == 'piece')
                TextFormField(
                  controller: _pieceUnitRateController,
                  focusNode: _pieceUnitRateFocus,
                  textInputAction: TextInputAction.next,
                  keyboardType: const TextInputType.numberWithOptions(decimal: true),
                  decoration: const InputDecoration(labelText: 'سعر القطعة'),
                  validator: (value) {
                    final parsed = double.tryParse(value?.trim() ?? '');
                    return parsed == null || parsed <= 0
                        ? 'سعر القطعة مطلوب ويجب أن يكون موجبًا'
                        : null;
                  },
                ),
              if (_employeeTypeController.text.toLowerCase() == 'piece')
                const SizedBox(height: 12),
              DropdownButtonFormField<String>(
                initialValue: _statusController.text,
                decoration: const InputDecoration(labelText: 'الحالة'),
                items: const [
                  DropdownMenuItem(value: 'Active', child: Text('نشط')),
                  DropdownMenuItem(value: 'Stopped', child: Text('متوقف')),
                  DropdownMenuItem(value: 'Archived', child: Text('مؤرشف')),
                ],
                onChanged: (value) {
                  if (value == null) return;
                  _statusController.text = value;
                  setState(() {});
                },
              ),
              const SizedBox(height: 12),
              Row(
                children: [
                  Expanded(
                    child: OutlinedButton.icon(
                      onPressed: () async {
                        final picked = await showDatePicker(
                          context: context,
                          initialDate: _startDate ?? DateTime.now(),
                          firstDate: DateTime(2020),
                          lastDate: DateTime(2100),
                        );
                        if (picked != null) {
                          setState(() => _startDate = picked);
                        }
                      },
                      icon: const Icon(Icons.calendar_today_rounded),
                      label: Text(
                        _startDate == null
                            ? 'تاريخ البداية'
                            : '${_startDate!.day}/${_startDate!.month}/${_startDate!.year}',
                      ),
                    ),
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: OutlinedButton.icon(
                      onPressed: () async {
                        final picked = await showDatePicker(
                          context: context,
                          initialDate: _endDate ?? DateTime.now(),
                          firstDate: DateTime(2020),
                          lastDate: DateTime(2100),
                        );
                        if (picked != null) {
                          setState(() => _endDate = picked);
                        }
                      },
                      icon: const Icon(Icons.event_available_rounded),
                      label: Text(
                        _endDate == null
                            ? 'تاريخ النهاية'
                            : '${_endDate!.day}/${_endDate!.month}/${_endDate!.year}',
                      ),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _notesController,
                focusNode: _notesFocus,
                textInputAction: TextInputAction.done,
                onFieldSubmitted: (_) => _submit(),
                decoration: const InputDecoration(labelText: 'ملاحظات'),
                maxLines: 3,
              ),
            ],
          ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: _isSaving ? null : _tryClose,
          child: const Text('إلغاء'),
        ),
        FilledButton(
          onPressed: _isSaving ? null : _submit,
          child: Text(_isSaving ? 'جارٍ الحفظ...' : 'حفظ'),
        ),
      ],
      ),
    );
  }

  Future<void> _submit() async {
    if (!(_formKey.currentState?.validate() ?? false)) {
      return;
    }

    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });

    final draft = EmployeeDraft(
      employeeCode: _employeeCodeController.text.trim(),
      name: _nameController.text.trim(),
      phone: _phoneController.text.trim().isEmpty
          ? null
          : _phoneController.text.trim(),
      whatsApp: _whatsAppController.text.trim().isEmpty
          ? null
          : _whatsAppController.text.trim(),
      email: _emailController.text.trim().isEmpty
          ? null
          : _emailController.text.trim(),
      employeeType: _employeeTypeController.text.trim().isEmpty
          ? 'Piece'
          : _employeeTypeController.text.trim(),
      status: _statusController.text.trim().isEmpty
          ? 'Active'
          : _statusController.text.trim(),
      isArchived: false,
      startDate: _startDate,
      endDate: _endDate,
      notes: _notesController.text.trim().isEmpty
          ? null
          : _notesController.text.trim(),
      pieceUnitRate: _employeeTypeController.text.toLowerCase() == 'piece'
          ? double.tryParse(_pieceUnitRateController.text.trim())
          : null,
    );

    try {
      if (widget.mode == EmployeeEditorMode.edit && widget.employee != null) {
        final updated = await widget.apiService.updateEmployee(
          widget.employee!.id,
          draft,
        );
        if (!mounted) {
          return;
        }
        Navigator.of(context).pop(
          EmployeeDraft(
            employeeCode: updated.employeeCode,
            name: updated.name,
            phone: updated.phone,
            whatsApp: updated.whatsApp,
            email: updated.email,
            employeeType: updated.employeeType,
            status: updated.status,
            isArchived: updated.isArchived,
            startDate: updated.startDate,
            endDate: updated.endDate,
            notes: updated.notes,
          ),
        );
      } else {
        final created = await widget.apiService.createEmployee(draft);
        if (!mounted) {
          return;
        }
        Navigator.of(context).pop(
          EmployeeDraft(
            employeeCode: created.employeeCode,
            name: created.name,
            phone: created.phone,
            whatsApp: created.whatsApp,
            email: created.email,
            employeeType: created.employeeType,
            status: created.status,
            isArchived: created.isArchived,
            startDate: created.startDate,
            endDate: created.endDate,
            notes: created.notes,
          ),
        );
      }
    } catch (error) {
      if (!mounted) {
        return;
      }
      setState(() {
        _errorMessage = 'تعذر حفظ بيانات الموظف. راجع البيانات وحاول مرة أخرى.';
        _isSaving = false;
      });
    }
  }

  @override
  void dispose() {
    for (final controller in <TextEditingController>[
      _employeeCodeController,
      _nameController,
      _phoneController,
      _whatsAppController,
      _emailController,
      _employeeTypeController,
      _statusController,
      _notesController,
      _pieceUnitRateController,
    ]) {
      controller.removeListener(_onFormChanged);
    }
    _employeeCodeFocus.dispose();
    _nameFocus.dispose();
    _phoneFocus.dispose();
    _whatsAppFocus.dispose();
    _emailFocus.dispose();
    _employeeTypeFocus.dispose();
    _statusFocus.dispose();
    _notesFocus.dispose();
    _pieceUnitRateFocus.dispose();
    _employeeCodeController.dispose();
    _nameController.dispose();
    _phoneController.dispose();
    _whatsAppController.dispose();
    _emailController.dispose();
    _employeeTypeController.dispose();
    _statusController.dispose();
    _notesController.dispose();
    _pieceUnitRateController.dispose();
    super.dispose();
  }
}

class _CustomerEditorDialog extends StatefulWidget {
  const _CustomerEditorDialog({this.customer});

  final Customer? customer;

  @override
  State<_CustomerEditorDialog> createState() => _CustomerEditorDialogState();
}

class _CustomerEditorDialogState extends State<_CustomerEditorDialog> {
  final _formKey = GlobalKey<FormState>();
  final _nameController = TextEditingController();
  final _contactController = TextEditingController();
  final _phoneController = TextEditingController();
  final _whatsAppController = TextEditingController();
  final _emailController = TextEditingController();
  final _locationController = TextEditingController();
  final _notesController = TextEditingController();
  final _relationshipController = TextEditingController(text: 'Wholesale');
  final _statusController = TextEditingController(text: 'Active');

  @override
  void initState() {
    super.initState();
    final customer = widget.customer;
    if (customer != null) {
      _nameController.text = customer.name;
      _contactController.text = customer.contactName ?? '';
      _phoneController.text = customer.phone ?? '';
      _whatsAppController.text = customer.whatsApp ?? '';
      _emailController.text = customer.email ?? '';
      _locationController.text = customer.deliveryLocation ?? '';
      _relationshipController.text = customer.relationshipType;
      _statusController.text = customer.status;
      _notesController.text = customer.notes ?? '';
    }
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: Text(widget.customer == null ? 'إضافة عميل جديد' : 'تعديل العميل'),
      content: SingleChildScrollView(
        child: Form(
          key: _formKey,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              TextFormField(
                controller: _nameController,
                decoration: const InputDecoration(labelText: 'اسم العميل'),
                validator: (value) => value == null || value.trim().isEmpty
                    ? 'اسم العميل مطلوب'
                    : null,
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _contactController,
                decoration: const InputDecoration(labelText: 'اسم جهة الاتصال'),
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _phoneController,
                decoration: const InputDecoration(labelText: 'الهاتف'),
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _whatsAppController,
                decoration: const InputDecoration(labelText: 'واتساب'),
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _emailController,
                decoration: const InputDecoration(
                  labelText: 'البريد الإلكتروني',
                ),
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _relationshipController,
                decoration: const InputDecoration(labelText: 'نوع العلاقة'),
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _locationController,
                decoration: const InputDecoration(labelText: 'موقع التوصيل'),
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _statusController,
                decoration: const InputDecoration(labelText: 'الحالة'),
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _notesController,
                decoration: const InputDecoration(labelText: 'ملاحظات'),
                maxLines: 3,
              ),
            ],
          ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('إلغاء'),
        ),
        FilledButton(
          onPressed: () {
            if (_formKey.currentState?.validate() ?? false) {
              Navigator.of(context).pop(
                CustomerDraft(
                  name: _nameController.text.trim(),
                  contactName: _contactController.text.trim().isEmpty
                      ? null
                      : _contactController.text.trim(),
                  phone: _phoneController.text.trim().isEmpty
                      ? null
                      : _phoneController.text.trim(),
                  whatsApp: _whatsAppController.text.trim().isEmpty
                      ? null
                      : _whatsAppController.text.trim(),
                  email: _emailController.text.trim().isEmpty
                      ? null
                      : _emailController.text.trim(),
                  relationshipType: _relationshipController.text.trim().isEmpty
                      ? 'Wholesale'
                      : _relationshipController.text.trim(),
                  deliveryLocation: _locationController.text.trim().isEmpty
                      ? null
                      : _locationController.text.trim(),
                  status: _statusController.text.trim().isEmpty
                      ? 'Active'
                      : _statusController.text.trim(),
                  notes: _notesController.text.trim().isEmpty
                      ? null
                      : _notesController.text.trim(),
                ),
              );
            }
          },
          child: const Text('حفظ'),
        ),
      ],
    );
  }

  @override
  void dispose() {
    _nameController.dispose();
    _contactController.dispose();
    _phoneController.dispose();
    _whatsAppController.dispose();
    _emailController.dispose();
    _locationController.dispose();
    _notesController.dispose();
    _relationshipController.dispose();
    _statusController.dispose();
    super.dispose();
  }
}

class _CustomerMonthlyPriceDialog extends StatefulWidget {
  const _CustomerMonthlyPriceDialog({
    required this.customer,
    required this.apiService,
  });

  final Customer customer;
  final CustomerApiService apiService;

  @override
  State<_CustomerMonthlyPriceDialog> createState() =>
      _CustomerMonthlyPriceDialogState();
}

class _CustomerMonthlyPriceDialogState
    extends State<_CustomerMonthlyPriceDialog> {
  final _formKey = GlobalKey<FormState>();
  final _rateController = TextEditingController();
  int _year = DateTime.now().year;
  int _month = DateTime.now().month;
  bool _isSaving = false;
  String? _errorMessage;

  @override
  void dispose() {
    _rateController.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!(_formKey.currentState?.validate() ?? false) || _isSaving) return;
    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });

    try {
      final result = await widget.apiService.setMonthlyPrice(
        customerId: widget.customer.id,
        year: _year,
        month: _month,
        monthlyRate: double.parse(_rateController.text.trim()),
      );
      if (!mounted) return;

      final offlinePrice = CustomerMonthlyPriceOfflineService(
        databasePath: 'yasin_workshop_customer_local.db',
      );
      final local = await offlinePrice.saveCustomerMonthlyPriceOffline(
        customerId: widget.customer.id,
        year: _year,
        month: _month,
        monthlyRate: double.parse(_rateController.text.trim()),
      );
      await offlinePrice.markSynced(local.idempotencyKey);
      await offlinePrice.close();

      if (!mounted) return;
      Navigator.of(context).pop(result);
    } catch (error) {
      final offlinePrice = CustomerMonthlyPriceOfflineService(
        databasePath: 'yasin_workshop_customer_local.db',
      );
      try {
        final local = await offlinePrice.saveCustomerMonthlyPriceOffline(
          customerId: widget.customer.id,
          year: _year,
          month: _month,
          monthlyRate: double.parse(_rateController.text.trim()),
        );
        await offlinePrice.close();
        if (!mounted) return;
        Navigator.of(context).pop(<String, dynamic>{
          'offline': true,
          'idempotencyKey': local.idempotencyKey,
          'year': _year,
          'month': _month,
          'monthlyRate': local.monthlyRate,
        });
      } catch (_) {
        await offlinePrice.close();
        if (!mounted) return;
        setState(() {
          _isSaving = false;
          _errorMessage = 'تعذر تحميل كشف العميل.';
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: Text('سعر القطعة لهذا الشهر - ${widget.customer.name}'),
      content: SizedBox(
        width: 420,
        child: Form(
          key: _formKey,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (_errorMessage != null)
                Padding(
                  padding: const EdgeInsets.only(bottom: 12),
                  child: Text(
                    _errorMessage!,
                    style: TextStyle(
                      color: Theme.of(context).colorScheme.error,
                    ),
                  ),
                ),
              Row(
                children: [
                  Expanded(
                    child: DropdownButtonFormField<int>(
                      initialValue: _year,
                      decoration: const InputDecoration(labelText: 'السنة'),
                      items: List.generate(11, (index) {
                        final year = DateTime.now().year - 10 + index;
                        return DropdownMenuItem(
                          value: year,
                          child: Text('$year'),
                        );
                      }),
                      onChanged: (value) {
                        if (value != null) setState(() => _year = value);
                      },
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: DropdownButtonFormField<int>(
                      initialValue: _month,
                      decoration: const InputDecoration(labelText: 'الشهر'),
                      items: List.generate(12, (index) {
                        final month = index + 1;
                        return DropdownMenuItem(
                          value: month,
                          child: Text('$month'),
                        );
                      }),
                      onChanged: (value) {
                        if (value != null) setState(() => _month = value);
                      },
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _rateController,
                decoration: const InputDecoration(
                  labelText: 'سعر القطعة لهذا الشهر',
                ),
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                validator: (value) {
                  final parsed = double.tryParse(value?.trim() ?? '');
                  return parsed == null || parsed < 0
                      ? 'سعر قطعة صالح مطلوب لهذا الشهر'
                      : null;
                },
              ),
            ],
          ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: _isSaving ? null : () => Navigator.of(context).pop(),
          child: const Text('إلغاء'),
        ),
        FilledButton(
          onPressed: _isSaving ? null : _submit,
          child: Text(_isSaving ? 'جارٍ الحفظ...' : 'حفظ السعر'),
        ),
      ],
    );
  }
}

class _CustomerStatementDialog extends StatefulWidget {
  const _CustomerStatementDialog({
    required this.customer,
    required this.apiService,
  });

  final Customer customer;
  final CustomerApiService apiService;

  @override
  State<_CustomerStatementDialog> createState() =>
      _CustomerStatementDialogState();
}

class _CustomerStatementDialogState extends State<_CustomerStatementDialog> {
  int _year = DateTime.now().year;
  int _month = DateTime.now().month;
  bool _isLoading = false;
  String? _errorMessage;
  Map<String, dynamic>? _statement;

  Future<void> _load() async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });
    try {
      final statement = await widget.apiService.fetchStatement(
        customerId: widget.customer.id,
        year: _year,
        month: _month,
      );
      if (!mounted) return;
      setState(() {
        _statement = statement;
        _isLoading = false;
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isLoading = false;
        _errorMessage = 'تعذر تحميل كشف العميل.';
      });
    }
  }

  List<Widget> _postingTiles() {
    final value = _value(const ['Lines', 'lines']);
    if (value is! List) return const [];

    return value.whereType<Map<String, dynamic>>().map((line) {
      final type = line['PostingType']?.toString() ??
          line['postingType']?.toString() ??
          '-';
      final amount = (line['Amount'] as num?)?.toDouble() ??
          (line['amount'] as num?)?.toDouble() ?? 0;
      final direction = line['Direction']?.toString() ??
          line['direction']?.toString() ?? '-';
      final date = DateTime.tryParse(
            line['OperationDate']?.toString() ??
                line['operationDate']?.toString() ??
                '',
          )?.toLocal();
      final dateLabel = date == null
          ? '-'
          : '${date.year}-${date.month.toString().padLeft(2, '0')}-${date.day.toString().padLeft(2, '0')}';
      final label = type == 'CustomerPayment'
          ? 'دفعة مالية من العميل'
          : type == 'CustomerPieceBatchCharge'
              ? 'استحقاق دفعة قطع'
              : type;

      return ListTile(
        dense: true,
        title: Text('$dateLabel - $label'),
        subtitle: Text(direction == 'Credit' ? 'تخفيض المستحق' : 'حركة مستحق'),
        trailing: Text('${amount.toStringAsFixed(amount % 1 == 0 ? 0 : 2)} ر.س'),
      );
    }).toList(growable: false);
  }

  List<Widget> _pieceBatchTiles() {
    final value = _value(const ['PieceBatches', 'pieceBatches']);
    if (value is! List) return const [];

    return value.whereType<Map<String, dynamic>>().expand((batch) {
      final batchId = batch['BatchId']?.toString()
          ?? batch['batchId']?.toString()
          ?? '-';
      final operationDate = batch['OperationDate']?.toString()
          ?? batch['operationDate']?.toString()
          ?? '-';
      final pieceCount = (batch['PieceCount'] as num?)?.toInt()
          ?? (batch['pieceCount'] as num?)?.toInt()
          ?? 0;
      final total = (batch['TotalAmount'] as num?)?.toDouble()
          ?? (batch['totalAmount'] as num?)?.toDouble()
          ?? 0;
      final piecesValue = batch['Pieces'] ?? batch['pieces'];
      final pieces = piecesValue is List
          ? piecesValue.whereType<Map<String, dynamic>>().toList(growable: false)
          : const <Map<String, dynamic>>[];

      return <Widget>[
        ListTile(
          title: Text('دفعة $operationDate'),
          subtitle: Text('عدد القطع: $pieceCount  •  الإجمالي: ${total.toStringAsFixed(total % 1 == 0 ? 0 : 2)}'),
          trailing: Text(batchId),
        ),
        ...pieces.map((piece) {
          final name = piece['PieceName']?.toString()
              ?? piece['pieceName']?.toString()
              ?? '-';
          final page = piece['PageNumber']?.toString()
              ?? piece['pageNumber']?.toString()
              ?? '-';
          return ListTile(
            dense: true,
            title: Text(name),
            trailing: Text('صفحة $page'),
          );
        }),
      ];
    }).toList(growable: false);
  }

  Object? _value(List<String> names) {
    final statement = _statement;
    if (statement == null) return null;
    for (final name in names) {
      if (statement[name] != null) return statement[name];
    }
    return null;
  }

  @override
  Widget build(BuildContext context) {
    final size = MediaQuery.sizeOf(context);
    final narrow = size.width < 600;
    return AlertDialog(
      insetPadding: EdgeInsets.symmetric(
        horizontal: narrow ? 8 : 24,
        vertical: narrow ? 8 : 24,
      ),
      title: Text('كشف العميل - ${widget.customer.name}'),
      content: SizedBox(
        width: narrow ? size.width - 16 : 520,
        height: narrow ? size.height - 32 : 460,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            LayoutBuilder(
              builder: (context, constraints) {
                final yearField = DropdownButtonFormField<int>(
                  initialValue: _year,
                  decoration: const InputDecoration(labelText: 'السنة'),
                  items: List.generate(11, (index) {
                    final year = DateTime.now().year - 10 + index;
                    return DropdownMenuItem(
                      value: year,
                      child: Text('$year'),
                    );
                  }),
                  onChanged: (value) {
                    if (value != null) setState(() => _year = value);
                  },
                );
                final monthField = DropdownButtonFormField<int>(
                    initialValue: _month,
                    decoration: const InputDecoration(labelText: 'الشهر'),
                    items: List.generate(12, (index) {
                      final month = index + 1;
                      return DropdownMenuItem(
                        value: month,
                        child: Text('$month'),
                      );
                    }),
                    onChanged: (value) {
                      if (value != null) setState(() => _month = value);
                    },
                  );
                if (constraints.maxWidth < 520) {
                  return Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [yearField, const SizedBox(height: 12), monthField],
                  );
                }
                return Row(
                  children: [
                    Expanded(child: yearField),
                    const SizedBox(width: 12),
                    Expanded(child: monthField),
                  ],
                );
              },
            ),
            const SizedBox(height: 12),
            FilledButton.icon(
              onPressed: _isLoading ? null : _load,
              icon: const Icon(Icons.receipt_long_rounded),
              label: Text(_isLoading ? 'جارٍ التحميل...' : 'عرض الكشف'),
            ),
            const SizedBox(height: 12),
            Expanded(
              child: _isLoading
                  ? const Center(child: CircularProgressIndicator())
                  : _errorMessage != null
                      ? Center(
                          child: Text(
                            _errorMessage!,
                            textAlign: TextAlign.center,
                          ),
                        )
                      : _statement == null
                          ? const Center(
                              child: Text('اختر الفترة لعرض كشف العميل.'),
                            )
                          : ListView(
                              children: [
                                ListTile(
                                  title: const Text('العملة'),
                                  trailing: Text(
                                    '${_value(const ['Currency', 'currency']) ?? '-'}',
                                  ),
                                ),
                                ListTile(
                                  title: const Text('إجمالي الاستحقاقات'),
                                  trailing: Text(
                                    '${_value(const ['TotalDebits', 'totalDebits']) ?? 0}',
                                  ),
                                ),
                                ListTile(
                                  title: const Text('إجمالي المدفوع'),
                                  trailing: Text(
                                    '${_value(const ['TotalCredits', 'totalCredits']) ?? 0}',
                                  ),
                                ),
                                ListTile(
                                  title: const Text('الرصيد المتبقي'),
                                  trailing: Text(
                                    '${_value(const ['DerivedBalance', 'derivedBalance']) ?? '-'}',
                                  ),
                                ),
                                ListTile(
                                  title: const Text('سعر القطعة لهذا الشهر'),
                                  trailing: Text(
                                    '${_value(const ['MonthlyRate', 'monthlyRate']) ?? '-'}',
                                  ),
                                ),
                                ListTile(
                                  title: const Text('عدد دفعات القطع'),
                                  trailing: Text(
                                    '${_value(const ['PieceBatchCount', 'pieceBatchCount']) ?? 0}',
                                  ),
                                ),
                                ListTile(
                                  title: const Text('عدد القطع المستحقة'),
                                  trailing: Text(
                                    '${_value(const ['PieceCount', 'pieceCount']) ?? 0}',
                                  ),
                                ),
                                ListTile(
                                  title: const Text('إجمالي دفعات القطع'),
                                  trailing: Text(
                                    '${_value(const ['PieceBatchTotal', 'pieceBatchTotal']) ?? 0}',
                                  ),
                                ),
                                const Divider(),
                                const ListTile(title: Text('حركات الكشف')),
                                ..._postingTiles(),
                                ..._pieceBatchTiles(),
                              ],
                            ),
            ),
          ],
        ),
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('إغلاق'),
        ),
      ],
    );
  }
}

class CustomerDetailsScreen extends StatefulWidget {
  const CustomerDetailsScreen({
    super.key,
    required this.customer,
    required this.apiService,
    required this.offlinePieceBatchService,
    required this.offlinePaymentService,
    required this.onEdit,
    required this.onMonthlyPrice,
    required this.onPieceBatches,
    required this.onPieces,
    required this.onAddPayment,
    required this.onStatement,
  });

  final Customer customer;
  final CustomerApiService apiService;
  final CustomerPieceBatchOfflineService offlinePieceBatchService;
  final CustomerPaymentOfflineService offlinePaymentService;
  final VoidCallback onEdit;
  final VoidCallback onMonthlyPrice;
  final VoidCallback onPieceBatches;
  final VoidCallback onPieces;
  final Future<void> Function(double remainingBalance) onAddPayment;
  final VoidCallback onStatement;

  @override
  State<CustomerDetailsScreen> createState() => _CustomerDetailsScreenState();
}

class _CustomerDetailsScreenState extends State<CustomerDetailsScreen> {
  late Customer _customer;
  bool _isLoading = true;
  String? _errorMessage;
  List<Map<String, dynamic>> _monthlyPrices = const [];
  List<Map<String, dynamic>> _pieceBatches = const [];
  List<Map<String, dynamic>> _payments = const [];

  @override
  void initState() {
    super.initState();
    _customer = widget.customer;
    _load();
  }

  Future<void> _load() async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });

    try {
      final customer = await widget.apiService.fetchCustomer(_customer.id);
      final prices = await widget.apiService.fetchMonthlyPrices(
        customerId: _customer.id,
      );
      final batches = await widget.apiService.fetchPieceBatches(
        customerId: _customer.id,
      );
      final payments = await widget.apiService.fetchPayments(
        customerId: _customer.id,
      );
      if (!mounted) return;
      setState(() {
        _customer = customer;
        _monthlyPrices = prices;
        _pieceBatches = batches;
        _payments = payments;
        _isLoading = false;
      });
    } catch (_) {
      try {
        final localBatches = await widget.offlinePieceBatchService
            .getLocalPieceBatches(_customer.id);
        final localPayments = await widget.offlinePaymentService
            .getLocalPayments(_customer.id);
        if (!mounted) return;
        setState(() {
          _pieceBatches = localBatches
              .map((batch) => <String, dynamic>{
                    'id': batch.batchId,
                    'operationDate': batch.operationDate.toIso8601String(),
                    'pieceCount': batch.pieceCount,
                    'appliedUnitPrice': batch.appliedUnitPrice,
                    'totalAmount': batch.totalAmount,
                    'syncState': batch.syncState.name,
                  })
              .toList(growable: false);
          _payments = localPayments
              .map((payment) => <String, dynamic>{
                    'Id': payment.paymentId,
                    'OperationDate': payment.operationDate.toIso8601String(),
                    'Amount': payment.amount,
                    'Reference': payment.reference,
                    'Notes': payment.notes,
                    'syncState': payment.syncState.name,
                  })
              .toList(growable: false);
          _isLoading = false;
          _errorMessage = 'يعرض الشاشة آخر بيانات محلية موثوقة.';
        });
      } catch (_) {
        if (!mounted) return;
        setState(() {
          _isLoading = false;
          _errorMessage = 'تعذر تحميل البيانات الحالية أو المحلية.';
        });
      }
    }
  }

  Map<String, dynamic>? get _currentMonthlyPrice {
    final now = DateTime.now();
    for (final price in _monthlyPrices) {
      final year = (price['Year'] as num?)?.toInt() ??
          (price['year'] as num?)?.toInt();
      final month = (price['Month'] as num?)?.toInt() ??
          (price['month'] as num?)?.toInt();
      if (year == now.year && month == now.month) return price;
    }
    return null;
  }

  double get _totalCharges {
    return _pieceBatches.fold<double>(0, (total, batch) {
      final amount = (batch['totalAmount'] as num?)?.toDouble() ??
          (batch['TotalAmount'] as num?)?.toDouble() ?? 0;
      return total + amount;
    });
  }

  double get _totalPayments {
    return _payments.fold<double>(0, (total, payment) {
      final amount = (payment['Amount'] as num?)?.toDouble() ??
          (payment['amount'] as num?)?.toDouble() ?? 0;
      return total + amount;
    });
  }

  double get _remainingBalance {
    final remaining = _totalCharges - _totalPayments;
    return remaining > 0 ? remaining : 0;
  }

  String _paymentDate(Map<String, dynamic> payment) {
    final raw = payment['OperationDate']?.toString() ??
        payment['operationDate']?.toString();
    final date = DateTime.tryParse(raw ?? '')?.toLocal();
    return date == null
        ? '-'
        : '${date.year}-${date.month.toString().padLeft(2, '0')}-${date.day.toString().padLeft(2, '0')}';
  }

  String _batchDate(Map<String, dynamic> batch) {
    final raw = batch['operationDate']?.toString() ??
        batch['OperationDate']?.toString();
    final date = DateTime.tryParse(raw ?? '')?.toLocal();
    return date == null
        ? '-'
        : '${date.year}-${date.month.toString().padLeft(2, '0')}-${date.day.toString().padLeft(2, '0')}';
  }

  @override
  Widget build(BuildContext context) {
    final now = DateTime.now();
    final currentPrice = _currentMonthlyPrice;

    return Scaffold(
      appBar: AppBar(
        title: const Text('تفاصيل العميل'),
        actions: [
          IconButton(
            tooltip: 'تعديل بيانات العميل',
            onPressed: widget.onEdit,
            icon: const Icon(Icons.edit_rounded),
          ),
        ],
      ),
      body: SafeArea(
        child: _isLoading
            ? const Center(child: CircularProgressIndicator())
            : LayoutBuilder(
                builder: (context, constraints) {
                  final sections = <Widget>[
                    Card(
                      child: Padding(
                        padding: const EdgeInsets.all(16),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              _customer.name,
                              style: Theme.of(context).textTheme.headlineSmall,
                            ),
                            const SizedBox(height: 12),
                            if (_customer.contactName != null)
                              Text('جهة التواصل: ${_customer.contactName}'),
                            if (_customer.phone != null)
                              Text('الهاتف: ${_customer.phone}'),
                            if (_customer.whatsApp != null)
                              Text('واتساب: ${_customer.whatsApp}'),
                            if (_customer.email != null)
                              Text('البريد: ${_customer.email}'),
                            Text('نوع العلاقة: ${_customer.relationshipType}'),
                            if (_customer.deliveryLocation != null)
                              Text('مكان التسليم: ${_customer.deliveryLocation}'),
                            Text('الحالة: ${_customer.status}'),
                            if (_customer.notes != null)
                              Text('ملاحظات: ${_customer.notes}'),
                          ],
                        ),
                      ),
                    ),
                    const SizedBox(height: 12),
                    Card(
                      child: Padding(
                        padding: const EdgeInsets.all(16),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            Text(
                              'سعر القطعة للشهر',
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                            const SizedBox(height: 8),
                            Text('السنة: ${now.year}  -  الشهر: ${now.month}'),
                            const SizedBox(height: 8),
                            Text(
                              currentPrice == null
                                  ? 'لا يوجد سعر معتمد لهذا الشهر.'
                                  : '${(currentPrice['MonthlyRate'] ?? currentPrice['monthlyRate'] ?? '-')} ${(currentPrice['Currency'] ?? currentPrice['currency'] ?? 'SAR')}',
                            ),
                            const SizedBox(height: 12),
                            OutlinedButton.icon(
                              onPressed: widget.onMonthlyPrice,
                              icon: const Icon(Icons.price_change_outlined),
                              label: const Text('تحديد سعر الشهر'),
                            ),
                          ],
                        ),
                      ),
                    ),
                    const SizedBox(height: 12),
                    Card(
                      child: Padding(
                        padding: const EdgeInsets.all(16),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            Text(
                              'دفعات القطع',
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                            const SizedBox(height: 8),
                            if (_pieceBatches.isEmpty)
                              const Text('لا توجد دفعات قطع مسجلة.')
                            else
                              ..._pieceBatches.take(5).map((batch) {
                                final count = (batch['pieceCount'] as num?)?.toInt() ??
                                    (batch['PieceCount'] as num?)?.toInt() ?? 0;
                                final total = (batch['totalAmount'] as num?)?.toDouble() ??
                                    (batch['TotalAmount'] as num?)?.toDouble() ?? 0;
                                final sync = batch['syncState']?.toString() ??
                                    batch['SyncState']?.toString() ?? '-';
                                return ListTile(
                                  contentPadding: EdgeInsets.zero,
                                  title: Text('دفعة ${_batchDate(batch)}'),
                                  subtitle: Text('عدد القطع: $count  •  الإجمالي: ${total.toStringAsFixed(2)}'),
                                  trailing: Text(sync),
                                  onTap: widget.onPieceBatches,
                                );
                              }),
                            const SizedBox(height: 8),
                            FilledButton.icon(
                              onPressed: widget.onPieceBatches,
                              icon: const Icon(Icons.inventory_2_outlined),
                              label: const Text('عرض وإضافة دفعات القطع'),
                            ),
                          ],
                        ),
                      ),
                    ),
                    const SizedBox(height: 12),
                    Card(
                      child: Padding(
                        padding: const EdgeInsets.all(16),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            Text(
                              'قطع العميل',
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                            const SizedBox(height: 8),
                            const Text('عرض قطع هذا العميل وتتبع التسليم لكل قطعة.'),
                            const SizedBox(height: 12),
                            FilledButton.tonalIcon(
                              onPressed: widget.onPieces,
                              icon: const Icon(Icons.checklist_rtl_rounded),
                              label: const Text('قطع العميل'),
                            ),
                          ],
                        ),
                      ),
                    ),
                    const SizedBox(height: 12),
                    Card(
                      child: Padding(
                        padding: const EdgeInsets.all(16),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            Text(
                              'الدفعات المالية للعميل',
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                            const SizedBox(height: 8),
                            Text('إجمالي المستحقات: ${_totalCharges.toStringAsFixed(2)} ر.س'),
                            Text('إجمالي المدفوع: ${_totalPayments.toStringAsFixed(2)} ر.س'),
                            Text('الرصيد المتبقي: ${_remainingBalance.toStringAsFixed(2)} ر.س'),
                            const SizedBox(height: 8),
                            if (_payments.isEmpty)
                              const Text('لا توجد دفعات مالية مسجلة.')
                            else
                              ..._payments.take(5).map((payment) {
                                final amount = (payment['Amount'] as num?)?.toDouble() ??
                                    (payment['amount'] as num?)?.toDouble() ?? 0;
                                final reference = payment['Reference']?.toString() ??
                                    payment['reference']?.toString();
                                final notes = payment['Notes']?.toString() ??
                                    payment['notes']?.toString();
                                final sync = payment['syncState']?.toString() ??
                                    payment['SyncState']?.toString() ?? 'synced';
                                return ListTile(
                                  contentPadding: EdgeInsets.zero,
                                  title: Text('دفعة مالية ${_paymentDate(payment)}'),
                                  subtitle: Text([
                                    'المبلغ: ${amount.toStringAsFixed(2)} ر.س',
                                    if (reference != null && reference.isNotEmpty)
                                      'المرجع: $reference',
                                    if (notes != null && notes.isNotEmpty)
                                      'ملاحظة: $notes',
                                  ].join('  •  ')),
                                  trailing: Text(sync == 'pending' || sync == 'syncing'
                                      ? 'بانتظار المزامنة'
                                      : sync),
                                );
                              }),
                            const SizedBox(height: 8),
                            FilledButton.icon(
                              onPressed: () async {
                                await widget.onAddPayment(_remainingBalance);
                                await _load();
                              },
                              icon: const Icon(Icons.payments_outlined),
                              label: const Text('إضافة دفعة مالية'),
                            ),
                          ],
                        ),
                      ),
                    ),
                    const SizedBox(height: 12),
                    Card(
                      child: Padding(
                        padding: const EdgeInsets.all(16),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            Text(
                              'كشف العميل',
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                            const SizedBox(height: 8),
                            if (_errorMessage != null)
                              Text(_errorMessage!),
                            const SizedBox(height: 8),
                            FilledButton.tonalIcon(
                              onPressed: widget.onStatement,
                              icon: const Icon(Icons.receipt_long_rounded),
                              label: const Text('فتح كشف العميل'),
                            ),
                          ],
                        ),
                      ),
                    ),
                  ];

                  return SingleChildScrollView(
                    padding: const EdgeInsets.all(16),
                    child: constraints.maxWidth >= 900
                        ? Row(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              SizedBox(
                                width: 320,
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.stretch,
                                  children: [sections[0], sections[2]],
                                ),
                              ),
                              const SizedBox(width: 16),
                              Expanded(
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.stretch,
                                  children: [sections[4], sections[6], sections[8], sections[10]],
                                ),
                              ),
                            ],
                          )
                        : Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: sections,
                          ),
                  );
                },
              ),
      ),
    );
  }
}

class EmployeeDetailsScreen extends StatelessWidget {
  const EmployeeDetailsScreen({
    super.key,
    required this.employee,
    required this.apiService,
    required this.financialApiService,
    required this.onEdit,
    required this.onProduction,
    required this.onExpense,
    required this.onCompensation,
    required this.onCorrection,
    required this.onSettlement,
    required this.onStatement,
  });

  final Employee employee;
  final EmployeeApiServiceContract apiService;
  final EmployeeFinancialApiService? financialApiService;
  final VoidCallback onEdit;
  final VoidCallback onProduction;
  final VoidCallback onExpense;
  final VoidCallback onCompensation;
  final VoidCallback onCorrection;
  final VoidCallback onSettlement;
  final VoidCallback onStatement;

  @override
  Widget build(BuildContext context) {
    final actionEnabled = financialApiService != null;

    return Scaffold(
      appBar: AppBar(
        title: const Text('تفاصيل الموظف'),
        actions: [
          IconButton(
            tooltip: 'تعديل بيانات الموظف',
            onPressed: onEdit,
            icon: const Icon(Icons.edit_rounded),
          ),
        ],
      ),
      body: SafeArea(
        child: LayoutBuilder(
          builder: (context, constraints) {
            Widget basicCard = Card(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(employee.name,
                        style: Theme.of(context).textTheme.headlineSmall),
                    const SizedBox(height: 12),
                    Text('رمز الموظف: ${employee.employeeCode}'),
                    Text('نوع الموظف: ${employee.employeeType}'),
                    Text('الحالة: ${employee.status}'),
                    if (employee.phone != null) Text('الهاتف: ${employee.phone}'),
                    if (employee.whatsApp != null)
                      Text('واتساب: ${employee.whatsApp}'),
                    if (employee.email != null) Text('البريد: ${employee.email}'),
                    if (employee.startDate != null)
                      Text('تاريخ البدء: ${employee.startDate!.year}-${employee.startDate!.month.toString().padLeft(2, '0')}-${employee.startDate!.day.toString().padLeft(2, '0')}'),
                    if (employee.notes != null)
                      Text('ملاحظات: ${employee.notes}'),
                    const SizedBox(height: 12),
                    OutlinedButton.icon(
                      onPressed: onEdit,
                      icon: const Icon(Icons.edit_outlined),
                      label: const Text('تعديل بيانات الموظف'),
                    ),
                  ],
                ),
              ),
            );

            Widget operationsCard = Card(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text(
                      'عمليات الموظف',
                      style: Theme.of(context).textTheme.titleMedium,
                    ),
                    const SizedBox(height: 12),
                    Wrap(
                      spacing: 8,
                      runSpacing: 8,
                      children: [
                        FilledButton.tonalIcon(
                          onPressed: actionEnabled ? onProduction : null,
                          icon: const Icon(Icons.engineering_outlined),
                          label: const Text('الإنتاج اليومي'),
                        ),
                        FilledButton.tonalIcon(
                          onPressed: actionEnabled ? onExpense : null,
                          icon: const Icon(Icons.money_off_csred_rounded),
                          label: const Text('المصروف / السحب'),
                        ),
                        FilledButton.tonalIcon(
                          onPressed: actionEnabled ? onCompensation : null,
                          icon: const Icon(Icons.payments_outlined),
                          label: const Text('تعويض شهري'),
                        ),
                        FilledButton.tonalIcon(
                          onPressed: actionEnabled ? onCorrection : null,
                          icon: const Icon(Icons.edit_calendar_outlined),
                          label: const Text('تصحيح المصروف'),
                        ),
                        FilledButton.tonalIcon(
                          onPressed: actionEnabled ? onSettlement : null,
                          icon: const Icon(Icons.account_balance_outlined),
                          label: const Text('تسوية الموظف'),
                        ),
                      ],
                    ),
                    if (!actionEnabled) ...[
                      const SizedBox(height: 12),
                      const Text('خدمة العمليات المالية غير متاحة حاليًا.'),
                    ],
                  ],
                ),
              ),
            );

            Widget statementCard = Card(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text(
                      'كشف الموظف',
                      style: Theme.of(context).textTheme.titleMedium,
                    ),
                    const SizedBox(height: 8),
                    const Text('عرض الإنتاج والمصروف والتعويض والتسويات والرصيد حسب الشهر.'),
                    const SizedBox(height: 12),
                    FilledButton.icon(
                      onPressed: actionEnabled ? onStatement : null,
                      icon: const Icon(Icons.receipt_long_rounded),
                      label: const Text('فتح كشف الموظف'),
                    ),
                  ],
                ),
              ),
            );

            return SingleChildScrollView(
              padding: const EdgeInsets.all(16),
              child: constraints.maxWidth >= 900
                  ? Row(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        SizedBox(width: 320, child: basicCard),
                        const SizedBox(width: 16),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [operationsCard, const SizedBox(height: 12), statementCard],
                          ),
                        ),
                      ],
                    )
                  : Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [basicCard, const SizedBox(height: 12), operationsCard, const SizedBox(height: 12), statementCard],
                    ),
            );
          },
        ),
      ),
    );
  }
}
