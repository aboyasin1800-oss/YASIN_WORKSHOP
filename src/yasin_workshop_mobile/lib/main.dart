import 'dart:async';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_localizations/flutter_localizations.dart';
import 'package:http/http.dart' as http;
import 'package:share_plus/share_plus.dart';

import 'core/app_config.dart';
import 'core/auth/auth_session.dart';
import 'core/offline/local_sync_store.dart';
import 'core/operational_api_error.dart';
import 'core/operational_currency.dart';
import 'core/operational_pdf_file_name.dart';
import 'core/offline/sync_models.dart';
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
      if (_authController.currentUser == null) {
        _authController.restoreSession();
      }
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
    authToken:
        widget.authController.currentUser?.sessionToken ?? '',
    isOwner:
        widget.authController.currentUser?.isOwner ?? false,
    allowedScreenKeys:
        widget.authController.currentUser?.allowedScreenKeys ?? const [],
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
    final currentUser = widget.authController.currentUser;
    final isOwner = currentUser?.isOwner ?? false;
    final allowedScreenKeys = currentUser?.allowedScreenKeys.toSet() ?? <String>{};
    bool canAccess(String screenKey) => isOwner || allowedScreenKeys.contains(screenKey);

    final navigationItems = <({
      String key,
      Widget page,
      NavigationDestination destination,
    })>[
      (
        key: 'customers',
        page: CustomerModuleView(
          key: _customerModuleKey,
          apiService: _customerApiService,
        ),
        destination: const NavigationDestination(
          icon: Icon(Icons.people_alt_rounded),
          label: 'العملاء',
        ),
      ),
      (
        key: 'employees',
        page: EmployeeModuleView(
          key: _employeeModuleKey,
          apiService: _employeeApiService,
          financialApiService: _employeeFinancialApiService,
          baseUrl: _authenticatedConfig.baseUrl,
          userName: _authenticatedConfig.defaultUserName,
          authToken: _authenticatedConfig.authToken,
        ),
        destination: const NavigationDestination(
          icon: Icon(Icons.badge_rounded),
          label: 'الموظفون',
        ),
      ),
      (
        key: 'suppliers',
        page: SupplierModuleView(
          apiService: _supplierApiService,
          offlineService: _supplierOfflineService,
        ),
        destination: const NavigationDestination(
          icon: Icon(Icons.local_shipping_rounded),
          label: 'الموردون',
        ),
      ),
      (
        key: 'statements_messages',
        page: _MessagingAndStatementsView(
          customerApiService: _customerApiService,
          employeeApiService: _employeeApiService,
          supplierApiService: _supplierApiService,
          statementsApiService: _statementsApiService,
          messagingApiService: _messagingApiService,
        ),
        destination: const NavigationDestination(
          icon: Icon(Icons.message_rounded),
          label: 'الكشوف والرسائل',
        ),
      ),
      (
        key: 'revenue',
        page: RevenueSummaryScreen(apiService: _customerApiService),
        destination: const NavigationDestination(
          icon: Icon(Icons.trending_up_rounded),
          label: 'إيرادات المعمل',
        ),
      ),
      (
        key: 'settings',
        page: SettingsModuleView(
          apiService: _settingsApiService,
          authController: widget.authController,
        ),
        destination: const NavigationDestination(
          icon: Icon(Icons.settings_rounded),
          label: 'الإعدادات',
        ),
      ),
    ];

    final visibleItems = navigationItems
        .where((item) => canAccess(item.key))
        .toList(growable: false);
    final pages = visibleItems.map((item) => item.page).toList(growable: false);
    final destinations = visibleItems
        .map((item) => item.destination)
        .toList(growable: false);
    final selectedIndex = pages.isEmpty
        ? 0
        : _selectedIndex.clamp(0, pages.length - 1);


    return Scaffold(
      appBar: AppBar(
        title: const Text('معمل ياسين'),
        centerTitle: true,
        actions: [
          IconButton(
            onPressed: () async {
              await widget.authController.refreshSession();
              if (!context.mounted || visibleItems.isEmpty) return;
              final selectedKey = visibleItems[selectedIndex].key;
              switch (selectedKey) {
                case 'customers':
                  _customerModuleKey.currentState?._loadCustomers();
                  break;
                case 'employees':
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
      body: switch (pages.length) {
        0 => const Center(
            child: Text(
              'لا توجد شاشات متاحة لهذا الحساب. راجع المدير.',
              textAlign: TextAlign.center,
            ),
          ),
        1 => pages.first,
        _ => IndexedStack(index: selectedIndex, children: pages),
      },
      bottomNavigationBar: pages.length >= 2
          ? NavigationBar(
              selectedIndex: selectedIndex,
              onDestinationSelected: (index) =>
                  setState(() => _selectedIndex = index),
              destinations: destinations,
            )
          : null,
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

  bool get _canAddPieceBatches =>
      widget.apiService.config.isOwner ||
      widget.apiService.config.allowedScreenKeys
          .contains('customer_piece_batches.create');

  bool get _canAddCustomerPayments =>
      widget.apiService.config.isOwner ||
      widget.apiService.config.allowedScreenKeys
          .contains('customer_payments.create');

  bool get _canViewCustomerFinancials =>
      widget.apiService.config.isOwner ||
      widget.apiService.config.allowedScreenKeys
          .contains('customer_financials.read');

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
      await _paymentOfflineService.pushPendingPayments(
        baseUrl: widget.apiService.config.baseUrl,
        authToken: widget.apiService.config.authToken,
        userName: widget.apiService.userName,
      );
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
      try {
        final local = await _customerOfflineService.updateCustomerOffline(customer.id, result);
        if (!mounted) return;
        setState(() {
          final index = _customers.indexWhere((item) => item.id == customer.id);
          if (index >= 0) _customers[index] = local;
        });
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text('تم حفظ تحديث العميل محليًا وبانتظار المزامنة: ${local.name}')),
        );
      } catch (_) {
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text(_friendlyErrorMessage(error))),
        );
      }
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
    final saved = await showDialog<bool>(
      context: context,
      barrierDismissible: false,
      builder: (_) => CustomerPieceBatchesDialog(
        customer: customer,
        apiService: widget.apiService,
        offlineService: _pieceBatchOfflineService,
        canAddPieceBatches: _canAddPieceBatches,
        onSetMonthlyPrice: () => _showMonthlyPriceDialog(customer),
      ),
    );
    if (!mounted || saved == null) return;
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(content: Text(saved
          ? 'تم اعتماد دفعة القطع في الخادم.'
          : 'حُفظت دفعة القطع محليًا وتنتظر المزامنة.')),
    );
  }

  Future<void> _openAddCustomerPayment(Customer customer, double remainingBalance, String currency) async {
    if (!_canAddCustomerPayments) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('ليس لديك صلاحية إضافة دفعة مالية للعميل.')),
      );
      return;
    }
    final saved = await Navigator.of(context).push<bool>(
      MaterialPageRoute<bool>(
        builder: (_) => CustomerAddPaymentScreen(
          customer: customer,
          remainingBalance: remainingBalance,
          currency: currency,
          apiService: widget.apiService,
          offlineService: _paymentOfflineService,
        ),
      ),
    );
    if (!mounted || saved == null) return;
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(content: Text(saved
          ? 'تم اعتماد دفعة العميل في الخادم.'
          : 'حُفظت دفعة العميل محليًا وتنتظر المزامنة.')),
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
    if (!_canViewCustomerFinancials) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('ليس لديك صلاحية عرض كشف حساب العميل.')),
      );
      return;
    }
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
          offlineCustomerService: _customerOfflineService,
          onEdit: () => _showEditCustomerDialog(customer),
          onMonthlyPrice: () => _showMonthlyPriceDialog(customer),
          onPieceBatches: () => _showPieceBatchesDialog(customer),
          onPieces: () => _openCustomerPieces(customer),
          canAddPieceBatches: _canAddPieceBatches,
          canAddCustomerPayments: _canAddCustomerPayments,
          canViewCustomerFinancials: _canViewCustomerFinancials,
          onAddPayment: (remaining, currency) =>
              _openAddCustomerPayment(customer, remaining, currency),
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
        whatsApp: result.whatsApp,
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
                                    itemBuilder: (_) => [
                                      const PopupMenuItem(
                                        value: 'monthly',
                                        child: Text('السعر الشهري'),
                                      ),
                                      const PopupMenuItem(
                                        value: 'piece_batches',
                                        child: Text('دفعات القطع'),
                                      ),
                                      if (_canViewCustomerFinancials)
                                        const PopupMenuItem(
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
              heroTag: 'customer-create-fab',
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
    this.baseUrl = AppConfig.defaultBackendUrl,
    this.userName = 'customer-sync-proof-user',
    this.authToken = '',
  });

  final EmployeeApiServiceContract apiService;
  final EmployeeFinancialApiService? financialApiService;
  final EmployeeOfflineService? offlineService;
  final String baseUrl;
  final String userName;
  final String authToken;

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
        authToken: widget.authToken,
        userName: widget.userName,
      );
      await _offlineService.pullEmployees(
        baseUrl: widget.baseUrl,
        authToken: widget.authToken,
        userName: widget.userName,
      );
      await _financialOfflineService.pushPendingProduction(
        baseUrl: widget.baseUrl,
        authToken: widget.authToken,
        userName: widget.userName,
      );
      final financialApiService = widget.financialApiService;
      if (financialApiService != null) {
        try {
          await _financialOfflineService.pushPendingProductionCorrections(
            baseUrl: financialApiService.config.baseUrl,
            authToken: financialApiService.config.authToken,
            userName: financialApiService.userName,
            client: financialApiService.client,
          );
        } on StateError catch (error) {
          if (mounted) ScaffoldMessenger.maybeOf(context)?.showSnackBar(SnackBar(content: Text(error.message.toString())));
        } on SocketException catch (_) {
        } on TimeoutException catch (_) {
        } on http.ClientException catch (_) {}
      }
      await _financialOfflineService.pushPendingExpenses(
        baseUrl: widget.baseUrl,
        authToken: widget.authToken,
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
      if (!isNetworkSaveError(error)) {
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(error is OperationalApiException ? error.message : 'تعذر حفظ الموظف حالياً.')));
        return;
      }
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
    if (!mounted || saved == null) return;
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(content: Text(saved
          ? 'تم اعتماد إنتاج ${employee.name} في الخادم.'
          : 'حُفظ إنتاج ${employee.name} محليًا وينتظر المزامنة.')),
    );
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
    if (!mounted || saved == null) return;
    ScaffoldMessenger.of(context).showSnackBar(
      SnackBar(content: Text(saved
          ? 'تم اعتماد مصروف ${employee.name} في الخادم.'
          : 'حُفظ مصروف ${employee.name} محليًا وينتظر المزامنة.')),
    );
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
        offlineService: _financialOfflineService,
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
          financialOfflineService: _financialOfflineService,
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
      if (!isNetworkSaveError(error)) {
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(error is OperationalApiException ? error.message : 'تعذر تحديث بيانات الموظف.')));
        return;
      }
      try {
        final local = await _offlineService.updateEmployeeOffline(employee, result);
        if (!mounted) return;
        setState(() {
          final index = _employees.indexWhere((item) => item.id == employee.id);
          if (index >= 0) _employees[index] = local;
        });
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text('تم حفظ تحديث الموظف محليًا وبانتظار المزامنة: ${local.name}')),
        );
      } catch (_) {
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text('تعذر حفظ تحديث بيانات الموظف.')),
        );
      }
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
              heroTag: 'employee-create-fab',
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
      _pieceUnitRateController.text = employee.pieceUnitRate?.toStringAsFixed(2).replaceFirst(RegExp(r'\.00$'), '') ?? '';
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
                          firstDate: DateTime(1900),
                          lastDate: DateTime(2100),
                        );
                        if (picked != null) {
                          setState(() {
                            _startDate = picked;
                            if (_initialEndDate != null && picked.isAfter(_initialEndDate!)) {
                              _endDate = null;
                            }
                          });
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
                          firstDate: DateTime(1900),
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

    if (!mounted) return;
    Navigator.of(context).pop(draft);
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

  String _statementShareText() {
    final currencyValue = _value(const ['Currency', 'currency']);
    final currency = currencyValue?.toString().trim() ?? '';
    final suffix = currency.isEmpty ? '' : ' $currency';
    final totalDebits = _value(const ['TotalDebits', 'totalDebits'])?.toString() ?? '0';
    final totalCredits = _value(const ['TotalCredits', 'totalCredits'])?.toString() ?? '0';
    final balance = _value(const ['DerivedBalance', 'derivedBalance'])?.toString() ?? '-';
    final lines = <String>[
      'اسم العميل: ${widget.customer.name}',
      'فترة الكشف: $_year-${_month.toString().padLeft(2, '0')}',
    ];

    final postings = _value(const ['Lines', 'lines']);
    if (postings is List) {
      for (final line in postings.whereType<Map<String, dynamic>>()) {
        final type = line['PostingType']?.toString() ?? line['postingType']?.toString() ?? '';
        final date = line['OperationDate']?.toString() ?? line['operationDate']?.toString() ?? '-';
        final amount = line['Amount']?.toString() ?? line['amount']?.toString() ?? '0';
        if (type == 'CustomerPayment' || type == 'CustomerPaymentCorrection') {
          final direction = line['Direction']?.toString() ?? line['direction']?.toString() ?? '';
          final details = <String>[
            '${type == 'CustomerPaymentCorrection' ? 'تصحيح دفعة' : 'دفعة مالية'} بتاريخ $date',
            'المبلغ: ${type == 'CustomerPaymentCorrection' && direction == 'Debit' ? '-' : ''}$amount$suffix',
            ..._optionalStatementDetails(line),
          ];
          lines.add(details.join(' - '));
        } else {
          lines.add('استحقاق بتاريخ $date - المبلغ: $amount$suffix');
        }
      }
    }

    final batches = _value(const ['PieceBatches', 'pieceBatches']);
    if (batches is List) {
      for (final batch in batches.whereType<Map<String, dynamic>>()) {
        final date = batch['OperationDate']?.toString() ?? batch['operationDate']?.toString() ?? '-';
        final count = batch['PieceCount']?.toString() ?? batch['pieceCount']?.toString() ?? '0';
        final unit = batch['AppliedUnitPrice']?.toString() ?? batch['appliedUnitPrice']?.toString() ?? '0';
        final total = batch['TotalAmount']?.toString() ?? batch['totalAmount']?.toString() ?? '0';
        lines.add('استحقاق دفعة قطع بتاريخ $date - عدد القطع: $count - سعر القطعة: $unit$suffix - الإجمالي: $total$suffix');
      }
    }

    lines.addAll(<String>[
      'إجمالي الاستحقاقات: $totalDebits$suffix',
      'إجمالي المدفوعات: $totalCredits$suffix',
      'الرصيد المتبقي: $balance$suffix',
    ]);
    return lines.join('\n');
  }

  List<String> _optionalStatementDetails(Map<String, dynamic> line) {
    final details = <String>[];
    final method = line['PaymentMethod']?.toString() ?? line['paymentMethod']?.toString();
    final reference = line['Reference']?.toString() ?? line['reference']?.toString();
    final notes = line['Notes']?.toString() ?? line['notes']?.toString();
    if (method != null && method.trim().isNotEmpty) details.add('وسيلة الدفع: ${method.trim()}');
    if (reference != null && reference.trim().isNotEmpty) details.add('المرجع: ${reference.trim()}');
    if (notes != null && notes.trim().isNotEmpty) details.add('الملاحظات: ${notes.trim()}');
    return details;
  }

  Future<void> _shareStatement() async {
    if (_statement == null) return;
    try {
      final bytes = await widget.apiService.fetchStatementPdf(
        customerId: widget.customer.id,
        year: _year,
        month: _month,
      );
      final fileName = safePdfOwnerFileName(widget.customer.name);
      final file = File('${Directory.systemTemp.path}${Platform.pathSeparator}$fileName');
      await file.writeAsBytes(bytes, flush: true);
      await SharePlus.instance.share(ShareParams(
        title: 'مشاركة كشف العميل',
        subject: 'كشف العميل - ${widget.customer.name}',
        files: <XFile>[XFile(file.path, name: fileName, mimeType: 'application/pdf')],
      ));
    } catch (_) {
      await SharePlus.instance.share(ShareParams(
        title: 'مشاركة كشف العميل',
        subject: 'كشف العميل - ${widget.customer.name}',
        text: _statementShareText(),
      ));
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
          : type == 'CustomerPaymentCorrection'
            ? 'تصحيح دفعة العميل'
          : type == 'CustomerPieceBatchCharge'
              ? 'استحقاق دفعة قطع'
              : type;
      final currency = line['Currency']?.toString() ??
          line['currency']?.toString() ??
          '';
      final paymentMethod = line['PaymentMethod']?.toString() ??
          line['paymentMethod']?.toString();
      final reference = line['Reference']?.toString() ??
          line['reference']?.toString();
      final notes = line['Notes']?.toString() ??
          line['notes']?.toString();

      return ListTile(
        dense: true,
        title: Text('$dateLabel - $label'),
        subtitle: Text([
          direction == 'Credit' ? 'تخفيض المستحق' : 'حركة مستحق',
          if ((type == 'CustomerPayment' || type == 'CustomerPaymentCorrection') && paymentMethod != null && paymentMethod.isNotEmpty)
            'وسيلة الدفع: $paymentMethod',
          if (reference != null && reference.isNotEmpty) 'المرجع: $reference',
          if (notes != null && notes.isNotEmpty) 'ملاحظات: $notes',
        ].join('  •  ')),
        trailing: Text('${amount.toStringAsFixed(amount % 1 == 0 ? 0 : 2)} $currency'),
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
      final unitPrice = (batch['AppliedUnitPrice'] as num?)?.toDouble()
          ?? (batch['appliedUnitPrice'] as num?)?.toDouble()
          ?? 0;
      final currency = batch['Currency']?.toString()
          ?? batch['currency']?.toString()
          ?? '';
      final piecesValue = batch['Pieces'] ?? batch['pieces'];
      final pieces = piecesValue is List
          ? piecesValue.whereType<Map<String, dynamic>>().toList(growable: false)
          : const <Map<String, dynamic>>[];

      return <Widget>[
        ListTile(
          title: Text('دفعة $operationDate'),
          subtitle: Text('عدد القطع: $pieceCount  •  سعر الوحدة: ${unitPrice.toStringAsFixed(unitPrice % 1 == 0 ? 0 : 2)} $currency  •  الإجمالي: ${total.toStringAsFixed(total % 1 == 0 ? 0 : 2)} $currency'),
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
        if (_statement != null)
          FilledButton.icon(
            onPressed: _shareStatement,
            icon: const Icon(Icons.share_outlined),
            label: const Text('مشاركة كشف العميل'),
          ),
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('إغلاق'),
        ),
      ],
    );
  }
}

class CustomerInfoCard extends StatelessWidget {
  const CustomerInfoCard({
    super.key,
    required this.customer,
  });

  final Customer customer;

  @override
  Widget build(BuildContext context) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              customer.name,
              style: Theme.of(context).textTheme.headlineSmall,
            ),
            const SizedBox(height: 12),
            if (customer.contactName != null)
              Text('اسم جهة الاتصال: ${customer.contactName}'),
            if (customer.phone != null)
              Text('الهاتف: ${customer.phone}'),
            if (customer.whatsApp != null)
              Text('واتساب: ${customer.whatsApp}'),
            if (customer.email != null)
              Text('البريد الإلكتروني: ${customer.email}'),
            Text('نوع العلاقة: ${customer.relationshipType}'),
            if (customer.deliveryLocation != null)
              Text('موقع التسليم: ${customer.deliveryLocation}'),
            Text('الحالة: ${customer.status}'),
            if (customer.notes != null)
              Text('ملاحظات: ${customer.notes}'),
          ],
        ),
      ),
    );
  }
}

