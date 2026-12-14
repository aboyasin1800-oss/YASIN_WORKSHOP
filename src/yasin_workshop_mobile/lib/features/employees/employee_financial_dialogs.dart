import 'dart:io';

import 'package:flutter/material.dart';
import 'package:share_plus/share_plus.dart';

import '../../core/operational_api_error.dart';
import '../../core/operational_ui.dart';
import 'models/employee.dart';
import 'services/employee_financial_api_service.dart';
import 'services/employee_financial_offline_service.dart';

class EmployeeProductionDialog extends StatefulWidget {
  const EmployeeProductionDialog({
    super.key,
    required this.employee,
    required this.apiService,
    this.offlineService,
  });

  final Employee employee;
  final EmployeeFinancialApiService apiService;
  final EmployeeFinancialOfflineService? offlineService;

  @override
  State<EmployeeProductionDialog> createState() =>
      _EmployeeProductionDialogState();
}

class _EmployeeProductionDialogState extends State<EmployeeProductionDialog> {
  final _formKey = GlobalKey<FormState>();
  final _quantityController = TextEditingController();
  final _notesController = TextEditingController();
  DateTime _operationDate = DateTime.now();
  bool _isSaving = false;
  bool _isLoadingRate = true;
  double? _effectiveUnitRate;
  String? _errorMessage;

  @override
  void initState() {
    super.initState();
    _loadEffectiveUnitRate();
  }

  Future<void> _loadEffectiveUnitRate() async {
    setState(() {
      _isLoadingRate = true;
      _errorMessage = null;
    });

    try {
      final response = await widget.apiService.fetchEffectivePieceRate(
        employeeId: widget.employee.id,
        year: _operationDate.year,
        month: _operationDate.month,
      );
      final rate = (response['unitRate'] as num?)?.toDouble() ??
          (response['UnitRate'] as num?)?.toDouble();
      if (!mounted) return;
      setState(() {
        _effectiveUnitRate = rate;
        _isLoadingRate = false;
      });
      if (rate != null) {
        await widget.offlineService?.cacheEffectivePieceRate(
          employeeId: widget.employee.id,
          year: _operationDate.year,
          month: _operationDate.month,
          unitRate: rate,
        );
      }
    } catch (_) {
      if (!mounted) return;
      final cachedRate = await widget.offlineService?.getEffectivePieceRate(
        employeeId: widget.employee.id,
        year: _operationDate.year,
        month: _operationDate.month,
      );
      if (!mounted) return;
      setState(() {
        _effectiveUnitRate = cachedRate;
        _isLoadingRate = false;
        _errorMessage = cachedRate == null
            ? 'تعذر تحميل سعر القطعة الرسمي لهذه الفترة.'
            : 'يعرض سعر القطعة الرسمي الأخير المحفوظ محليًا.';
      });
    }
  }

