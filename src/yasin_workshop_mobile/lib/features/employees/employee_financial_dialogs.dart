import 'dart:async';
import 'dart:io';
import 'dart:math';

import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;
import 'package:share_plus/share_plus.dart';

import '../../core/operational_api_error.dart';
import '../../core/operational_currency.dart';
import '../../core/operational_pdf_file_name.dart';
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
      final offlineService = widget.offlineService;
      if (offlineService != null && isNetworkSaveError(error)) {
        try {
          await offlineService.saveProductionOffline(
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
      }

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
        if (widget.offlineService != null)
          TextButton.icon(
            onPressed: _isSaving ? null : () => showDialog<void>(
              context: context,
              builder: (_) => _ProductionCorrectionsDialog(
                employee: widget.employee, apiService: widget.apiService, offlineService: widget.offlineService!,
                year: _operationDate.year, month: _operationDate.month,
              ),
            ),
            icon: const Icon(Icons.edit_outlined),
            label: const Text('تصحيح الإنتاج'),
          ),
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

class _ProductionCorrectionsDialog extends StatefulWidget {
  const _ProductionCorrectionsDialog({
    required this.employee, required this.apiService, required this.offlineService, required this.year, required this.month,
  });

  final Employee employee;
  final EmployeeFinancialApiService apiService;
  final EmployeeFinancialOfflineService offlineService;
  final int year;
  final int month;

  @override
  State<_ProductionCorrectionsDialog> createState() => _ProductionCorrectionsDialogState();
}

class _ProductionCorrectionsDialogState extends State<_ProductionCorrectionsDialog> {
  List<Map<String, dynamic>> _entries = [];
  bool _loading = true;
  String? _message;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() { _loading = true; _message = null; });
    String? message;
    try {
      try {
        await widget.offlineService.pushPendingProductionCorrections(
          employeeId: widget.employee.id, baseUrl: widget.apiService.config.baseUrl,
          authToken: widget.apiService.config.authToken, userName: widget.apiService.userName, client: widget.apiService.client,
        );
      } on StateError catch (error) {
        message = error.message.toString();
      }
      final entries = await widget.apiService.fetchProduction(
        employeeId: widget.employee.id, year: widget.year, month: widget.month,
      );
      await widget.offlineService.cacheOfficialProduction(widget.apiService.userName, widget.employee.id, widget.year, widget.month, entries);
      if (!mounted) return;
      setState(() { _entries = entries; _message = message; _loading = false; });
    } catch (error) {
      if (error is SocketException || error is TimeoutException || error is http.ClientException) {
        final entries = await widget.offlineService.getCachedOfficialProduction(widget.apiService.userName, widget.employee.id, widget.year, widget.month);
        if (!mounted) return;
        setState(() { _entries = entries; _message = 'تعذر الاتصال؛ تظهر آخر بيانات رسمية محفوظة.'; _loading = false; });
      } else {
        if (!mounted) return;
        setState(() { _entries = []; _message = error is OperationalApiException ? error.message : 'تعذر تحميل الإنتاج.'; _loading = false; });
      }
    }
  }

  Future<void> _correct(Map<String, dynamic> entry) async {
    final values = await showDialog<Map<String, dynamic>>(
      context: context, builder: (_) => _ProductionCorrectionForm(entry: entry),
    );
    if (values == null || !mounted) return;
    try {
      await widget.offlineService.queueProductionCorrection(
        employeeId: widget.employee.id, productionId: (entry['id'] ?? entry['Id']).toString(),
        expectedVersion: (entry['version'] ?? entry['Version']).toString(),
        year: widget.year, month: widget.month, quantity: values['quantity'] as double,
        notes: values['notes'] as String?, reason: values['reason'] as String?, userName: widget.apiService.userName,
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('سُجل طلب التصحيح ولا يعتمد إلا بعد تأكيد الخادم.')));
      await _load();
    } on StateError catch (error) {
      if (!mounted) return;
      setState(() => _message = error.message.toString());
    }
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: Text('تصحيح الإنتاج - ${widget.employee.name}'),
    content: SizedBox(
      width: 480,
      child: _loading ? const LinearProgressIndicator() : SingleChildScrollView(child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (_message != null) Text(_message!),
          if (_entries.isEmpty) const Text('لا توجد سجلات إنتاج لهذه الفترة.'),
          ..._entries.map((entry) {
            final id = entry['id'] ?? entry['Id'];
            final version = entry['version'] ?? entry['Version'];
            final date = (entry['operationDate'] ?? entry['OperationDate'] ?? '').toString().split('T').first;
            final quantity = entry['quantity'] ?? entry['Quantity'];
            final amount = entry['calculatedAmount'] ?? entry['CalculatedAmount'];
            final corrected = (entry['isCorrected'] ?? entry['IsCorrected']) == true;
            return ListTile(
              title: Text(date), subtitle: Text('الكمية: $quantity  •  الأجر: $amount${corrected ? '\nتم تصحيحه سابقًا' : ''}'),
              trailing: corrected ? null : IconButton(
                tooltip: 'تصحيح الإنتاج', icon: const Icon(Icons.edit_outlined),
                onPressed: id == null || version == null ? null : () => _correct(entry),
              ),
            );
          }),
        ],
      )),
    ),
    actions: [TextButton(onPressed: () => Navigator.pop(context), child: const Text('إغلاق'))],
  );
}