class _CustomerPaymentCorrectionDialog extends StatefulWidget {
  const _CustomerPaymentCorrectionDialog({required this.payment});

  final Map<String, dynamic> payment;

  @override
  State<_CustomerPaymentCorrectionDialog> createState() => _CustomerPaymentCorrectionDialogState();
}

class _CustomerPaymentCorrectionDialogState extends State<_CustomerPaymentCorrectionDialog> {
  late final TextEditingController _amount;
  late final TextEditingController _method;
  late final TextEditingController _reference;
  late final TextEditingController _notes;
  final _reason = TextEditingController();
  String? _error;

  @override
  void initState() {
    super.initState();
    String value(String lower, String upper) => (widget.payment[lower] ?? widget.payment[upper] ?? '').toString();
    _amount = TextEditingController(text: value('amount', 'Amount'));
    _method = TextEditingController(text: value('paymentMethod', 'PaymentMethod'));
    _reference = TextEditingController(text: value('reference', 'Reference'));
    _notes = TextEditingController(text: value('notes', 'Notes'));
  }

  @override
  void dispose() {
    _amount.dispose();
    _method.dispose();
    _reference.dispose();
    _notes.dispose();
    _reason.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: const Text('تصحيح دفعة العميل'),
    content: SingleChildScrollView(child: Column(mainAxisSize: MainAxisSize.min, children: [
      TextField(controller: _amount, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'المبلغ')),
      TextField(controller: _method, decoration: const InputDecoration(labelText: 'وسيلة الدفع')),
      TextField(controller: _reference, decoration: const InputDecoration(labelText: 'المرجع')),
      TextField(controller: _notes, decoration: const InputDecoration(labelText: 'ملاحظات')),
      TextField(controller: _reason, decoration: const InputDecoration(labelText: 'سبب التصحيح')),
      if (_error != null) Text(_error!),
    ])),
    actions: [
      TextButton(onPressed: () => Navigator.pop(context), child: const Text('إلغاء')),
      FilledButton(onPressed: () {
        final amount = double.tryParse(_amount.text.trim());
        if (amount == null || !amount.isFinite || amount <= 0 || _reason.text.trim().isEmpty) {
          setState(() => _error = 'أدخل مبلغًا صحيحًا وسبب التصحيح.');
          return;
        }
        Navigator.pop(context, {
          'amount': amount, 'paymentMethod': _method.text.trim(), 'reference': _reference.text.trim(),
          'notes': _notes.text.trim(), 'reason': _reason.text.trim(),
        });
      }, child: const Text('حفظ')),
    ],
  );
}