  @override
  void dispose() {
    _quantityController.dispose();
    _notesController.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!(_formKey.currentState?.validate() ?? false) || _isSaving) return;
    if (_effectiveUnitRate == null) {
      setState(() => _errorMessage = 'لا يوجد سعر قطعة رسمي فعال لهذه الفترة.');
      return;
    }

    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });

    final idempotencyKey =
        'employee-production-${widget.employee.id}-${DateTime.now().microsecondsSinceEpoch}';

    try {
      await widget.apiService.createProduction(
        employeeId: widget.employee.id,
        operationDate: _operationDate,
        quantity: double.parse(_quantityController.text.trim()),
        notes: _notesController.text.trim().isEmpty
            ? null
            : _notesController.text.trim(),
        idempotencyKey: idempotencyKey,
      );
      if (!mounted) return;
      Navigator.of(context).pop(true);
    } catch (error) {
      try {
        await widget.offlineService?.saveProductionOffline(
          employeeId: widget.employee.id,
          operationDate: _operationDate,
          quantity: double.parse(_quantityController.text.trim()),
          resolvedUnitRate: _effectiveUnitRate!,
          createdBy: widget.apiService.userName,
          notes: _notesController.text.trim().isEmpty
              ? null
              : _notesController.text.trim(),
          idempotencyKey: idempotencyKey,
        );
        if (!mounted) return;
        Navigator.of(context).pop(true);
        return;
      } catch (_) {}

      if (!mounted) return;
      setState(() {
        _isSaving = false;
        _errorMessage = error is OperationalApiException
            ? error.message
            : 'تعذر تسجيل إنتاج الموظف.';
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final size = MediaQuery.sizeOf(context);
    final narrow = size.width < 600;
    return AlertDialog(
      insetPadding: EdgeInsets.symmetric(horizontal: narrow ? 8 : 24, vertical: narrow ? 8 : 24),
      title: Text('إنتاج يومي - ${widget.employee.name}'),
      content: SizedBox(
        width: narrow ? size.width - 16 : 460,
        child: SingleChildScrollView(
          child: Form(
            key: _formKey,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                if (_errorMessage != null)
                  Text(
                    _errorMessage!,
                    style: TextStyle(color: Theme.of(context).colorScheme.error),
                  ),
                OutlinedButton.icon(
                  onPressed: () async {
                    final picked = await showDatePicker(
                      context: context,
                      initialDate: _operationDate,
                      firstDate: DateTime(2020),
                      lastDate: DateTime(2100),
                    );
                    if (picked != null) {
                      setState(() => _operationDate = picked);
                      _loadEffectiveUnitRate();
                    }
                  },
                  icon: const Icon(Icons.calendar_today_rounded),
                  label: Text(
                    'التاريخ: ${_operationDate.year}-${_operationDate.month.toString().padLeft(2, '0')}-${_operationDate.day.toString().padLeft(2, '0')}',
                  ),
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _quantityController,
                  decoration: const InputDecoration(labelText: 'الكمية'),
                  keyboardType: const TextInputType.numberWithOptions(decimal: true),
                  validator: (value) {
                    final parsed = double.tryParse(value?.trim() ?? '');
                    return parsed == null || parsed <= 0
                        ? 'كمية صالحة مطلوبة'
                        : null;
                  },
                ),
                const SizedBox(height: 12),
                if (_isLoadingRate)
                  const LinearProgressIndicator()
                else
                  Container(
                    width: double.infinity,
                    padding: const EdgeInsets.all(12),
                    decoration: BoxDecoration(
                      border: Border.all(color: Theme.of(context).colorScheme.outline),
                      borderRadius: BorderRadius.circular(8),
                    ),
                    child: Text(
                      _effectiveUnitRate == null
                          ? 'لا يوجد سعر قطعة رسمي فعال لهذه الفترة.'
                          : 'سعر القطعة الرسمي: ${_effectiveUnitRate!.toStringAsFixed(2)} ر.س',
                    ),
                  ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _notesController,
                  decoration: const InputDecoration(labelText: 'ملاحظات'),
                  maxLines: 2,
                ),
              ],
            ),
          ),
        ),
      ),
      actions: [
        TextButton(
          onPressed: _isSaving ? null : () => Navigator.of(context).pop(),
          child: const Text('إلغاء'),
        ),
        FilledButton(
          onPressed: _isSaving || _effectiveUnitRate == null ? null : _submit,
          child: Text(_isSaving ? 'جارٍ الحفظ...' : 'حفظ الإنتاج'),
        ),
      ],
    );
  }
}

class EmployeeExpenseDialog extends StatefulWidget {
  const EmployeeExpenseDialog({
    super.key,
    required this.employee,
    required this.apiService,
    this.offlineService,
  });

  final Employee employee;
  final EmployeeFinancialApiService apiService;
  final EmployeeFinancialOfflineService? offlineService;

  @override
  State<EmployeeExpenseDialog> createState() => _EmployeeExpenseDialogState();
}

