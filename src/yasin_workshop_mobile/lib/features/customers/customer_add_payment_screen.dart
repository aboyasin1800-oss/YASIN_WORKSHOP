import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../../core/operational_api_error.dart';
import 'models/customer.dart';
import 'services/customer_api_service.dart';
import 'services/customer_payment_offline_service.dart';

class CustomerAddPaymentScreen extends StatefulWidget {
  const CustomerAddPaymentScreen({
    super.key,
    required this.customer,
    required this.remainingBalance,
    required this.apiService,
    required this.offlineService,
    this.currency = '',
  });

  final Customer customer;
  final double remainingBalance;
  final String currency;
  final CustomerApiService apiService;
  final CustomerPaymentOfflineService offlineService;

  @override
  State<CustomerAddPaymentScreen> createState() =>
      _CustomerAddPaymentScreenState();
}

class _CustomerAddPaymentScreenState
    extends State<CustomerAddPaymentScreen> {
  final _formKey = GlobalKey<FormState>();
  final _amountController = TextEditingController();
  final _paymentMethodController = TextEditingController();
  final _referenceController = TextEditingController();
  final _notesController = TextEditingController();
  final _amountFocus = FocusNode();
  final _referenceFocus = FocusNode();
  final _notesFocus = FocusNode();
  DateTime _operationDate = DateTime.now();
  bool _isSaving = false;
  bool _dirty = false;
  String? _errorMessage;

  @override
  void dispose() {
    _amountController.dispose();
    _paymentMethodController.dispose();
    _referenceController.dispose();
    _notesController.dispose();
    _amountFocus.dispose();
    _referenceFocus.dispose();
    _notesFocus.dispose();
    super.dispose();
  }

  void _markDirty() {
    if (!_dirty) setState(() => _dirty = true);
  }

  Future<bool> _confirmClose() async {
    if (!_dirty || _isSaving) return true;
    final discard = await showDialog<bool>(
      context: context,
      barrierDismissible: false,
      builder: (_) => AlertDialog(
        title: const Text('تجاهل دفعة العميل؟'),
        content: const Text('يوجد مبلغ أو بيانات دفعة غير محفوظة.'),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(context).pop(false),
            child: const Text('الاستمرار'),
          ),
          FilledButton(
            onPressed: () => Navigator.of(context).pop(true),
            child: const Text('تجاهل'),
          ),
        ],
      ),
    );
    return discard == true;
  }

  Future<void> _close() async {
    if (await _confirmClose() && mounted) {
      Navigator.of(context).pop();
    }
  }

  Future<void> _pickDate() async {
    final picked = await showDatePicker(
      context: context,
      initialDate: _operationDate,
      firstDate: DateTime(2020),
      lastDate: DateTime(2100),
    );
    if (picked != null) {
      setState(() {
        _operationDate = picked;
        _markDirty();
      });
    }
  }

  Future<void> _submit() async {
    if (_isSaving || !(_formKey.currentState?.validate() ?? false)) return;

    final amount = double.tryParse(_amountController.text.trim());
    if (amount == null || amount <= 0) {
      setState(() => _errorMessage = 'أدخل مبلغًا ماليًا موجبًا صالحًا.');
      return;
    }
    if (amount > widget.remainingBalance + 0.0001) {
      setState(() => _errorMessage =
          'المبلغ يتجاوز الرصيد المستحق حالياً (${widget.remainingBalance.toStringAsFixed(2)}${widget.currency.trim().isEmpty ? '' : ' ${widget.currency.trim()}'}). لا يتم تحويل الزيادة إلى رصيد مقدم.');
      return;
    }

    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });

    final idempotencyKey =
        'customer-payment-${widget.customer.id}-${DateTime.now().microsecondsSinceEpoch}';

    try {
      final response = await widget.apiService.createPayment(
        customerId: widget.customer.id,
        operationDate: _operationDate,
        amount: amount,
        paymentMethod: _paymentMethodController.text.trim().isEmpty
            ? null
            : _paymentMethodController.text.trim(),
        reference: _referenceController.text.trim().isEmpty
            ? null
            : _referenceController.text.trim(),
        notes: _notesController.text.trim().isEmpty
            ? null
            : _notesController.text.trim(),
        idempotencyKey: idempotencyKey,
      );

      final paymentValue = response['payment'] ?? response['Payment'];
      final payment = paymentValue is Map
          ? paymentValue.cast<String, dynamic>()
          : null;
      final paymentId = customerPaymentIdFromResponse(response);
      if (paymentId == null) {
        if (!mounted) return;
        setState(() {
          _isSaving = false;
          _errorMessage = 'اعتمد الخادم الرد دون معرف دفعة رسمي. لم يتم اعتبار العملية ناجحة.';
        });
        return;
      }

      final responseCurrency = (payment?['Currency'] ?? payment?['currency'])?.toString().trim() ?? '';
      final currency = responseCurrency.isNotEmpty ? responseCurrency : widget.currency.trim();

      await widget.offlineService.savePaymentSynced(
        paymentId: paymentId,
        customerId: widget.customer.id,
        idempotencyKey: idempotencyKey,
        operationDate: _operationDate,
        amount: amount,
        paymentMethod: _paymentMethodController.text.trim().isEmpty
            ? null
            : _paymentMethodController.text.trim(),
        reference: _referenceController.text.trim().isEmpty
            ? null
            : _referenceController.text.trim(),
        notes: _notesController.text.trim().isEmpty
            ? null
            : _notesController.text.trim(),
        currency: currency,
      );

      if (!mounted) return;
      Navigator.of(context).pop(true);
    } catch (error) {
      if (!isNetworkSaveError(error)) {
        if (!mounted) return;
        setState(() {
          _isSaving = false;
          _errorMessage = error is OperationalApiException
              ? error.message
              : 'تعذر اعتماد دفعة العميل في الخادم.';
        });
        return;
      }

      try {
        await widget.offlineService.savePaymentOffline(
          customerId: widget.customer.id,
          operationDate: _operationDate,
          amount: amount,
          paymentMethod: _paymentMethodController.text.trim().isEmpty
              ? null
              : _paymentMethodController.text.trim(),
          reference: _referenceController.text.trim().isEmpty
              ? null
              : _referenceController.text.trim(),
          notes: _notesController.text.trim().isEmpty
              ? null
              : _notesController.text.trim(),
          idempotencyKey: idempotencyKey,
          currency: widget.currency,
        );
        if (!mounted) return;
        Navigator.of(context).pop(false);
      } catch (_) {
        if (!mounted) return;
        setState(() {
          _isSaving = false;
          _errorMessage = error is OperationalApiException
              ? error.message
              : 'تعذر حفظ دفعة العميل محليًا أو إرسالها للخادم.';
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final size = MediaQuery.sizeOf(context);
    final narrow = size.width < 600;

    return PopScope<void>(
      canPop: false,
      onPopInvokedWithResult: (didPop, _) {
        if (!didPop) _close();
      },
      child: Scaffold(
        appBar: AppBar(
          title: const Text('إضافة دفعة مالية للعميل'),
          leading: IconButton(
            tooltip: 'رجوع',
            onPressed: _close,
            icon: const Icon(Icons.arrow_back_rounded),
          ),
        ),
        body: SafeArea(
          child: Center(
            child: ConstrainedBox(
              constraints: BoxConstraints(maxWidth: narrow ? size.width : 720),
              child: Padding(
                padding: EdgeInsets.all(narrow ? 12 : 24),
                child: Form(
                  key: _formKey,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Card(
                        child: Padding(
                          padding: const EdgeInsets.all(16),
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text('العميل: ${widget.customer.name}', style: Theme.of(context).textTheme.titleMedium),
                              const SizedBox(height: 8),
                              Text('الرصيد المستحق: ${widget.remainingBalance.toStringAsFixed(2)}${widget.currency.trim().isEmpty ? '' : ' ${widget.currency.trim()}'}'),
                            ],
                          ),
                        ),
                      ),
                      const SizedBox(height: 12),
                      Expanded(
                        child: SingleChildScrollView(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              if (_errorMessage != null)
                                Padding(
                                  padding: const EdgeInsets.only(bottom: 12),
                                  child: Text(
                                    _errorMessage!,
                                    style: TextStyle(color: Theme.of(context).colorScheme.error),
                                  ),
                                ),
                              OutlinedButton.icon(
                                onPressed: _isSaving ? null : _pickDate,
                                icon: const Icon(Icons.calendar_month_rounded),
                                label: Text('تاريخ العملية: ${_operationDate.year}-${_operationDate.month.toString().padLeft(2, '0')}-${_operationDate.day.toString().padLeft(2, '0')}'),
                              ),
                              const SizedBox(height: 12),
                              TextFormField(
                                controller: _amountController,
                                focusNode: _amountFocus,
                                enabled: !_isSaving,
                                textInputAction: TextInputAction.next,
                                keyboardType: const TextInputType.numberWithOptions(decimal: true),
                                inputFormatters: [
                                  FilteringTextInputFormatter.allow(RegExp(r'[0-9.]')),
                                ],
                                decoration: const InputDecoration(labelText: 'مبلغ الدفعة'),
                                onChanged: (_) => _markDirty(),
                                onFieldSubmitted: (_) => _referenceFocus.requestFocus(),
                                validator: (value) {
                                  final parsed = double.tryParse(value?.trim() ?? '');
                                  return parsed == null || parsed <= 0
                                      ? 'أدخل مبلغًا موجبًا صالحًا'
                                      : null;
                                },
                              ),
                              const SizedBox(height: 12),
                              TextFormField(
                                controller: _paymentMethodController,
                                enabled: !_isSaving,
                                textInputAction: TextInputAction.next,
                                decoration: const InputDecoration(labelText: 'وسيلة الدفع الاختيارية'),
                                onChanged: (_) => _markDirty(),
                              ),
                              const SizedBox(height: 12),
                              TextFormField(
                                controller: _referenceController,
                                focusNode: _referenceFocus,
                                enabled: !_isSaving,
                                textInputAction: TextInputAction.next,
                                decoration: const InputDecoration(labelText: 'مرجع اختياري'),
                                onChanged: (_) => _markDirty(),
                                onFieldSubmitted: (_) => _notesFocus.requestFocus(),
                              ),
                              const SizedBox(height: 12),
                              TextFormField(
                                controller: _notesController,
                                focusNode: _notesFocus,
                                enabled: !_isSaving,
                                textInputAction: TextInputAction.done,
                                decoration: const InputDecoration(labelText: 'ملاحظات اختيارية'),
                                maxLines: 3,
                                onChanged: (_) => _markDirty(),
                              ),
                            ],
                          ),
                        ),
                      ),
                      const SizedBox(height: 12),
                      FilledButton.icon(
                        onPressed: _isSaving ? null : _submit,
                        icon: _isSaving
                            ? const SizedBox.square(dimension: 18, child: CircularProgressIndicator(strokeWidth: 2))
                            : const Icon(Icons.payments_outlined),
                        label: Text(_isSaving ? 'جارٍ الحفظ...' : 'حفظ دفعة العميل'),
                      ),
                    ],
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