class CustomerDetailsScreen extends StatefulWidget {
  const CustomerDetailsScreen({
    super.key,
    required this.customer,
    required this.apiService,
    required this.offlinePieceBatchService,
    required this.offlinePaymentService,
    required this.offlineCustomerService,
    required this.onEdit,
    required this.onMonthlyPrice,
    required this.onPieceBatches,
    required this.onPieces,
    required this.onAddPayment,
    required this.onStatement,
    this.canAddPieceBatches = true,
    this.canAddCustomerPayments = true,
    this.canViewCustomerFinancials = true,
  });

  final Customer customer;
  final CustomerApiService apiService;
  final CustomerPieceBatchOfflineService offlinePieceBatchService;
  final CustomerPaymentOfflineService offlinePaymentService;
  final CustomerOfflineService offlineCustomerService;
  final Future<void> Function() onEdit;
  final VoidCallback onMonthlyPrice;
  final VoidCallback onPieceBatches;
  final VoidCallback onPieces;
  final Future<void> Function(double remainingBalance, String currency) onAddPayment;
  final VoidCallback onStatement;
  final bool canAddPieceBatches;
  final bool canAddCustomerPayments;
  final bool canViewCustomerFinancials;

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
      String? correctionError;
      await widget.offlineCustomerService.pushPendingCustomers(
        baseUrl: widget.apiService.config.baseUrl,
        authToken: widget.apiService.config.authToken,
        userName: widget.apiService.userName,
      );
      await widget.offlinePieceBatchService.pushPendingPieceBatches(
        baseUrl: widget.apiService.config.baseUrl,
        authToken: widget.apiService.config.authToken,
        userName: widget.apiService.userName,
      );
      if (widget.canAddPieceBatches) {
        try {
          await widget.offlinePieceBatchService.pushPendingPieceCorrections(
            customerId: _customer.id,
            baseUrl: widget.apiService.config.baseUrl,
            authToken: widget.apiService.config.authToken,
            userName: widget.apiService.userName,
            client: widget.apiService.client,
          );
        } on StateError catch (error) {
          correctionError = error.message.toString();
        }
      }
      await widget.offlinePieceBatchService.pullPieceBatches(
        baseUrl: widget.apiService.config.baseUrl,
        authToken: widget.apiService.config.authToken,
        userName: widget.apiService.userName,
      );
      if (widget.canAddCustomerPayments || widget.canViewCustomerFinancials) {
        await widget.offlinePaymentService.pushPendingPayments(
          baseUrl: widget.apiService.config.baseUrl,
          authToken: widget.apiService.config.authToken,
          userName: widget.apiService.userName,
        );
      }
      if (widget.canAddCustomerPayments) {
        try {
          await widget.offlinePaymentService.pushPendingPaymentCorrections(
            customerId: _customer.id, baseUrl: widget.apiService.config.baseUrl,
            authToken: widget.apiService.config.authToken, userName: widget.apiService.userName,
            client: widget.apiService.client,
          );
        } on StateError catch (error) {
          correctionError = error.message.toString();
        }
      }