class _EmployeeExpenseDialogState extends State<EmployeeExpenseDialog> {
  final _formKey = GlobalKey<FormState>();
  final _amountController = TextEditingController();
  final _notesController = TextEditingController();
  DateTime _operationDate = DateTime.now();
  bool _isSaving = false;
  String? _errorMessage;

  @override
  void dispose() {
    _amountController.dispose();
    _notesController.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!(_formKey.currentState?.validate() ?? false) || _isSaving) return;
    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });

    final idempotencyKey =
        'employee-expense-${widget.employee.id}-${DateTime.now().microsecondsSinceEpoch}';

    try {
      await widget.apiService.createExpense(
        employeeId: widget.employee.id,
        operationDate: _operationDate,
        amount: double.parse(_amountController.text.trim()),
        notes: _notesController.text.trim().isEmpty
            ? null
            : _notesController.text.trim(),
        idempotencyKey: idempotencyKey,
      );
      if (!mounted) return;
      Navigator.of(context).pop(true);
    } catch (error) {
      try {
        await widget.offlineService?.saveExpenseOffline(
          employeeId: widget.employee.id,
          operationDate: _operationDate,
          amount: double.parse(_amountController.text.trim()),
          createdBy: widget.apiService.userName,
          notes: _notesController.text.trim().isEmpty
              ? null
              : _notesController.text.trim(),
          idempotencyKey: idempotencyKey,
        );
        if (!mounted) return;
        Navigator.of(context).pop(true);
        return;
      } catch (_) {}

      if (!mounted) return;
      setState(() {
        _isSaving = false;
        _errorMessage = error is OperationalApiException
            ? error.message
            : 'تعذر تسجيل مصروف الموظف.';
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final size = MediaQuery.sizeOf(context);
    final narrow = size.width < 600;
    return AlertDialog(
      insetPadding: EdgeInsets.symmetric(horizontal: narrow ? 8 : 24, vertical: narrow ? 8 : 24),
      title: Text('مصروف/سحب - ${widget.employee.name}'),
      content: SizedBox(
        width: narrow ? size.width - 16 : 440,
        child: SingleChildScrollView(
          child: Form(
            key: _formKey,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                if (_errorMessage != null)
                  Text(
                    _errorMessage!,
                    style: TextStyle(
                      color: Theme.of(context).colorScheme.error,
                    ),
                  ),
                OutlinedButton.icon(
                  onPressed: () async {
                    final picked = await showDatePicker(
                      context: context,
                      initialDate: _operationDate,
                      firstDate: DateTime(2020),
                      lastDate: DateTime(2100),
                    );
                    if (picked != null) {
                      setState(() => _operationDate = picked);
                    }
                  },
                  icon: const Icon(Icons.calendar_today_rounded),
                  label: Text(
                    'التاريخ: ${_operationDate.year}-${_operationDate.month.toString().padLeft(2, '0')}-${_operationDate.day.toString().padLeft(2, '0')}',
                  ),
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _amountController,
                  decoration: const InputDecoration(labelText: 'المبلغ'),
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  validator: (value) {
                    final parsed = double.tryParse(value?.trim() ?? '');
                    return parsed == null || parsed <= 0
                        ? 'مبلغ صالح مطلوب'
                        : null;
                  },
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _notesController,
                  decoration: const InputDecoration(labelText: 'ملاحظات'),
                  maxLines: 2,
                ),
              ],
            ),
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
          child: Text(_isSaving ? 'جارٍ الحفظ...' : 'حفظ المصروف'),
        ),
      ],
    );
  }
}

class EmployeeStatementDialog extends StatefulWidget {
  const EmployeeStatementDialog({
    super.key,
    required this.employee,
    required this.apiService,
  });

  final Employee employee;
  final EmployeeFinancialApiService apiService;

  @override
  State<EmployeeStatementDialog> createState() =>
      _EmployeeStatementDialogState();
}