class _ProductionCorrectionForm extends StatefulWidget {
  const _ProductionCorrectionForm({required this.entry});

  final Map<String, dynamic> entry;

  @override
  State<_ProductionCorrectionForm> createState() => _ProductionCorrectionFormState();
}

class _ProductionCorrectionFormState extends State<_ProductionCorrectionForm> {
  late final TextEditingController _quantity;
  late final TextEditingController _notes;
  final _reason = TextEditingController();
  String? _error;

  @override
  void initState() {
    super.initState();
    _quantity = TextEditingController(text: (widget.entry['quantity'] ?? widget.entry['Quantity'] ?? '').toString());
    _notes = TextEditingController(text: (widget.entry['notes'] ?? widget.entry['Notes'] ?? '').toString());
  }

  @override
  void dispose() {
    _quantity.dispose();
    _notes.dispose();
    _reason.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: const Text('تصحيح الإنتاج'),
    content: SingleChildScrollView(child: Column(mainAxisSize: MainAxisSize.min, children: [
      Text('التاريخ: ${(widget.entry['operationDate'] ?? widget.entry['OperationDate'] ?? '').toString().split('T').first}'),
      Text('سعر القطعة الأصلي: ${widget.entry['resolvedUnitRate'] ?? widget.entry['ResolvedUnitRate'] ?? ''}'),
      TextField(controller: _quantity, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'الكمية')),
      TextField(controller: _notes, decoration: const InputDecoration(labelText: 'ملاحظات')),
      TextField(controller: _reason, decoration: const InputDecoration(labelText: 'سبب التصحيح')),
      if (_error != null) Text(_error!),
    ])),
    actions: [
      TextButton(onPressed: () => Navigator.pop(context), child: const Text('إلغاء')),
      FilledButton(onPressed: () {
        final quantity = double.tryParse(_quantity.text.trim());
        if (quantity == null || !quantity.isFinite || quantity < 0) {
          setState(() => _error = 'أدخل كمية صالحة.');
          return;
        }
        Navigator.pop(context, {'quantity': quantity, 'notes': _notes.text.trim(), 'reason': _reason.text.trim()});
      }, child: const Text('حفظ')),
    ],
  );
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

class EmployeeAccountSummary extends StatefulWidget {
  const EmployeeAccountSummary({super.key, required this.employee, required this.apiService, this.offlineService});

  final Employee employee;
  final EmployeeFinancialApiService apiService;
  final EmployeeFinancialOfflineService? offlineService;

  @override
  State<EmployeeAccountSummary> createState() => _EmployeeAccountSummaryState();
}

class _EmployeeAccountSummaryState extends State<EmployeeAccountSummary> {
  late Future<Map<String, dynamic>?> _summary;
  Timer? _retryTimer;
  int _requestVersion = 0;

  @override
  void initState() {
    super.initState();
    _load();
  }

  void _load() {
    _retryTimer?.cancel();
    _retryTimer = null;
    _summary = _fetchSafely(++_requestVersion);
  }

  @override
  void dispose() {
    _retryTimer?.cancel();
    super.dispose();
  }

  bool _isComplete(Map<String, dynamic> data) =>
      (data['AccountBalance'] ?? data['accountBalance']) is num &&
      (data['AccountProductionQuantity'] ?? data['accountProductionQuantity']) is num &&
      (data['AccountProductionEarnings'] ?? data['accountProductionEarnings']) is num &&
      (data['AccountExpenseTotal'] ?? data['accountExpenseTotal']) is num;