      final customer = await widget.apiService.fetchCustomer(_customer.id);
      final prices = await widget.apiService.fetchMonthlyPrices(
        customerId: _customer.id,
      );
      final batches = await widget.apiService.fetchPieceBatches(
        customerId: _customer.id,
      );
      final mergedPayments = <Map<String, dynamic>>[];
      if (widget.canViewCustomerFinancials) {
        final payments = await widget.apiService.fetchPayments(
          customerId: _customer.id,
        );
        await widget.offlinePaymentService.cacheOfficialPayments(_customer.id, widget.apiService.userName, payments);
        final localPayments = await widget.offlinePaymentService.getLocalPayments(_customer.id);
        mergedPayments.addAll(payments);
        final officialKeys = payments
            .map((payment) => payment['IdempotencyKey']?.toString() ?? payment['idempotencyKey']?.toString())
            .whereType<String>()
            .toSet();
        for (final local in localPayments) {
          if (local.syncState == SyncState.synced) continue;
          if (officialKeys.contains(local.idempotencyKey)) continue;
          mergedPayments.add(<String, dynamic>{
            'Id': local.paymentId,
            'OperationDate': local.operationDate.toIso8601String(),
            'Amount': local.amount,
            'PaymentMethod': local.paymentMethod,
            'Reference': local.reference,
            'Notes': local.notes,
            'currency': local.currency,
            'syncState': local.syncState.name,
          });
        }
      }