class _EmployeeStatementDialogState extends State<EmployeeStatementDialog> {
  bool _isLoading = false;
  String? _errorMessage;
  Map<String, dynamic>? _statement;
  int _year = DateTime.now().year;
  int _month = DateTime.now().month;

  Future<void> _load() async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });
    try {
      final statement = await widget.apiService.fetchStatement(
        employeeId: widget.employee.id,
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
        _errorMessage = error is OperationalApiException
            ? error.message
            : 'تعذر تحميل كشف الموظف.';
      });
    }
  }

  Future<void> _shareStatement() async {
    if (_statement == null) return;

    late final String fileName;
    late final File file;
    try {
      final bytes = await widget.apiService.fetchStatementPdf(
        employeeId: widget.employee.id,
        year: _year,
        month: _month,
      );
      fileName = 'employee-statement-${widget.employee.id}-${_year}-${_month.toString().padLeft(2, '0')}.pdf';
      file = File('${Directory.systemTemp.path}${Platform.pathSeparator}$fileName');
      await file.writeAsBytes(bytes, flush: true);
    } catch (_) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('تعذر تجهيز ملف PDF لكشف الموظف.')),
      );
      return;
    }

    await SharePlus.instance.share(ShareParams(
      title: 'مشاركة كشف الموظف',
      subject: 'كشف الموظف - ${widget.employee.name}',
      files: <XFile>[XFile(file.path, name: fileName, mimeType: 'application/pdf')],
    ));
  }

  Object? _value(List<String> names) {
    final statement = _statement;
    if (statement == null) return null;
    for (final name in names) {
      if (statement[name] != null) return statement[name];
    }
    return null;
  }

  List<Map<String, dynamic>> _entries(List<String> names) {
    final statement = _statement;
    if (statement == null) return const [];
    for (final name in names) {
      final value = statement[name];
      if (value is List) {
        return value.whereType<Map<String, dynamic>>().toList(growable: false);
      }
    }
    return const [];
  }

  @override
  Widget build(BuildContext context) {
    final productionEntries = _entries(const ['ProductionEntries', 'productionEntries']);
    final expenseEntries = _entries(const ['ExpenseEntries', 'expenseEntries']);
    final size = MediaQuery.sizeOf(context);
    final narrow = size.width < 600;
    return AlertDialog(
      insetPadding: EdgeInsets.symmetric(horizontal: narrow ? 8 : 24, vertical: narrow ? 8 : 24),
      title: Text('كشف الموظف - ${widget.employee.name}'),
      content: SizedBox(
        width: narrow ? size.width - 16 : 520,
        height: narrow ? size.height - 32 : 480,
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
                  ? const OperationalLoadingPanel(label: 'جارٍ تحميل كشف الموظف...')
                  : _errorMessage != null
                      ? OperationalErrorPanel(
                          message: _errorMessage!,
                          onRetry: _load,
                        )
                      : _statement == null
                          ? const OperationalEmptyPanel(
                              message: 'اختر السنة والشهر لعرض الكشف.',
                            )
                          : ListView(
                              children: [
                                OperationalSectionCard(
                                  title: 'ملخص الرصيد',
                                  child: Column(
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Text('الموظف: ${_value(const ['EmployeeName', 'employeeName']) ?? widget.employee.name}'),
                                      Text('إنتاج الشهر: ${_value(const ['ProductionEarnings', 'productionEarnings']) ?? '0'}'),
                                      Text('المصروفات: ${_value(const ['ExpenseTotal', 'expenseTotal']) ?? '0'}'),
                                      Text('الرصيد المشتق: ${_value(const ['DerivedBalance', 'derivedBalance']) ?? '-'}'),
                                      Text('الذمم المستحقة: ${_value(const ['OutstandingDebt', 'outstandingDebt']) ?? '-'}'),
                                    ],
                                  ),
                                ),
                                if (productionEntries.isNotEmpty) ...[
                                  const SizedBox(height: 12),
                                  OperationalSectionCard(
                                    title: 'حركات الإنتاج',
                                    child: Column(
                                      crossAxisAlignment: CrossAxisAlignment.start,
                                      children: productionEntries.map((entry) {
                                        final date = (entry['OperationDate'] ?? entry['operationDate'] ?? '').toString().split('T').first;
                                        final quantity = entry['Quantity'] ?? entry['quantity'] ?? '0';
                                        final amount = entry['CalculatedAmount'] ?? entry['calculatedAmount'] ?? '0';
                                        return Text('اليوم $date: كمية $quantity، القيمة $amount');
                                      }).toList(growable: false),
                                    ),
                                  ),
                                ],
                                if (expenseEntries.isNotEmpty) ...[
                                  const SizedBox(height: 12),
                                  OperationalSectionCard(
                                    title: 'حركات المصروف',
                                    child: Column(
                                      crossAxisAlignment: CrossAxisAlignment.start,
                                      children: expenseEntries.map((entry) {
                                        final date = (entry['OperationDate'] ?? entry['operationDate'] ?? '').toString().split('T').first;
                                        final amount = entry['Amount'] ?? entry['amount'] ?? '0';
                                        final notes = entry['Notes'] ?? entry['notes'];
                                        return Text('اليوم $date: مبلغ $amount${notes == null || notes.toString().isEmpty ? '' : ' - ${notes.toString()}'}');
                                      }).toList(growable: false),
                                    ),
                                  ),
                                ],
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
            label: const Text('مشاركة كشف الموظف'),
          ),
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('إغلاق'),
        ),
      ],
    );
  }
}