  Future<Map<String, dynamic>?> _fetchSafely(int requestVersion) async {
    try {
      return await _fetch(requestVersion);
    } catch (_) {
      return null;
    }
  }

  Future<Map<String, dynamic>> _fetch(int requestVersion) async {
    final now = DateTime.now();
    try {
      final result = await widget.apiService.fetchStatement(employeeId: widget.employee.id, year: now.year, month: now.month);
      if (mounted && requestVersion == _requestVersion && _isComplete(result) && widget.offlineService != null) {
        try {
          await widget.offlineService!.cacheOfficialAccountSummary(widget.apiService.config.baseUrl, widget.apiService.userName, widget.employee.id, {
            'accountProductionQuantity': result['AccountProductionQuantity'] ?? result['accountProductionQuantity'],
            'accountProductionEarnings': result['AccountProductionEarnings'] ?? result['accountProductionEarnings'],
            'accountExpenseTotal': result['AccountExpenseTotal'] ?? result['accountExpenseTotal'],
            'accountAdjustments': result['AccountAdjustments'] ?? result['accountAdjustments'],
            'accountOutsidePeriodNet': result['AccountOutsidePeriodNet'] ?? result['accountOutsidePeriodNet'],
            'accountHasOutsidePeriodMovements': result['AccountHasOutsidePeriodMovements'] ?? result['accountHasOutsidePeriodMovements'],
            'accountPeriodValid': result['AccountPeriodValid'] ?? result['accountPeriodValid'],
            'accountPeriodStart': result['AccountPeriodStart'] ?? result['accountPeriodStart'],
            'accountPeriodEnd': result['AccountPeriodEnd'] ?? result['accountPeriodEnd'],
            'accountBalance': result['AccountBalance'] ?? result['accountBalance'],
            'accountTotalProductionQuantity': result['AccountTotalProductionQuantity'] ?? result['accountTotalProductionQuantity'],
            'accountTotalProductionEarnings': result['AccountTotalProductionEarnings'] ?? result['accountTotalProductionEarnings'],
            'accountTotalExpenses': result['AccountTotalExpenses'] ?? result['accountTotalExpenses'],
            'employmentPeriods': result['EmploymentPeriods'] ?? result['employmentPeriods'],
            'unassignedProductionCount': result['UnassignedProductionCount'] ?? result['unassignedProductionCount'],
            'unassignedExpenseCount': result['UnassignedExpenseCount'] ?? result['unassignedExpenseCount'],
            'unassignedProductionExpenseNet': result['UnassignedProductionExpenseNet'] ?? result['unassignedProductionExpenseNet'],
          });
        } catch (_) {}
      }
      return result;
    } on http.ClientException {
      return _cachedSummary(requestVersion);
    } on SocketException {
      return _cachedSummary(requestVersion);
    } on TimeoutException {
      return _cachedSummary(requestVersion);
    }
  }

  Future<Map<String, dynamic>> _cachedSummary(int requestVersion) async {
    final snapshot = await widget.offlineService?.getCachedOfficialAccountSummary(widget.apiService.config.baseUrl, widget.apiService.userName, widget.employee.id);
    final data = snapshot?['summary'];
    if (data is! Map<String, dynamic> || !_isComplete(data)) throw StateError('No official account summary');
    if (mounted && requestVersion == _requestVersion) {
      _retryTimer = Timer(const Duration(seconds: 30), () {
        if (mounted) setState(_load);
      });
    }
    return {...data, '_cachedAccountSummary': true, '_cachedAt': snapshot?['savedAt']};
  }

