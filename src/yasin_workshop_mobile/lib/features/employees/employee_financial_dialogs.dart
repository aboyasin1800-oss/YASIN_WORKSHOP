import 'package:flutter/material.dart';

import '../../core/operational_api_error.dart';
import '../../core/operational_ui.dart';
import 'models/employee.dart';
import 'services/employee_financial_api_service.dart';

class EmployeeProductionDialog extends StatefulWidget {
  const EmployeeProductionDialog({
    super.key,
    required this.employee,
    required this.apiService,
  });

  final Employee employee;
  final EmployeeFinancialApiService apiService;

  @override
  State<EmployeeProductionDialog> createState() =>
      _EmployeeProductionDialogState();
}

class _EmployeeProductionDialogState extends State<EmployeeProductionDialog> {
  final _formKey = GlobalKey<FormState>();
  final _quantityController = TextEditingController();
  final _unitRateController = TextEditingController();
  final _notesController = TextEditingController();
  DateTime _operationDate = DateTime.now();
  bool _isSaving = false;
  String? _errorMessage;

  @override
  void dispose() {
    _quantityController.dispose();
    _unitRateController.dispose();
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
      await widget.apiService.createProduction(
        employeeId: widget.employee.id,
        operationDate: _operationDate,
        quantity: double.parse(_quantityController.text.trim()),
        resolvedUnitRate: double.parse(_unitRateController.text.trim()),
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
            : 'تعذر تسجيل إنتاج الموظف.';
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: Text('إنتاج يومي - ${widget.employee.name}'),
      content: SizedBox(
        width: 460,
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
                  controller: _quantityController,
                  decoration: const InputDecoration(labelText: 'الكمية'),
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  validator: (value) {
                    final parsed = double.tryParse(value?.trim() ?? '');
                    return parsed == null || parsed <= 0
                        ? 'كمية صالحة مطلوبة'
                        : null;
                  },
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _unitRateController,
                  decoration: const InputDecoration(
                    labelText: 'سعر الوحدة المعتمد من العقد',
                  ),
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  validator: (value) {
                    final parsed = double.tryParse(value?.trim() ?? '');
                    return parsed == null || parsed < 0
                        ? 'سعر وحدة صالح مطلوب'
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
  });

  final Employee employee;
  final EmployeeFinancialApiService apiService;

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

    try {
      await widget.apiService.createExpense(
        employeeId: widget.employee.id,
        operationDate: _operationDate,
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
            : 'تعذر تسجيل مصروف الموظف.';
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: Text('مصروف/سحب - ${widget.employee.name}'),
      content: SizedBox(
        width: 440,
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
    return AlertDialog(
      title: Text('كشف الموظف - ${widget.employee.name}'),
      content: SizedBox(
        width: 520,
        height: 480,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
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
                                      Text('إنتاج الشهر: ${_value(const ['ProductionAmount', 'productionAmount']) ?? '-'}'),
                                      Text('المصروفات: ${_value(const ['ExpenseAmount', 'expenseAmount']) ?? '-'}'),
                                      Text('الرصيد المشتق: ${_value(const ['DerivedBalance', 'derivedBalance']) ?? '-'}'),
                                      Text('الذمم المستحقة: ${_value(const ['OutstandingDebt', 'outstandingDebt']) ?? '-'}'),
                                    ],
                                  ),
                                ),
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