class EmployeeCompensationDialog extends StatefulWidget {
  const EmployeeCompensationDialog({
    super.key,
    required this.employee,
    required this.apiService,
  });

  final Employee employee;
  final EmployeeFinancialApiService apiService;

  @override
  State<EmployeeCompensationDialog> createState() =>
      _EmployeeCompensationDialogState();
}

class _EmployeeCompensationDialogState
    extends State<EmployeeCompensationDialog> {
  final _formKey = GlobalKey<FormState>();
  final _amountController = TextEditingController();
  final _notesController = TextEditingController();
  int _year = DateTime.now().year;
  int _month = DateTime.now().month;
  String _compensationType = 'Piece';
  bool _isSaving = false;
  String? _errorMessage;

  @override
  void dispose() {
    _amountController.dispose();
    _notesController.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!(_formKey.currentState?.validate() ?? false) || _isSaving) return;
    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });
    try {
      await widget.apiService.createCompensation(
        employeeId: widget.employee.id,
        year: _year,
        month: _month,
        compensationType: _compensationType,
        amount: double.parse(_amountController.text.trim()),
        notes: _notesController.text.trim().isEmpty
            ? null
            : _notesController.text.trim(),
      );
      if (!mounted) return;
      Navigator.of(context).pop(true);
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isSaving = false;
        _errorMessage = error is OperationalApiException
            ? error.message
            : 'تعذر حفظ التعويض الشهري.';
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final size = MediaQuery.sizeOf(context);
    final narrow = size.width < 600;
    return AlertDialog(
      insetPadding: EdgeInsets.symmetric(horizontal: narrow ? 8 : 24, vertical: narrow ? 8 : 24),
      title: Text('تعويض شهري - ${widget.employee.name}'),
      content: SizedBox(
        width: narrow ? size.width - 16 : 460,
        child: Form(
          key: _formKey,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (_errorMessage != null)
                Text(
                  _errorMessage!,
                  style: TextStyle(color: Theme.of(context).colorScheme.error),
                ),
              LayoutBuilder(
                builder: (context, constraints) {
                  final yearField = DropdownButtonFormField<int>(
                    initialValue: _year,
                    decoration: const InputDecoration(labelText: 'السنة'),
                    items: List.generate(11, (index) {
                      final year = DateTime.now().year - 10 + index;
                      return DropdownMenuItem(value: year, child: Text('$year'));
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
                      return DropdownMenuItem(value: month, child: Text('$month'));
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
              DropdownButtonFormField<String>(
                initialValue: _compensationType,
                decoration: const InputDecoration(labelText: 'نوع التعويض'),
                items: const [
                  DropdownMenuItem(value: 'Piece', child: Text('قطعة')),
                  DropdownMenuItem(value: 'Salary', child: Text('راتب')),
                ],
                onChanged: (value) {
                  if (value != null) setState(() => _compensationType = value);
                },
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _amountController,
                decoration: const InputDecoration(labelText: 'المبلغ الشهري'),
                keyboardType: const TextInputType.numberWithOptions(decimal: true),
                validator: (value) {
                  final parsed = double.tryParse(value?.trim() ?? '');
                  return parsed == null || parsed < 0
                      ? 'مبلغ شهري صالح مطلوب'
                      : null;
                },
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _notesController,
                decoration: const InputDecoration(labelText: 'ملاحظات'),
                maxLines: 2,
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
          child: Text(_isSaving ? 'جارٍ الحفظ...' : 'حفظ التعويض'),
        ),
      ],
    );
  }
}

class EmployeeSettlementDialog extends StatefulWidget {
  const EmployeeSettlementDialog({
    super.key,
    required this.employee,
    required this.apiService,
  });

  final Employee employee;
  final EmployeeFinancialApiService apiService;

  @override
  State<EmployeeSettlementDialog> createState() =>
      _EmployeeSettlementDialogState();
}

class _EmployeeSettlementDialogState extends State<EmployeeSettlementDialog> {
  final _formKey = GlobalKey<FormState>();
  final _amountController = TextEditingController();
  final _notesController = TextEditingController();
  DateTime _settlementDate = DateTime.now();
  bool _isSaving = false;
  String? _errorMessage;

  @override
  void dispose() {
    _amountController.dispose();
    _notesController.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!(_formKey.currentState?.validate() ?? false) || _isSaving) return;
    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });
    try {
      await widget.apiService.createSettlement(
        employeeId: widget.employee.id,
        settlementDate: _settlementDate,
        amount: double.parse(_amountController.text.trim()),
        notes: _notesController.text.trim().isEmpty
            ? null
            : _notesController.text.trim(),
      );
      if (!mounted) return;
      Navigator.of(context).pop(true);
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isSaving = false;
        _errorMessage = error is OperationalApiException
            ? error.message
            : 'تعذر تسجيل التسوية.';
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final size = MediaQuery.sizeOf(context);
    final narrow = size.width < 600;
    return AlertDialog(
      insetPadding: EdgeInsets.symmetric(horizontal: narrow ? 8 : 24, vertical: narrow ? 8 : 24),
      title: Text('تسوية موظف - ${widget.employee.name}'),
      content: SizedBox(
        width: narrow ? size.width - 16 : 460,
        child: Form(
          key: _formKey,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (_errorMessage != null)
                Text(
                  _errorMessage!,
                  style: TextStyle(color: Theme.of(context).colorScheme.error),
                ),
              OutlinedButton.icon(
                onPressed: () async {
                  final picked = await showDatePicker(
                    context: context,
                    initialDate: _settlementDate,
                    firstDate: DateTime(2020),
                    lastDate: DateTime(2100),
                  );
                  if (picked != null) setState(() => _settlementDate = picked);
                },
                icon: const Icon(Icons.calendar_today_rounded),
                label: Text('التاريخ: ${_settlementDate.year}-${_settlementDate.month.toString().padLeft(2, '0')}-${_settlementDate.day.toString().padLeft(2, '0')}'),
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _amountController,
                decoration: const InputDecoration(labelText: 'مبلغ التسوية'),
                keyboardType: const TextInputType.numberWithOptions(decimal: true),
                validator: (value) {
                  final parsed = double.tryParse(value?.trim() ?? '');
                  return parsed == null || parsed < 0
                      ? 'مبلغ تسوية صالح مطلوب'
                      : null;
                },
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _notesController,
                decoration: const InputDecoration(labelText: 'ملاحظات'),
                maxLines: 2,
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
          child: Text(_isSaving ? 'جارٍ الحفظ...' : 'حفظ التسوية'),
        ),
      ],
    );
  }
}

class EmployeeExpenseCorrectionDialog extends StatefulWidget {
  const EmployeeExpenseCorrectionDialog({
    super.key,
    required this.employee,
    required this.apiService,
  });

  final Employee employee;
  final EmployeeFinancialApiService apiService;

  @override
  State<EmployeeExpenseCorrectionDialog> createState() =>
      _EmployeeExpenseCorrectionDialogState();
}

class _EmployeeExpenseCorrectionDialogState
    extends State<EmployeeExpenseCorrectionDialog> {
  final _formKey = GlobalKey<FormState>();
  final _expenseIdController = TextEditingController();
  final _amountController = TextEditingController();
  final _reasonController = TextEditingController();
  bool _acceptedByPrivilege = false;
  bool _isSaving = false;
  String? _errorMessage;

  @override
  void dispose() {
    _expenseIdController.dispose();
    _amountController.dispose();
    _reasonController.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!(_formKey.currentState?.validate() ?? false) || _isSaving) return;
    if (_acceptedByPrivilege && _reasonController.text.trim().isEmpty) {
      setState(() => _errorMessage = 'Reason مطلوب للتصحيح المميز بعد 24 ساعة.');
      return;
    }

    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });
    try {
      await widget.apiService.updateExpense(
        employeeId: widget.employee.id,
        expenseId: _expenseIdController.text.trim(),
        amount: double.tryParse(_amountController.text.trim()),
        acceptedByPrivilege: _acceptedByPrivilege,
        reason: _reasonController.text.trim().isEmpty
            ? null
            : _reasonController.text.trim(),
      );
      if (!mounted) return;
      Navigator.of(context).pop(true);
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isSaving = false;
        _errorMessage = error is OperationalApiException
            ? error.message
            : 'تعذر تصحيح المصروف.';
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final size = MediaQuery.sizeOf(context);
    final narrow = size.width < 600;
    return AlertDialog(
      insetPadding: EdgeInsets.symmetric(horizontal: narrow ? 8 : 24, vertical: narrow ? 8 : 24),
      title: Text('تصحيح مصروف - ${widget.employee.name}'),
      content: SizedBox(
        width: narrow ? size.width - 16 : 460,
        child: Form(
          key: _formKey,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (_errorMessage != null)
                Text(
                  _errorMessage!,
                  style: TextStyle(color: Theme.of(context).colorScheme.error),
                ),
              TextFormField(
                controller: _expenseIdController,
                decoration: const InputDecoration(labelText: 'معرف المصروف'),
                validator: (value) => value == null || value.trim().isEmpty
                    ? 'معرف المصروف مطلوب'
                    : null,
              ),
              const SizedBox(height: 12),
              TextFormField(
                controller: _amountController,
                decoration: const InputDecoration(labelText: 'المبلغ المصحح'),
                keyboardType: const TextInputType.numberWithOptions(decimal: true),
              ),
              const SizedBox(height: 12),
              CheckboxListTile(
                value: _acceptedByPrivilege,
                onChanged: (value) => setState(
                  () => _acceptedByPrivilege = value ?? false,
                ),
                controlAffinity: ListTileControlAffinity.leading,
                title: const Text('تصحيح مميز بعد مهلة 24 ساعة'),
              ),
              TextFormField(
                controller: _reasonController,
                enabled: _acceptedByPrivilege,
                decoration: const InputDecoration(labelText: 'سبب التصحيح المميز'),
                maxLines: 2,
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
          child: Text(_isSaving ? 'جارٍ الحفظ...' : 'حفظ التصحيح'),
        ),
      ],
    );
  }
}