  @override
  Widget build(BuildContext context) => Card(
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: FutureBuilder<Map<String, dynamic>?>(
            future: _summary,
            builder: (context, snapshot) {
              if (snapshot.connectionState != ConnectionState.done) {
                return const OperationalLoadingPanel(label: 'جارٍ تحميل ملخص الحساب...');
              }
              final data = snapshot.data;
              if (snapshot.hasError || data == null || !_isComplete(data)) {
                return OperationalErrorPanel(
                  message: 'تعذر تحميل ملخص الحساب المعتمد.',
                  onRetry: () async { setState(_load); },
                );
              }
              final quantity = data['AccountProductionQuantity'] ?? data['accountProductionQuantity'];
              final production = data['AccountProductionEarnings'] ?? data['accountProductionEarnings'];
              final expenses = data['AccountExpenseTotal'] ?? data['accountExpenseTotal'];
              final adjustments = data['AccountAdjustments'] ?? data['accountAdjustments'];
              final periodValid = data['AccountPeriodValid'] ?? data['accountPeriodValid'];
              final outsideNet = data['AccountOutsidePeriodNet'] ?? data['accountOutsidePeriodNet'];
              final outsideMovements = data['AccountHasOutsidePeriodMovements'] ?? data['accountHasOutsidePeriodMovements'];
              final periodAvailable = periodValid is bool && outsideNet is num && outsideMovements is bool;
              final periodStart = data['AccountPeriodStart'] ?? data['accountPeriodStart'];
              final periodEnd = data['AccountPeriodEnd'] ?? data['accountPeriodEnd'];
              final balance = (data['AccountBalance'] ?? data['accountBalance']) as num;
              final rawPeriods = data['EmploymentPeriods'] ?? data['employmentPeriods'];
              final periods = rawPeriods is List ? rawPeriods.whereType<Map<String, dynamic>>().toList() : null;
              final unassignedProduction = data['UnassignedProductionCount'] ?? data['unassignedProductionCount'];
              final unassignedExpense = data['UnassignedExpenseCount'] ?? data['unassignedExpenseCount'];
              final unassignedNet = data['UnassignedProductionExpenseNet'] ?? data['unassignedProductionExpenseNet'];
              final totalQuantity = data['AccountTotalProductionQuantity'] ?? data['accountTotalProductionQuantity'];
              final totalProduction = data['AccountTotalProductionEarnings'] ?? data['accountTotalProductionEarnings'];
              final totalExpenses = data['AccountTotalExpenses'] ?? data['accountTotalExpenses'];
              final direction = balance > 0 ? 'دائن (لصالح الموظف)' : balance < 0 ? 'مدين (على الموظف)' : 'متوازن';
              return Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Row(
                    children: [
                      Expanded(child: Text('ملخص الحساب', style: Theme.of(context).textTheme.titleMedium)),
                      IconButton(
                        tooltip: 'تحديث ملخص الحساب',
                        onPressed: () => setState(_load),
                        icon: const Icon(Icons.refresh),
                      ),
                    ],
                  ),
                  if (data['_cachedAccountSummary'] == true)
                    Text('آخر نسخة معتمدة دون اتصال (${data['_cachedAt'] ?? '-'})، قد لا تشمل الحركات المعلقة.'),
                  if (periods == null && !periodAvailable)
                    const Text('فترة التوظيف غير متاحة في هذه النسخة من الملخص.'),
                  if (periods == null && periodAvailable && periodValid == false)
                    const Text('تواريخ التوظيف غير متسقة؛ المعروض يشمل الحساب كاملًا.'),
                  if (periods == null && periodAvailable && periodValid == true)
                    Text('فترة التوظيف: ${periodStart?.toString().split('T').first ?? 'بداية غير محددة'} - ${periodEnd?.toString().split('T').first ?? 'مستمر'}'),
                  const SizedBox(height: 8),
                  if (periods == null) ...[
                    Text('${periodAvailable && periodValid == true ? 'قطع فترة التوظيف' : 'إجمالي القطع'}: $quantity'),
                    Text('${periodAvailable && periodValid == true ? 'إنتاج فترة التوظيف' : 'إجمالي الإنتاج'}: $production $yasinWorkshopCurrencyDisplayName'),
                    Text('${periodAvailable && periodValid == true ? 'مصروفات فترة التوظيف' : 'إجمالي المصروفات'}: $expenses $yasinWorkshopCurrencyDisplayName'),
                  ],
                  if (periods != null && periods.isEmpty)
                    const Text('لا توجد فترات توظيف معلومة.'),
                  if (periods != null)
                    for (final period in periods)
                      ExpansionTile(
                        title: Text('${(period['StartDate'] ?? period['startDate']).toString().split('T').first} - ${(period['EndDate'] ?? period['endDate'])?.toString().split('T').first ?? 'مستمر'}'),
                        subtitle: Text('صافي الإنتاج والمصروف: ${period['ProductionExpenseNet'] ?? period['productionExpenseNet']} $yasinWorkshopCurrencyDisplayName'),
                        children: [
                          Text('القطع: ${period['ProductionQuantity'] ?? period['productionQuantity']}'),
                          Text('الإنتاج: ${period['ProductionEarnings'] ?? period['productionEarnings']} $yasinWorkshopCurrencyDisplayName'),
                          Text('المصروفات: ${period['Expenses'] ?? period['expenses']} $yasinWorkshopCurrencyDisplayName'),
                          for (final movement in ((period['ProductionEntries'] ?? period['productionEntries']) as List? ?? const []).whereType<Map<String, dynamic>>())
                            ListTile(dense: true, title: Text('إنتاج ${(movement['OperationDate'] ?? movement['operationDate']).toString().split('T').first}'), trailing: Text('${movement['Amount'] ?? movement['amount']}')),
                          for (final movement in ((period['ExpenseEntries'] ?? period['expenseEntries']) as List? ?? const []).whereType<Map<String, dynamic>>())
                            ListTile(dense: true, title: Text('مصروف ${(movement['OperationDate'] ?? movement['operationDate']).toString().split('T').first}'), trailing: Text('${movement['Amount'] ?? movement['amount']}')),
                        ],
                      ),
                  if (periods != null && ((unassignedProduction is num && unassignedProduction > 0) || (unassignedExpense is num && unassignedExpense > 0)))
                    Text('حركات غير منسوبة لفترة: إنتاج $unassignedProduction، مصروفات $unassignedExpense، الصافي $unassignedNet $yasinWorkshopCurrencyDisplayName'),
                  if (periods != null && totalQuantity is num && totalProduction is num && totalExpenses is num) ...[
                    Text('إجمالي القطع: $totalQuantity'),
                    Text('إجمالي الإنتاج: $totalProduction $yasinWorkshopCurrencyDisplayName'),
                    Text('إجمالي المصروفات: $totalExpenses $yasinWorkshopCurrencyDisplayName'),
                  ],
                  if (adjustments is num && adjustments != 0)
                    Text('أثر التسويات والتعويضات: $adjustments $yasinWorkshopCurrencyDisplayName'),
                  if (periods == null && periodAvailable && outsideMovements == true)
                    Text('صافي الحركات خارج فترة التوظيف: $outsideNet $yasinWorkshopCurrencyDisplayName'),
                  Text('الرصيد الإجمالي للحساب: ${balance.abs()} $yasinWorkshopCurrencyDisplayName - $direction'),
                ],
              );
            },
          ),
        ),
      );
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
      fileName = safePdfOwnerFileName(widget.employee.name);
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
                  items: List.generate(DateTime.now().year - 1899, (index) {
                    final year = DateTime.now().year - index;
                    return DropdownMenuItem(
                      value: year,
                      child: Text('$year'),
                    );
                  }),
                  onChanged: _isLoading ? null : (value) {
                    if (value != null) setState(() { _year = value; _statement = null; });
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
                    onChanged: _isLoading ? null : (value) {
                      if (value != null) setState(() { _month = value; _statement = null; });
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
                                  title: 'ملخص الشهر',
                                  child: Column(
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Text('الموظف: ${_value(const ['EmployeeName', 'employeeName']) ?? widget.employee.name}'),
                                      Text('عدد قطع الشهر: ${_value(const ['ProductionQuantity', 'productionQuantity']) ?? '-'}'),
                                      Text('إنتاج الشهر: ${_value(const ['ProductionEarnings', 'productionEarnings']) ?? '-'}'),
                                      Text('مصروفات الشهر: ${_value(const ['ExpenseTotal', 'expenseTotal']) ?? '-'}'),
                                      Text('صافي الشهر: ${_value(const ['MonthlyNet', 'monthlyNet']) ?? '-'}'),
                                      Text('الرصيد التراكمي حتى نهاية الشهر: ${_value(const ['DerivedBalance', 'derivedBalance']) ?? '-'}'),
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
    required this.offlineService,
  });

  final Employee employee;
  final EmployeeFinancialApiService apiService;
  final EmployeeFinancialOfflineService offlineService;

  @override
  State<EmployeeSettlementDialog> createState() =>
      _EmployeeSettlementDialogState();
}