      if (!mounted) return;
      setState(() {
        _customer = customer;
        _monthlyPrices = prices;
        _pieceBatches = batches;
        _payments = mergedPayments;
        _errorMessage = correctionError;
        _isLoading = false;
      });
    } catch (error) {
      if (error is! SocketException && error is! TimeoutException && error is! http.ClientException) {
        if (!mounted) return;
        setState(() {
          _payments = const [];
          _isLoading = false;
          _errorMessage = 'تعذر تحميل بيانات العميل؛ تحقق من الصلاحية والاتصال.';
        });
        return;
      }
      try {
        final localCustomer = await widget.offlineCustomerService.getLocalCustomer(_customer.id);
        final localBatches = await widget.offlinePieceBatchService
            .getLocalPieceBatches(_customer.id);
        final localPayments = widget.canViewCustomerFinancials
            ? await widget.offlinePaymentService.getLocalPayments(_customer.id)
            : const <LocalCustomerPaymentRecord>[];
        final officialPayments = widget.canViewCustomerFinancials
          ? await widget.offlinePaymentService.getCachedOfficialPayments(_customer.id, widget.apiService.userName)
          : <Map<String, dynamic>>[];
        if (!mounted) return;
        setState(() {
          if (localCustomer != null) _customer = localCustomer;
          _pieceBatches = localBatches
              .map((batch) => <String, dynamic>{
                    'id': batch.batchId,
                    'operationDate': batch.operationDate.toIso8601String(),
                    'pieceCount': batch.pieceCount,
                    'appliedUnitPrice': batch.appliedUnitPrice,
                    'totalAmount': batch.totalAmount,
                    'currency': batch.currency,
                    'syncState': batch.syncState.name,
                  })
              .toList(growable: false);
          _payments = widget.canViewCustomerFinancials
              ? [...officialPayments, ...localPayments.where((payment) => payment.syncState != SyncState.synced)
              .map((payment) => <String, dynamic>{
                    'Id': payment.paymentId,
                    'OperationDate': payment.operationDate.toIso8601String(),
                    'Amount': payment.amount,
                    'PaymentMethod': payment.paymentMethod,
                    'Reference': payment.reference,
                    'Notes': payment.notes,
                    'currency': payment.currency,
                    'syncState': payment.syncState.name,
                  })
              ]
              : const <Map<String, dynamic>>[];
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

  Future<void> _correctPayment(Map<String, dynamic> payment) async {
    final result = await showDialog<Map<String, dynamic>>(
      context: context, builder: (_) => _CustomerPaymentCorrectionDialog(payment: payment),
    );
    if (result == null || !mounted) return;
    String message;
    try {
      await widget.offlinePaymentService.queuePaymentCorrection(
        customerId: _customer.id, paymentId: (payment['id'] ?? payment['Id']).toString(),
        expectedVersion: (payment['version'] ?? payment['Version']).toString(),
        amount: result['amount'] as double, paymentMethod: result['paymentMethod'] as String?,
        reference: result['reference'] as String?, notes: result['notes'] as String?,
        reason: result['reason'] as String, userName: widget.apiService.userName,
      );
      try {
        final pushed = await widget.offlinePaymentService.pushPendingPaymentCorrections(
          customerId: _customer.id, baseUrl: widget.apiService.config.baseUrl,
          authToken: widget.apiService.config.authToken, userName: widget.apiService.userName,
          client: widget.apiService.client,
        );
        message = pushed > 0 ? 'تم اعتماد التصحيح.' : 'التصحيح بانتظار المزامنة.';
      } on StateError catch (error) {
        message = error.message.toString();
      } catch (_) {
        message = 'التصحيح بانتظار المزامنة.';
      }
    } on StateError catch (error) {
      message = error.message.toString();
    }
    if (!mounted) return;
    ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(message)));
    await _load();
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
      final sync = batch['syncState']?.toString() ??
          batch['SyncState']?.toString();
      if (sync != null && sync != 'synced') return total;
      final amount = (batch['totalAmount'] as num?)?.toDouble() ??
          (batch['TotalAmount'] as num?)?.toDouble() ?? 0;
      return total + amount;
    });
  }

  double get _totalPayments {
    return _payments.fold<double>(0, (total, payment) {
      final sync = payment['syncState']?.toString() ??
          payment['SyncState']?.toString();
      if (sync != null && sync != 'synced') return total;
      final amount = (payment['Amount'] as num?)?.toDouble() ??
          (payment['amount'] as num?)?.toDouble() ?? 0;
      return total + amount;
    });
  }

  double get _remainingBalance {
    final remaining = _totalCharges - _totalPayments;
    return remaining > 0 ? remaining : 0;
  }

  String _currencyFromMap(Map<String, dynamic> map) {
    final value = map['Currency']?.toString() ?? map['currency']?.toString();
    final normalized = value?.trim() ?? '';
    return normalized.isEmpty ? '' : yasinWorkshopCurrencyDisplay(normalized);
  }

  String get _currency {
    for (final price in _monthlyPrices) {
      final value = _currencyFromMap(price);
      if (value.isNotEmpty) return value;
    }
    for (final batch in _pieceBatches) {
      final value = batch['currency']?.toString() ?? batch['Currency']?.toString();
      if (value != null && value.trim().isNotEmpty) return value.trim();
    }
    for (final payment in _payments) {
      final value = payment['currency']?.toString() ?? payment['Currency']?.toString();
      if (value != null && value.trim().isNotEmpty) return value.trim();
    }
    return '';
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
            onPressed: () async {
            await widget.onEdit();
            await _load();
          },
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
                    CustomerInfoCard(customer: _customer),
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
                                  : '${(currentPrice['MonthlyRate'] ?? currentPrice['monthlyRate'] ?? '-')}${_currencyFromMap(currentPrice).isEmpty ? '' : ' ${_currencyFromMap(currentPrice)}'}',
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
                                final unitPrice = (batch['appliedUnitPrice'] as num?)?.toDouble() ??
                                    (batch['AppliedUnitPrice'] as num?)?.toDouble() ?? 0;
                                final currency = batch['currency']?.toString() ??
                                    batch['Currency']?.toString() ?? '';
                                final sync = batch['syncState']?.toString() ??
                                    batch['SyncState']?.toString() ?? '-';
                                return ListTile(
                                  contentPadding: EdgeInsets.zero,
                                  title: Text('دفعة ${_batchDate(batch)}'),
                                  subtitle: Text('عدد القطع: $count  •  سعر الوحدة: ${unitPrice.toStringAsFixed(2)} $currency  •  الإجمالي: ${total.toStringAsFixed(2)} $currency'),
                                  trailing: Text(sync),
                                  onTap: widget.onPieceBatches,
                                );
                              }),
                            const SizedBox(height: 8),
                            FilledButton.icon(
                              onPressed: widget.canAddPieceBatches
                                  ? widget.onPieceBatches
                                  : null,
                              icon: const Icon(Icons.inventory_2_outlined),
                              label: Text(widget.canAddPieceBatches
                                  ? 'عرض وإضافة دفعات القطع'
                                  : 'عرض دفعات القطع'),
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
                    if (widget.canViewCustomerFinancials)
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
                            Text('إجمالي المستحقات: ${_totalCharges.toStringAsFixed(2)} $_currency'),
                            Text('إجمالي المدفوع: ${_totalPayments.toStringAsFixed(2)} $_currency'),
                            Text('الرصيد المتبقي: ${_remainingBalance.toStringAsFixed(2)} $_currency'),
                            const SizedBox(height: 8),
                            if (_payments.isEmpty)
                              const Text('لا توجد دفعات مالية مسجلة.')
                            else
                              ..._payments.take(5).map((payment) {
                                final amount = (payment['Amount'] as num?)?.toDouble() ??
                                    (payment['amount'] as num?)?.toDouble() ?? 0;
                                final paymentMethod = payment['PaymentMethod']?.toString() ??
                                    payment['paymentMethod']?.toString();
                                final reference = payment['Reference']?.toString() ??
                                    payment['reference']?.toString();
                                final notes = payment['Notes']?.toString() ??
                                    payment['notes']?.toString();
                                final currency = payment['currency']?.toString() ??
                                    payment['Currency']?.toString() ?? payment['currency']?.toString() ?? '';
                                final sync = payment['syncState']?.toString() ??
                                    payment['SyncState']?.toString() ?? 'synced';
                                return ListTile(
                                  contentPadding: EdgeInsets.zero,
                                  title: Text('دفعة مالية ${_paymentDate(payment)}'),
                                  subtitle: Text([
                                    'المبلغ: ${amount.toStringAsFixed(2)} $currency',
                                    if (paymentMethod != null && paymentMethod.isNotEmpty)
                                      'وسيلة الدفع: $paymentMethod',
                                    if (reference != null && reference.isNotEmpty)
                                      'المرجع: $reference',
                                    if (notes != null && notes.isNotEmpty)
                                      'ملاحظة: $notes',
                                  ].join('  •  ')),
                                  trailing: widget.canAddCustomerPayments && sync == 'synced' &&
                                          (payment['version'] ?? payment['Version']) != null
                                      ? IconButton(
                                          tooltip: 'تصحيح الدفعة', icon: const Icon(Icons.edit_outlined),
                                          onPressed: () => _correctPayment(payment),
                                        )
                                      : Text(sync == 'pending' || sync == 'syncing' ? 'بانتظار المزامنة' : sync),
                                );
                              }),
                            const SizedBox(height: 8),
                            FilledButton.icon(
                              onPressed: widget.canAddCustomerPayments
                                  ? () async {
                                      await widget.onAddPayment(_remainingBalance, _currency);
                                      await _load();
                                    }
                                  : null,
                              icon: const Icon(Icons.payments_outlined),
                              label: const Text('إضافة دفعة مالية'),
                            ),
                            ],
                          ),
                        ),
                      )
                    else
                      const SizedBox.shrink(),
                    if (widget.canViewCustomerFinancials)
                      const SizedBox(height: 12)
                    else
                      const SizedBox.shrink(),
                    if (widget.canViewCustomerFinancials)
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
                    )
                    else
                      const SizedBox.shrink(),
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

