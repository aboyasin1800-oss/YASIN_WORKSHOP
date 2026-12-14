import 'package:flutter/material.dart';

import '../../core/operational_api_error.dart';
import '../../core/operational_ui.dart';
import '../customers/models/customer.dart';
import '../customers/services/customer_api_service.dart';
import '../employees/models/employee.dart';
import '../employees/services/employee_api_service.dart';
import '../messaging/messaging_api_service.dart';
import '../suppliers/models/supplier.dart';
import '../suppliers/services/supplier_api_service.dart';
import 'statements_api_service.dart';

class StatementModuleView extends StatefulWidget {
  const StatementModuleView({
    super.key,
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
  State<StatementModuleView> createState() => StatementModuleViewState();
}

class StatementModuleViewState extends State<StatementModuleView> {
  String _sourceType = 'customer';
  bool _isLoadingEntities = true;
  bool _isLoadingStatement = false;
  String? _errorMessage;
  String? _statementError;
  Map<String, dynamic>? _statement;

  final List<Customer> _customers = [];
  final List<Employee> _employees = [];
  final List<Supplier> _suppliers = [];
  String? _selectedId;
  int _year = DateTime.now().year;
  int _month = DateTime.now().month;
  DateTime _from = DateTime(DateTime.now().year, DateTime.now().month, 1);
  DateTime _to = DateTime.now();

  @override
  void initState() {
    super.initState();
    _loadEntities();
  }

  Future<void> _loadEntities() async {
    setState(() {
      _isLoadingEntities = true;
      _errorMessage = null;
    });

    try {
      final customers = await widget.customerApiService.fetchCustomers();
      final employees = await widget.employeeApiService.fetchEmployees();
      final suppliers = await widget.supplierApiService.fetchSuppliers();
      if (!mounted) return;
      _customers
        ..clear()
        ..addAll(customers);
      _employees
        ..clear()
        ..addAll(employees);
      _suppliers
        ..clear()
        ..addAll(suppliers);
      setState(() {
        _isLoadingEntities = false;
        _selectedId = _firstSelectedId();
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isLoadingEntities = false;
        _errorMessage = error is OperationalApiException
            ? error.message
            : 'تعذر تحميل الكيانات للكشوف.';
      });
    }
  }

  String? _firstSelectedId() {
    switch (_sourceType) {
      case 'employee':
        return _employees.isEmpty ? null : _employees.first.id;
      case 'supplier':
        return _suppliers.isEmpty ? null : _suppliers.first.id;
      default:
        return _customers.isEmpty ? null : _customers.first.id;
    }
  }

  void _changeSource(String? value) {
    if (value == null) return;
    setState(() {
      _sourceType = value;
      _selectedId = _firstSelectedId();
      _statement = null;
      _statementError = null;
    });
  }

  Future<void> _loadStatement() async {
    if (_selectedId == null || _selectedId!.isEmpty) {
      setState(() => _statementError = 'اختر كيانا قبل عرض الكشف.');
      return;
    }

    setState(() {
      _isLoadingStatement = true;
      _statementError = null;
      _statement = null;
    });

    try {
      Map<String, dynamic> statement;
      switch (_sourceType) {
        case 'employee':
          statement = await widget.statementsApiService.employee(
            employeeId: _selectedId!,
            year: _year,
            month: _month,
          );
          break;
        case 'supplier':
          statement = await widget.statementsApiService.supplier(
            supplierId: _selectedId!,
            from: _from,
            to: _to,
          );
          break;
        default:
          statement = await widget.statementsApiService.customer(
            customerId: _selectedId!,
            year: _year,
            month: _month,
          );
      }

      if (!mounted) return;
      setState(() {
        _statement = statement;
        _isLoadingStatement = false;
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isLoadingStatement = false;
        _statementError = error is OperationalApiException
            ? error.message
            : 'تعذر تحميل الكشف.';
      });
    }
  }

  Future<String?> _selectedWhatsApp() async {
    if (_selectedId == null || _selectedId!.isEmpty) return null;

    final fromList = switch (_sourceType) {
      'employee' => _employees
          .where((item) => item.id == _selectedId)
          .firstOrNull
          ?.whatsApp,
      'supplier' => _suppliers
          .where((item) => item.id == _selectedId)
          .firstOrNull
          ?.whatsApp,
      _ => _customers
          .where((item) => item.id == _selectedId)
          .firstOrNull
          ?.whatsApp,
    };

    if (fromList?.trim().isNotEmpty == true) return fromList!.trim();

    try {
      switch (_sourceType) {
        case 'employee':
          final employee = await widget.employeeApiService.fetchEmployee(_selectedId!);
          return employee.whatsApp?.trim();
        case 'supplier':
          final supplier = await widget.supplierApiService.fetchSupplier(_selectedId!);
          return supplier.whatsApp?.trim();
        default:
          final customer = await widget.customerApiService.fetchCustomer(_selectedId!);
          return customer.whatsApp?.trim();
      }
    } catch (_) {
      return null;
    }
  }

  Future<void> _sendStatementPdf() async {
    if (_selectedId == null || _selectedId!.isEmpty) return;
    if (_statement == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('اعرض الكشف أولًا قبل إرسال ملف PDF.')),
      );
      return;
    }

    final whatsApp = (await _selectedWhatsApp())?.trim();
    if (whatsApp == null || whatsApp.isEmpty) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('لا يوجد رقم WhatsApp رسمي للشخص المختار.')), 
      );
      return;
    }

    try {
      final Map<String, dynamic> result;
      if (_sourceType == 'supplier') {
        final confirmed = await showDialog<bool>(
          context: context,
          barrierDismissible: false,
          builder: (_) => AlertDialog(
            title: const Text('إرسال كشف المورد؟'),
            content: const Text(
              'سيتم إنشاء PDF للفترة المحددة ووضع رسالة واحدة فقط في Outbox. لن يتم إرسال رسالة WhatsApp مباشرة من هذه الشاشة.',
            ),
            actions: [
              TextButton(
                onPressed: () => Navigator.of(context).pop(false),
                child: const Text('إلغاء'),
              ),
              FilledButton(
                onPressed: () => Navigator.of(context).pop(true),
                child: const Text('تأكيد وإنشاء الكشف'),
              ),
            ],
          ),
        );
        if (confirmed != true) return;

        result = await widget.messagingApiService.queueSupplierStatement(
          supplierId: _selectedId!,
          from: _from,
          to: _to,
        );
      } else {
        result = await widget.messagingApiService.queueStatement(
          sourceType: _sourceType,
          sourceReference: _selectedId!,
          year: _year,
          month: _month,
        );
      }

      if (!mounted) return;
      final status = (result['Status'] ?? result['status'] ?? '-').toString();
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('تم وضع ملف كشف PDF في الطابور: ${_arabicMessageStatus(status)}')),
      );
    } catch (error) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            error is OperationalApiException
                ? error.message
                : 'تعذر وضع كشف PDF في طابور الرسائل.',
          ),
        ),
      );
    }
  }

  String _arabicMessageStatus(String status) {
    switch (status.toLowerCase()) {
      case 'queued':
        return 'بانتظار المعالجة';
      case 'processing':
        return 'قيد المعالجة';
      case 'retryscheduled':
        return 'إعادة مجدولة';
      case 'sent':
        return 'تم التسليم من المنفذ المسجل';
      case 'failed':
        return 'فشل';
      default:
        return status;
    }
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
    if (_isLoadingEntities) {
      return const OperationalLoadingPanel(label: 'جارٍ تحميل الكشوف...');
    }
    if (_errorMessage != null) {
      return OperationalErrorPanel(
        message: _errorMessage!,
        onRetry: _loadEntities,
      );
    }

    final entityItems = switch (_sourceType) {
      'employee' => _employees
          .map((item) => DropdownMenuItem<String>(
                value: item.id,
                child: Text(item.name),
              ))
          .toList(),
      'supplier' => _suppliers
          .map((item) => DropdownMenuItem<String>(
                value: item.id,
                child: Text(item.name),
              ))
          .toList(),
      _ => _customers
          .map((item) => DropdownMenuItem<String>(
                value: item.id,
                child: Text(item.name),
              ))
          .toList(),
    };

    return SafeArea(
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            OperationalSectionCard(
              title: 'تحديد الكشف',
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  DropdownButtonFormField<String>(
                    initialValue: _sourceType,
                    decoration: const InputDecoration(labelText: 'نوع الكشف'),
                    items: const [
                      DropdownMenuItem(value: 'customer', child: Text('عميل')),
                      DropdownMenuItem(value: 'employee', child: Text('موظف')),
                      DropdownMenuItem(value: 'supplier', child: Text('مورد')),
                    ],
                    onChanged: _changeSource,
                  ),
                  const SizedBox(height: 12),
                  DropdownButtonFormField<String>(
                    initialValue: _selectedId,
                    decoration: const InputDecoration(labelText: 'الكيان'),
                    items: entityItems,
                    onChanged: (value) => setState(() {
                      _selectedId = value;
                      _statement = null;
                    }),
                  ),
                  const SizedBox(height: 12),
                  if (_sourceType == 'supplier')
                    Row(
                      children: [
                        Expanded(
                          child: OutlinedButton(
                            onPressed: () async {
                              final picked = await showDatePicker(
                                context: context,
                                initialDate: _from,
                                firstDate: DateTime(2020),
                                lastDate: DateTime(2100),
                              );
                              if (picked != null) {
                                setState(() => _from = picked);
                              }
                            },
                            child: Text('من: ${_from.year}-${_from.month}-${_from.day}'),
                          ),
                        ),
                        const SizedBox(width: 8),
                        Expanded(
                          child: OutlinedButton(
                            onPressed: () async {
                              final picked = await showDatePicker(
                                context: context,
                                initialDate: _to,
                                firstDate: DateTime(2020),
                                lastDate: DateTime(2100),
                              );
                              if (picked != null) {
                                setState(() => _to = picked);
                              }
                            },
                            child: Text('إلى: ${_to.year}-${_to.month}-${_to.day}'),
                          ),
                        ),
                      ],
                    )
                  else
                    Row(
                      children: [
                        Expanded(
                          child: DropdownButtonFormField<int>(
                            initialValue: _year,
                            decoration: const InputDecoration(labelText: 'السنة'),
                            items: List.generate(11, (index) {
                              final year = DateTime.now().year - 10 + index;
                              return DropdownMenuItem(value: year, child: Text('$year'));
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
                              return DropdownMenuItem(value: month, child: Text('$month'));
                            }),
                            onChanged: (value) {
                              if (value != null) setState(() => _month = value);
                            },
                          ),
                        ),
                      ],
                    ),
                  const SizedBox(height: 12),
                  Row(
                    children: [
                      Expanded(
                        child: FilledButton.icon(
                          onPressed: _isLoadingStatement ? null : _loadStatement,
                          icon: const Icon(Icons.receipt_long_rounded),
                          label: const Text('عرض الكشف'),
                        ),
                      ),
                      const SizedBox(width: 8),
                      Expanded(
                        child: OutlinedButton.icon(
                          onPressed: _isLoadingStatement || _statement == null
                              ? null
                              : _sendStatementPdf,
                          icon: const Icon(Icons.picture_as_pdf_rounded),
                          label: const Text('إرسال الكشف'),
                        ),
                      ),
                    ],
                  ),
                ],
              ),
            ),
            const SizedBox(height: 12),
            Expanded(
              child: _isLoadingStatement
                  ? const OperationalLoadingPanel(label: 'جارٍ تحميل الكشف...')
                  : _statementError != null
                      ? OperationalErrorPanel(
                          message: _statementError!,
                          onRetry: _loadStatement,
                        )
                      : _statement == null
                          ? const OperationalEmptyPanel(
                              message: 'اختر الفترة لعرض كشف موحد.',
                            )
                          : ListView(
                              children: [
                                OperationalSectionCard(
                                  title: 'بيانات الكشف',
                                  child: Column(
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Text('العملة: ${_value(const ['Currency', 'currency']) ?? '-'}'),
                                      Text('الرصيد المشتق: ${_value(const ['DerivedBalance', 'derivedBalance']) ?? '-'}'),
                                      Text('الرصيد المستحق: ${_value(const ['OutstandingBalance', 'outstandingBalance', 'OutstandingDebt']) ?? '-'}'),
                                      Text('الفترة: ${_value(const ['Year', 'year']) ?? _year} / ${_value(const ['Month', 'month']) ?? (_sourceType == 'supplier' ? '-' : _month)}'),
                                    ],
                                  ),
                                ),
                              ],
                            ),
            ),
          ],
        ),
      ),
    );
  }
}