class _EmployeeSettlementDialogState extends State<EmployeeSettlementDialog> {
  final _formKey = GlobalKey<FormState>();
  final _amountController = TextEditingController();
  final _notesController = TextEditingController();
  late String _idempotencyKey = _newIdempotencyKey();
  DateTime _settlementDate = DateTime.now();
  bool _isSaving = false;
  bool _isLoadingPending = true;
  bool _hasPending = false;
  bool _storageFailed = false;
  String? _errorMessage;

  String _newIdempotencyKey() {
    final random = Random.secure();
    final suffix = List.generate(16, (_) => random.nextInt(256).toRadixString(16).padLeft(2, '0')).join();
    return 'employee-settlement-${widget.employee.id}-$suffix';
  }

  @override
  void initState() {
    super.initState();
    _loadPending();
  }

  Future<void> _loadPending() async {
    try {
      final pending = await widget.offlineService.getPendingSettlement(
        widget.apiService.config.baseUrl, widget.apiService.userName, widget.employee.id,
      );
      if (!mounted) return;
      if (pending != null) {
        final key = pending['idempotencyKey'] as String;
        final date = DateTime.parse(pending['settlementDate'] as String);
        final amount = pending['amount'] as num;
        final notes = pending['notes'] as String?;
        _idempotencyKey = key;
        _settlementDate = date;
        _amountController.text = amount.toString();
        _notesController.text = notes ?? '';
        _hasPending = true;
      }
      setState(() => _isLoadingPending = false);
    } catch (_) {
      if (!mounted) return;
      setState(() {
        _isLoadingPending = false;
        _storageFailed = true;
        _errorMessage = 'تعذر التحقق من طلب التسوية المحفوظ محليًا.';
      });
    }
  }