class EmployeeDetailsScreen extends StatefulWidget {
  const EmployeeDetailsScreen({
    super.key,
    required this.employee,
    required this.apiService,
    required this.financialApiService,
    this.financialOfflineService,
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
  final EmployeeFinancialOfflineService? financialOfflineService;
  final VoidCallback onEdit;
  final FutureOr<void> Function() onProduction;
  final FutureOr<void> Function() onExpense;
  final FutureOr<void> Function() onCompensation;
  final FutureOr<void> Function() onCorrection;
  final FutureOr<void> Function() onSettlement;
  final FutureOr<void> Function() onStatement;

  @override
  State<EmployeeDetailsScreen> createState() => _EmployeeDetailsScreenState();
}

class _EmployeeDetailsScreenState extends State<EmployeeDetailsScreen> {
  int _summaryRevision = 0;

  Future<void> _runOperation(FutureOr<void> Function() operation) async {
    await operation();
    if (mounted) setState(() => _summaryRevision++);
  }

  @override
  Widget build(BuildContext context) {
    final employee = widget.employee;
    final financialApiService = widget.financialApiService;
    final onEdit = widget.onEdit;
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
                    if (employee.endDate != null)
                      Text('تاريخ النهاية: ${employee.endDate!.year}-${employee.endDate!.month.toString().padLeft(2, '0')}-${employee.endDate!.day.toString().padLeft(2, '0')}'),
                    if (employee.pieceUnitRate != null)
                      Text('سعر القطعة: ${employee.pieceUnitRate!.toStringAsFixed(2)} $yasinWorkshopCurrencyDisplayName'),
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
                          onPressed: actionEnabled ? () => _runOperation(widget.onProduction) : null,
                          icon: const Icon(Icons.engineering_outlined),
                          label: const Text('الإنتاج اليومي'),
                        ),
                        FilledButton.tonalIcon(
                          onPressed: actionEnabled ? () => _runOperation(widget.onExpense) : null,
                          icon: const Icon(Icons.money_off_csred_rounded),
                          label: const Text('المصروف / السحب'),
                        ),
                        FilledButton.tonalIcon(
                          onPressed: actionEnabled ? () => _runOperation(widget.onCompensation) : null,
                          icon: const Icon(Icons.payments_outlined),
                          label: const Text('تعويض شهري'),
                        ),
                        FilledButton.tonalIcon(
                          onPressed: actionEnabled ? () => _runOperation(widget.onCorrection) : null,
                          icon: const Icon(Icons.edit_calendar_outlined),
                          label: const Text('تصحيح المصروف'),
                        ),
                        FilledButton.tonalIcon(
                          onPressed: actionEnabled ? () => _runOperation(widget.onSettlement) : null,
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
                      onPressed: actionEnabled ? () => _runOperation(widget.onStatement) : null,
                      icon: const Icon(Icons.receipt_long_rounded),
                      label: const Text('فتح كشف الموظف'),
                    ),
                  ],
                ),
              ),
            );

            return SingleChildScrollView(
              padding: const EdgeInsets.all(16),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  if (financialApiService != null) ...[
                    EmployeeAccountSummary(key: ValueKey(_summaryRevision), employee: employee, apiService: financialApiService, offlineService: widget.financialOfflineService),
                    const SizedBox(height: 12),
                  ],
                  constraints.maxWidth >= 900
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
                ],
              ),
            );
          },
        ),
      ),
    );
  }
}