  @override
  void dispose() {
    _amountController.dispose();
    _notesController.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!(_formKey.currentState?.validate() ?? false) || _isSaving || _isLoadingPending || _storageFailed) return;
    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });
    try {
      if (!_hasPending) {
        await widget.offlineService.savePendingSettlement(
          widget.apiService.config.baseUrl, widget.apiService.userName, widget.employee.id,
          {
            'idempotencyKey': _idempotencyKey,
            'settlementDate': _settlementDate.toIso8601String(),
            'amount': double.parse(_amountController.text.trim()),
            'notes': _notesController.text.trim(),
          },
        );
        _hasPending = true;
      }
      await widget.apiService.createSettlement(
        employeeId: widget.employee.id,
        settlementDate: _settlementDate,
        amount: double.parse(_amountController.text.trim()),
        idempotencyKey: _idempotencyKey,
        notes: _notesController.text.trim().isEmpty
            ? null
            : _notesController.text.trim(),
      );
          await widget.offlineService.clearPendingSettlement(
            widget.apiService.config.baseUrl, widget.apiService.userName, widget.employee.id,
            expectedIdempotencyKey: _idempotencyKey,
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

  Future<void> _cancelPending() async {
    if (_isSaving || !_hasPending) return;
    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });
    try {
      await widget.apiService.cancelPendingSettlement(employeeId: widget.employee.id, idempotencyKey: _idempotencyKey);
      await widget.offlineService.clearPendingSettlement(widget.apiService.config.baseUrl, widget.apiService.userName, widget.employee.id, expectedIdempotencyKey: _idempotencyKey);
      if (!mounted) return;
      setState(() {
        _idempotencyKey = _newIdempotencyKey();
        _hasPending = false;
        _isSaving = false;
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isSaving = false;
        _errorMessage = error is OperationalApiException && error.isConflict
            ? 'قد تكون التسوية مسجلة؛ أعد إرسال الطلب نفسه للتحقق.'
            : 'تعذر التحقق من إلغاء الطلب المعلّق. حاول مرة أخرى.';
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
                onPressed: _isLoadingPending || _hasPending || _isSaving || _storageFailed ? null : () async {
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
                enabled: !_isLoadingPending && !_hasPending && !_isSaving && !_storageFailed,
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
                enabled: !_isLoadingPending && !_hasPending && !_isSaving && !_storageFailed,
                decoration: const InputDecoration(labelText: 'ملاحظات'),
                maxLines: 2,
              ),
            ],
          ),
        ),
      ),
      actions: [
        if (_hasPending)
          TextButton(
            onPressed: _isSaving ? null : _cancelPending,
            child: const Text('إلغاء الطلب المعلّق'),
          ),
        TextButton(
          onPressed: _isSaving ? null : () => Navigator.of(context).pop(),
          child: const Text('إلغاء'),
        ),
        FilledButton(
          onPressed: _isSaving || _isLoadingPending || _storageFailed ? null : _submit,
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
