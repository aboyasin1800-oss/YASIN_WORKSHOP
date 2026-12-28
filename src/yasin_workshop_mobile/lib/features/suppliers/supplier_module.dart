import 'dart:io';

import 'package:flutter/material.dart';
import 'package:share_plus/share_plus.dart';

import '../../core/operational_api_error.dart';
import '../../core/operational_currency.dart';
import '../../core/operational_pdf_file_name.dart';
import '../../core/operational_ui.dart';
import 'models/supplier.dart';
import 'services/supplier_api_service.dart';
import 'services/supplier_offline_service.dart';

class SupplierModuleView extends StatefulWidget {
  const SupplierModuleView({
    super.key,
    required this.apiService,
    this.offlineService,
  });

  final SupplierApiService apiService;
  final SupplierOfflineService? offlineService;

  @override
  State<SupplierModuleView> createState() => SupplierModuleViewState();
}

class SupplierModuleViewState extends State<SupplierModuleView> {
  final _searchController = TextEditingController();
  late final SupplierOfflineService _offlineService =
      widget.offlineService ?? SupplierOfflineService();
  bool _isLoading = true;
  String? _errorMessage;
  List<Supplier> _suppliers = const [];

  @override
  void initState() {
    super.initState();
    _loadSuppliers();
  }

  @override
  void dispose() {
    _searchController.dispose();
    super.dispose();
  }

  Future<void> _loadSuppliers({String? search}) async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });

    try {
      await _offlineService.pushPendingSupplierOperations(
        baseUrl: widget.apiService.config.baseUrl,
        authToken: widget.apiService.config.authToken,
        userName: widget.apiService.userName,
      );
      await _offlineService.pushPendingFinancialOperations(
        baseUrl: widget.apiService.config.baseUrl,
        authToken: widget.apiService.config.authToken,
        userName: widget.apiService.userName,
      );
      String? correctionError;
      try {
        await _offlineService.pushPendingPaymentCorrections(
          baseUrl: widget.apiService.config.baseUrl,
          authToken: widget.apiService.config.authToken,
          userName: widget.apiService.userName,
          client: widget.apiService.client,
        );
      } catch (error) {
        correctionError = error is StateError ? error.message.toString() : 'تصحيح الدفعة بانتظار المزامنة.';
      }
      try {
        await _offlineService.pushPendingInvoiceCorrections(
          baseUrl: widget.apiService.config.baseUrl,
          authToken: widget.apiService.config.authToken,
          userName: widget.apiService.userName,
          client: widget.apiService.client,
        );
      } catch (error) {
        correctionError ??= error is StateError ? error.message.toString() : 'تصحيح الفاتورة بانتظار المزامنة.';
      }
      final suppliers = await widget.apiService.fetchSuppliers(search: search);
      if (search == null || search.trim().isEmpty) {
        await _offlineService.cacheSuppliers(widget.apiService.userName, suppliers);
      }
      if (!mounted) return;
      setState(() {
        _suppliers = suppliers;
        _isLoading = false;
      });
      if (correctionError != null) _showMessage(correctionError);
    } catch (error) {
      if (!mounted) return;
      if (error is! OperationalApiException) {
        final cached = await _offlineService.getCachedSuppliers(widget.apiService.userName);
        if (!mounted) return;
        if (cached.isNotEmpty) {
          final query = search?.trim().toLowerCase() ?? '';
          setState(() {
            _suppliers = cached.where((item) => item.name.toLowerCase().contains(query) || item.supplierCode.toLowerCase().contains(query)).toList();
            _isLoading = false;
          });
          _showMessage('تُعرض بيانات الموردين المحفوظة دون اتصال.');
          return;
        }
      }
      setState(() {
        _isLoading = false;
        _errorMessage = error is OperationalApiException
            ? error.message
            : 'تعذر تحميل الموردين. حاول مرة أخرى.';
      });
    }
  }

  Future<void> _showCreateDialog() async {
    final draft = await showDialog<SupplierDraft>(
      context: context,
      builder: (_) => const _SupplierEditorDialog(),
    );
    if (draft == null) return;

    try {
      final created = await widget.apiService.createSupplier(draft);
      if (!mounted) return;
      setState(() => _suppliers = [created, ..._suppliers]);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('تمت إضافة المورد: ${created.name}')),
      );
    } catch (error) {
      try {
        final local = await _offlineService.saveSupplierOffline(draft);
        if (!mounted) return;
        setState(() => _suppliers = [local, ..._suppliers]);
        _showMessage('تم حفظ المورد محليًا وبانتظار المزامنة: ${local.name}');
      } catch (_) {
        if (!mounted) return;
        _showMessage(_friendlyError(error));
      }
    }
  }

  Future<void> _showEditDialog(Supplier supplier) async {
    final draft = await showDialog<SupplierDraft>(
      context: context,
      builder: (_) => _SupplierEditorDialog(supplier: supplier),
    );
    if (draft == null) return;

    try {
      final updated = await widget.apiService.updateSupplier(supplier.id, draft);
      if (!mounted) return;
      setState(() {
        final index = _suppliers.indexWhere((item) => item.id == supplier.id);
        if (index >= 0) _suppliers[index] = updated;
      });
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('تم تحديث المورد: ${updated.name}')),
      );
    } catch (error) {
      try {
        final local = await _offlineService.updateSupplierOffline(supplier.id, draft);
        if (!mounted) return;
        setState(() {
          final index = _suppliers.indexWhere((item) => item.id == supplier.id);
          if (index >= 0) _suppliers[index] = local;
        });
        _showMessage('تم حفظ تحديث المورد محليًا وبانتظار المزامنة: ${local.name}');
      } catch (_) {
        if (!mounted) return;
        _showMessage(_friendlyError(error));
      }
    }
  }

  Future<void> _showInvoiceDialog(Supplier supplier) async {
    final result = await showDialog<Map<String, dynamic>>(
      context: context,
      barrierDismissible: false,
      builder: (_) => _SupplierInvoiceDialog(
        supplier: supplier,
        apiService: widget.apiService,
        offlineService: _offlineService,
      ),
    );
    if (result == null) return;
    _showMessage('تم حفظ فاتورة المورد.');
  }

  Future<void> _showPaymentDialog(Supplier supplier) async {
    final result = await showDialog<Map<String, dynamic>>(
      context: context,
      builder: (_) => _SupplierPaymentDialog(
        supplier: supplier,
        apiService: widget.apiService,
        offlineService: _offlineService,
      ),
    );
    if (result == null) return;
    _showMessage('تم حفظ دفعة المورد.');
  }

  Future<void> _showPaymentCorrections(Supplier supplier) async {
    await showDialog<void>(
      context: context,
      builder: (_) => _SupplierPaymentCorrectionsDialog(
        supplier: supplier, apiService: widget.apiService, offlineService: _offlineService,
      ),
    );
  }

  Future<void> _showInvoiceCorrections(Supplier supplier) async {
    await showDialog<void>(
      context: context,
      builder: (_) => _SupplierInvoiceCorrectionsDialog(
        supplier: supplier, apiService: widget.apiService, offlineService: _offlineService,
      ),
    );
  }

  Future<void> _showDetailsDialog(Supplier supplier) async {
    await showDialog<void>(
      context: context,
      builder: (_) => AlertDialog(
        title: Text(supplier.name),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text('الرمز: ${supplier.supplierCode}'),
            if (supplier.contactName != null)
              Text('جهة الاتصال: ${supplier.contactName}'),
            if (supplier.phone != null)
              Text('الهاتف: ${supplier.phone}'),
            if (supplier.whatsApp != null)
              Text('واتساب: ${supplier.whatsApp}'),
            if (supplier.email != null)
              Text('البريد الإلكتروني: ${supplier.email}'),
            Text('النوع: ${supplier.supplierType}'),
            Text('الحالة: ${supplier.status}'),
            if (supplier.notes != null)
              Text('الملاحظات: ${supplier.notes}'),
          ],
        ),
        actions: [
          FilledButton(
            onPressed: () => Navigator.of(context).pop(),
            child: const Text('إغلاق'),
          ),
        ],
      ),
    );
  }

  Future<void> _showStatementDialog(Supplier supplier) async {
    await showDialog<void>(
      context: context,
      builder: (_) => _SupplierStatementDialog(
        supplier: supplier,
        apiService: widget.apiService,
      ),
    );
  }

  String _friendlyError(Object error) {
    if (error is OperationalApiException) return error.message;
    return 'تعذر تنفيذ العملية. حاول مرة أخرى.';
  }

  void _showMessage(String message) {
    ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(message)));
  }

  @override
  Widget build(BuildContext context) {
    return SafeArea(
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            TextField(
              controller: _searchController,
              textInputAction: TextInputAction.search,
              onSubmitted: (value) => _loadSuppliers(search: value),
              decoration: InputDecoration(
                labelText: 'البحث عن مورد',
                prefixIcon: const Icon(Icons.search_rounded),
                suffixIcon: IconButton(
                  tooltip: 'مسح البحث',
                  onPressed: () {
                    _searchController.clear();
                    _loadSuppliers();
                  },
                  icon: const Icon(Icons.clear_rounded),
                ),
              ),
            ),
            const SizedBox(height: 12),
            Expanded(
              child: _isLoading
                  ? const OperationalLoadingPanel(label: 'جارٍ تحميل الموردين...')
                  : _errorMessage != null
                      ? OperationalErrorPanel(
                          message: _errorMessage!,
                          onRetry: () => _loadSuppliers(
                                search: _searchController.text,
                              ),
                        )
                      : _suppliers.isEmpty
                          ? const OperationalEmptyPanel(
                              message: 'لا توجد موردون مطابقة للبحث الحالي.',
                            )
                          : ListView.separated(
                              itemCount: _suppliers.length,
                              separatorBuilder: (_, _) =>
                                  const SizedBox(height: 8),
                              itemBuilder: (context, index) {
                                final supplier = _suppliers[index];
                                return Card(
                                  child: ListTile(
                                    onTap: () => _showDetailsDialog(supplier),
                                    title: Text(supplier.name),
                                    subtitle: Column(
                                      crossAxisAlignment:
                                          CrossAxisAlignment.start,
                                      children: [
                                        Text('الرمز: ${supplier.supplierCode}'),
                                        if (supplier.contactName != null)
                                          Text('جهة الاتصال: ${supplier.contactName}'),
                                        if (supplier.phone != null)
                                          Text('الهاتف: ${supplier.phone}'),
                                        if (supplier.whatsApp != null)
                                          Text('واتساب: ${supplier.whatsApp}'),
                                        if (supplier.email != null)
                                          Text('البريد: ${supplier.email}'),
                                      ],
                                    ),
                                    trailing: Row(
                                      mainAxisSize: MainAxisSize.min,
                                      children: [
                                        OperationalStatusChip(
                                          label: supplier.status,
                                        ),
                                        PopupMenuButton<String>(
                                          tooltip: 'عمليات المورد',
                                          onSelected: (value) {
                                            switch (value) {
                                              case 'edit':
                                                _showEditDialog(supplier);
                                                break;
                                              case 'invoice':
                                                _showInvoiceDialog(supplier);
                                                break;
                                              case 'invoice-correction':
                                                _showInvoiceCorrections(supplier);
                                                break;
                                              case 'payment':
                                                _showPaymentDialog(supplier);
                                                break;
                                              case 'payment-correction':
                                                _showPaymentCorrections(supplier);
                                                break;
                                              case 'statement':
                                                _showStatementDialog(supplier);
                                                break;
                                            }
                                          },
                                          itemBuilder: (_) => const [
                                            PopupMenuItem(
                                              value: 'edit',
                                              child: Text('تعديل المورد'),
                                            ),
                                            PopupMenuItem(
                                              value: 'invoice',
                                              child: Text('فاتورة شراء'),
                                            ),
                                            PopupMenuItem(
                                              value: 'invoice-correction',
                                              child: Text('تعديل فاتورة المورد'),
                                            ),
                                            PopupMenuItem(
                                              value: 'payment',
                                              child: Text('دفعة للمورد'),
                                            ),
                                            PopupMenuItem(
                                              value: 'payment-correction',
                                              child: Text('تصحيح دفعة المورد'),
                                            ),
                                            PopupMenuItem(
                                              value: 'statement',
                                              child: Text('كشف المورد'),
                                            ),
                                          ],
                                        ),
                                      ],
                                    ),
                                  ),
                                );
                              },
                            ),
            ),
            const SizedBox(height: 8),
            Align(
              alignment: AlignmentDirectional.centerEnd,
              child: FloatingActionButton.extended(
                heroTag: 'supplier-create-fab',
                onPressed: _showCreateDialog,
                icon: const Icon(Icons.add_business_rounded),
                label: const Text('مورد جديد'),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _SupplierEditorDialog extends StatefulWidget {
  const _SupplierEditorDialog({this.supplier});

  final Supplier? supplier;

  @override
  State<_SupplierEditorDialog> createState() => _SupplierEditorDialogState();
}

class _SupplierEditorDialogState extends State<_SupplierEditorDialog> {
  final _formKey = GlobalKey<FormState>();
  final _codeController = TextEditingController();
  final _nameController = TextEditingController();
  final _contactController = TextEditingController();
  final _phoneController = TextEditingController();
  final _whatsAppController = TextEditingController();
  final _emailController = TextEditingController();
  final _notesController = TextEditingController();
  String _supplierType = 'General';
  String _status = 'Active';

  @override
  void initState() {
    super.initState();
    final supplier = widget.supplier;
    if (supplier != null) {
      _codeController.text = supplier.supplierCode;
      _nameController.text = supplier.name;
      _contactController.text = supplier.contactName ?? '';
      _phoneController.text = supplier.phone ?? '';
      _whatsAppController.text = supplier.whatsApp ?? '';
      _emailController.text = supplier.email ?? '';
      _notesController.text = supplier.notes ?? '';
      _supplierType = supplier.supplierType;
      _status = supplier.status;
    }
  }

  @override
  void dispose() {
    _codeController.dispose();
    _nameController.dispose();
    _contactController.dispose();
    _phoneController.dispose();
    _whatsAppController.dispose();
    _emailController.dispose();
    _notesController.dispose();
    super.dispose();
  }

  void _submit() {
    if (!(_formKey.currentState?.validate() ?? false)) return;
    Navigator.of(context).pop(SupplierDraft(
      supplierCode: _codeController.text.trim(),
      name: _nameController.text.trim(),
      contactName: _emptyToNull(_contactController.text),
      phone: _emptyToNull(_phoneController.text),
      whatsApp: _emptyToNull(_whatsAppController.text),
      email: _emptyToNull(_emailController.text),
      supplierType: _supplierType,
      status: _status,
      notes: _emptyToNull(_notesController.text),
    ));
  }

  String? _emptyToNull(String value) {
    final trimmed = value.trim();
    return trimmed.isEmpty ? null : trimmed;
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: Text(widget.supplier == null ? 'إضافة مورد' : 'تعديل المورد'),
      content: SizedBox(
        width: 520,
        child: SingleChildScrollView(
          child: Form(
            key: _formKey,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                TextFormField(
                  controller: _codeController,
                  decoration: const InputDecoration(labelText: 'رمز المورد'),
                  validator: (value) => value == null || value.trim().isEmpty
                      ? 'رمز المورد مطلوب'
                      : null,
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _nameController,
                  decoration: const InputDecoration(labelText: 'اسم المورد'),
                  validator: (value) => value == null || value.trim().isEmpty
                      ? 'اسم المورد مطلوب'
                      : null,
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _contactController,
                  decoration: const InputDecoration(labelText: 'جهة الاتصال'),
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _phoneController,
                  decoration: const InputDecoration(labelText: 'الهاتف'),
                  keyboardType: TextInputType.phone,
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _whatsAppController,
                  decoration: const InputDecoration(labelText: 'واتساب'),
                  keyboardType: TextInputType.phone,
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _emailController,
                  decoration: const InputDecoration(labelText: 'البريد الإلكتروني'),
                  keyboardType: TextInputType.emailAddress,
                ),
                const SizedBox(height: 12),
                DropdownButtonFormField<String>(
                  initialValue: _supplierType,
                  decoration: const InputDecoration(labelText: 'نوع المورد'),
                  items: const [
                    DropdownMenuItem(value: 'General', child: Text('عام')),
                    DropdownMenuItem(value: 'RawMaterial', child: Text('مواد خام')),
                    DropdownMenuItem(value: 'Maintenance', child: Text('صيانة')),
                  ],
                  onChanged: (value) {
                    if (value != null) setState(() => _supplierType = value);
                  },
                ),
                const SizedBox(height: 12),
                DropdownButtonFormField<String>(
                  initialValue: _status,
                  decoration: const InputDecoration(labelText: 'الحالة'),
                  items: const [
                    DropdownMenuItem(value: 'Active', child: Text('نشط')),
                    DropdownMenuItem(value: 'Inactive', child: Text('غير نشط')),
                    DropdownMenuItem(value: 'Suspended', child: Text('موقوف')),
                  ],
                  onChanged: (value) {
                    if (value != null) setState(() => _status = value);
                  },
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
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('إلغاء'),
        ),
        FilledButton(onPressed: _submit, child: const Text('حفظ')),
      ],
    );
  }
}

class _SupplierInvoiceLineDraft {
  _SupplierInvoiceLineDraft()
      : quantityController = TextEditingController(text: '1');

  final TextEditingController descriptionController = TextEditingController();
  final TextEditingController quantityController;
  final TextEditingController unitPriceController = TextEditingController();
  final TextEditingController referenceController = TextEditingController();
  final FocusNode descriptionFocus = FocusNode();
  final FocusNode quantityFocus = FocusNode();
  final FocusNode unitPriceFocus = FocusNode();
  final FocusNode referenceFocus = FocusNode();

  void dispose() {
    descriptionController.dispose();
    quantityController.dispose();
    unitPriceController.dispose();
    referenceController.dispose();
    descriptionFocus.dispose();
    quantityFocus.dispose();
    unitPriceFocus.dispose();
    referenceFocus.dispose();
  }

  double get lineTotal {
    final quantity = double.tryParse(quantityController.text.trim()) ?? 0;
    final unitPrice = double.tryParse(unitPriceController.text.trim()) ?? 0;
    return quantity > 0 && unitPrice >= 0 ? quantity * unitPrice : 0;
  }
}

class _SupplierInvoiceDialog extends StatefulWidget {
  const _SupplierInvoiceDialog({
    required this.supplier,
    required this.apiService,
    required this.offlineService,
  });

  final Supplier supplier;
  final SupplierApiService apiService;
  final SupplierOfflineService offlineService;

  @override
  State<_SupplierInvoiceDialog> createState() =>
      _SupplierInvoiceDialogState();
}

class _SupplierInvoiceDialogState extends State<_SupplierInvoiceDialog> {
  final _formKey = GlobalKey<FormState>();
  final _invoiceNumberController = TextEditingController();
  final _invoiceReferenceController = TextEditingController();
  final _notesController = TextEditingController();
  final List<_SupplierInvoiceLineDraft> _lines = [
    _SupplierInvoiceLineDraft(),
  ];
  DateTime _operationDate = DateTime.now();
  bool _isSaving = false;
  String? _errorMessage;

  @override
  void dispose() {
    _invoiceNumberController.dispose();
    _invoiceReferenceController.dispose();
    _notesController.dispose();
    for (final line in _lines) {
      line.dispose();
    }
    super.dispose();
  }

  bool get _hasUnsavedData {
    if (_invoiceNumberController.text.isNotEmpty ||
        _invoiceReferenceController.text.isNotEmpty ||
        _notesController.text.isNotEmpty) {
      return true;
    }
    return _lines.any((line) =>
        line.descriptionController.text.isNotEmpty ||
        line.quantityController.text != '1' ||
        line.unitPriceController.text.isNotEmpty ||
        line.referenceController.text.isNotEmpty);
  }

  double get _invoiceTotal {
    return _lines.fold(0, (total, line) => total + line.lineTotal);
  }

  void _addLine() {
    setState(() {
      _lines.add(_SupplierInvoiceLineDraft());
    });
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted) return;
      _lines.last.descriptionFocus.requestFocus();
    });
  }

  void _removeLine(int index) {
    setState(() {
      final line = _lines.removeAt(index);
      line.dispose();
    });
  }

  void _moveToNextReference(int index) {
    if (index == _lines.length - 1) {
      _addLine();
    } else {
      _lines[index + 1].descriptionFocus.requestFocus();
    }
  }

  Future<bool> _confirmDiscard() async {
    if (!_hasUnsavedData || _isSaving) return true;
    final discard = await showDialog<bool>(
      context: context,
      barrierDismissible: false,
      builder: (_) => AlertDialog(
        title: const Text('تجاهل المسودة؟'),
        content: const Text('توجد بيانات فاتورة غير محفوظة.'),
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

  Future<void> _submit() async {
    if (_isSaving) return;
    if (_lines.isEmpty) {
      setState(() => _errorMessage = 'يجب أن تحتوي الفاتورة على بند واحد على الأقل.');
      return;
    }
    if (!(_formKey.currentState?.validate() ?? false)) return;

    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });

    final key = 'supplier-invoice-${widget.supplier.id}-${DateTime.now().microsecondsSinceEpoch}';
    try {
      final result = await widget.apiService.createInvoice(
        supplierId: widget.supplier.id,
        invoiceNumber: _invoiceNumberController.text.trim(),
        operationDate: _operationDate,
        currency: yasinWorkshopCurrencyCode,
        lines: _lines
            .map((line) => {
                  'Description': line.descriptionController.text.trim(),
                  'Quantity': double.parse(line.quantityController.text.trim()),
                  'UnitPrice': double.parse(line.unitPriceController.text.trim()),
                })
            .toList(growable: false),
        reference: _invoiceReferenceController.text.trim().isEmpty
            ? null
            : _invoiceReferenceController.text.trim(),
        notes: _notesController.text.trim().isEmpty
            ? null
            : _notesController.text.trim(),
        idempotencyKey: key,
      );
      if (!mounted) return;
      Navigator.of(context).pop(result);
    } catch (error) {
      try {
        await widget.offlineService.saveInvoiceOffline(
          supplierId: widget.supplier.id,
          invoiceNumber: _invoiceNumberController.text.trim(),
          operationDate: _operationDate,
          currency: yasinWorkshopCurrencyCode,
          lines: _lines
              .map((line) => {
                    'Description': line.descriptionController.text.trim(),
                    'Quantity': double.parse(line.quantityController.text.trim()),
                    'UnitPrice': double.parse(line.unitPriceController.text.trim()),
                  })
              .toList(growable: false),
          reference: _invoiceReferenceController.text.trim().isEmpty
              ? null
              : _invoiceReferenceController.text.trim(),
          notes: _notesController.text.trim().isEmpty
              ? null
              : _notesController.text.trim(),
          idempotencyKey: key,
        );
        if (!mounted) return;
        Navigator.of(context).pop(<String, dynamic>{
          'offline': true,
          'idempotencyKey': key,
        });
        return;
      } catch (_) {}

      if (!mounted) return;
      setState(() {
        _isSaving = false;
        _errorMessage = error is OperationalApiException
            ? error.message
            : 'تعذر حفظ فاتورة المورد.';
      });
    }
  }

  Future<void> _close() async {
    if (await _confirmDiscard() && mounted) {
      Navigator.of(context).pop();
    }
  }

  @override
  Widget build(BuildContext context) {
    final size = MediaQuery.sizeOf(context);
    final narrow = size.width < 600;

    return PopScope(
      canPop: !_hasUnsavedData || _isSaving,
      onPopInvokedWithResult: (didPop, result) async {
        if (didPop || _isSaving) return;
        if (await _confirmDiscard() && context.mounted) {
          Navigator.of(context).pop();
        }
      },
      child: AlertDialog(
        insetPadding: EdgeInsets.symmetric(
          horizontal: narrow ? 8 : 24,
          vertical: narrow ? 8 : 24,
        ),
        title: Text('فاتورة شراء - ${widget.supplier.name}'),
        content: SizedBox(
          width: narrow ? size.width - 16 : 720,
          child: SingleChildScrollView(
            child: Form(
              key: _formKey,
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                mainAxisSize: MainAxisSize.min,
                children: [
                  if (_errorMessage != null)
                    Text(
                      _errorMessage!,
                      style: TextStyle(
                        color: Theme.of(context).colorScheme.error,
                      ),
                    ),
                  TextFormField(
                    controller: _invoiceNumberController,
                    textInputAction: TextInputAction.next,
                    decoration: const InputDecoration(labelText: 'رقم الفاتورة'),
                    validator: (value) => value == null || value.trim().isEmpty
                        ? 'رقم الفاتورة مطلوب'
                        : null,
                    onEditingComplete: () => FocusScope.of(context).nextFocus(),
                  ),
                  const SizedBox(height: 12),
                  TextFormField(
                    controller: _invoiceReferenceController,
                    enabled: !_isSaving,
                    textInputAction: TextInputAction.next,
                    decoration:
                        const InputDecoration(labelText: 'مرجع الفاتورة الاختياري'),
                  ),
                  const SizedBox(height: 12),
                  OutlinedButton.icon(
                    onPressed: _isSaving
                        ? null
                        : () async {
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
                  ..._lines.asMap().entries.map((entry) {
                    final index = entry.key;
                    final line = entry.value;
                    return Card(
                      margin: const EdgeInsets.only(bottom: 12),
                      child: Padding(
                        padding: const EdgeInsets.all(12),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            Row(
                              children: [
                                Expanded(
                                  child: Text(
                                    'البند ${index + 1}',
                                    style: Theme.of(context)
                                        .textTheme
                                        .titleMedium,
                                  ),
                                ),
                                IconButton(
                                  tooltip: 'حذف البند',
                                  onPressed: _isSaving
                                      ? null
                                      : () => _removeLine(index),
                                  icon: const Icon(Icons.delete_outline_rounded),
                                ),
                              ],
                            ),
                            TextFormField(
                              controller: line.descriptionController,
                              focusNode: line.descriptionFocus,
                              enabled: !_isSaving,
                              textInputAction: TextInputAction.next,
                              decoration:
                                  const InputDecoration(labelText: 'وصف البند أو المادة'),
                              validator: (value) => value == null ||
                                      value.trim().isEmpty
                                  ? 'وصف البند مطلوب'
                                  : null,
                              onChanged: (_) => setState(() {}),
                              onFieldSubmitted: (_) => line.quantityFocus.requestFocus(),
                            ),
                            const SizedBox(height: 12),
                            LayoutBuilder(
                              builder: (context, constraints) {
                                final stackFields = constraints.maxWidth < 520;
                                final quantityField = TextFormField(
                                  controller: line.quantityController,
                                  focusNode: line.quantityFocus,
                                  enabled: !_isSaving,
                                  textInputAction: TextInputAction.next,
                                  decoration:
                                      const InputDecoration(labelText: 'الكمية'),
                                  keyboardType:
                                      const TextInputType.numberWithOptions(
                                    decimal: true,
                                  ),
                                  validator: (value) {
                                    final parsed =
                                        double.tryParse(value?.trim() ?? '');
                                    return parsed == null || parsed <= 0
                                        ? 'كمية صالحة مطلوبة'
                                        : null;
                                  },
                                  onChanged: (_) => setState(() {}),
                                  onFieldSubmitted: (_) =>
                                      line.unitPriceFocus.requestFocus(),
                                );
                                final unitPriceField = TextFormField(
                                  controller: line.unitPriceController,
                                  focusNode: line.unitPriceFocus,
                                  enabled: !_isSaving,
                                  textInputAction: TextInputAction.next,
                                  decoration:
                                      const InputDecoration(labelText: 'سعر الوحدة'),
                                  keyboardType:
                                      const TextInputType.numberWithOptions(
                                    decimal: true,
                                  ),
                                  validator: (value) {
                                    final parsed =
                                        double.tryParse(value?.trim() ?? '');
                                    return parsed == null || parsed < 0
                                        ? 'سعر صالح مطلوب'
                                        : null;
                                  },
                                  onChanged: (_) => setState(() {}),
                                  onFieldSubmitted: (_) =>
                                      line.referenceFocus.requestFocus(),
                                );
                                if (stackFields) {
                                  return Column(
                                    children: [
                                      quantityField,
                                      const SizedBox(height: 12),
                                      unitPriceField,
                                    ],
                                  );
                                }
                                return Row(
                                  children: [
                                    Expanded(child: quantityField),
                                    const SizedBox(width: 12),
                                    Expanded(child: unitPriceField),
                                  ],
                                );
                              },
                            ),
                            const SizedBox(height: 12),
                            TextFormField(
                              controller: line.referenceController,
                              focusNode: line.referenceFocus,
                              enabled: !_isSaving,
                              textInputAction: TextInputAction.next,
                              decoration:
                                  const InputDecoration(labelText: 'المرجع الاختياري'),
                              onFieldSubmitted: (_) => _moveToNextReference(index),
                            ),
                            const SizedBox(height: 8),
                            Align(
                              alignment: AlignmentDirectional.centerEnd,
                              child: Text(
                                'إجمالي البند: ${line.lineTotal.toStringAsFixed(2)} ر.س',
                                style: Theme.of(context).textTheme.titleSmall,
                              ),
                            ),
                          ],
                        ),
                      ),
                    );
                  }),
                  OutlinedButton.icon(
                    onPressed: _isSaving ? null : _addLine,
                    icon: const Icon(Icons.add_rounded),
                    label: const Text('إضافة بند جديد'),
                  ),
                  const SizedBox(height: 12),
                  TextFormField(
                    controller: _notesController,
                    enabled: !_isSaving,
                    decoration:
                        const InputDecoration(labelText: 'ملاحظات الفاتورة'),
                    maxLines: 2,
                  ),
                  const SizedBox(height: 12),
                  Text(
                    'إجمالي الفاتورة: ${_invoiceTotal.toStringAsFixed(2)} ر.س',
                    textAlign: TextAlign.center,
                    style: Theme.of(context).textTheme.titleLarge,
                  ),
                ],
              ),
            ),
          ),
        ),
        actions: [
          TextButton(
            onPressed: _isSaving ? null : _close,
            child: const Text('إلغاء'),
          ),
          FilledButton(
            onPressed: _isSaving ? null : _submit,
            child: Text(_isSaving ? 'جارٍ الحفظ...' : 'حفظ الفاتورة'),
          ),
        ],
      ),
    );
  }
}

class _SupplierPaymentDialog extends StatefulWidget {
  const _SupplierPaymentDialog({
    required this.supplier,
    required this.apiService,
    required this.offlineService,
  });

  final Supplier supplier;
  final SupplierApiService apiService;
  final SupplierOfflineService offlineService;

  @override
  State<_SupplierPaymentDialog> createState() =>
      _SupplierPaymentDialogState();
}

class _SupplierPaymentDialogState extends State<_SupplierPaymentDialog> {
  final _formKey = GlobalKey<FormState>();
  final _amountController = TextEditingController();
  final _referenceController = TextEditingController();
  final _notesController = TextEditingController();
  DateTime _operationDate = DateTime.now();
  bool _isSaving = false;
  String? _errorMessage;

  @override
  void dispose() {
    _amountController.dispose();
    _referenceController.dispose();
    _notesController.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (!(_formKey.currentState?.validate() ?? false) || _isSaving) return;
    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });

    final key = 'supplier-payment-${widget.supplier.id}-${DateTime.now().microsecondsSinceEpoch}';
    try {
      final result = await widget.apiService.createPayment(
        supplierId: widget.supplier.id,
        operationDate: _operationDate,
        amount: double.parse(_amountController.text.trim()),
        currency: yasinWorkshopCurrencyCode,
        reference: _referenceController.text.trim().isEmpty
            ? null
            : _referenceController.text.trim(),
        notes: _notesController.text.trim().isEmpty
            ? null
            : _notesController.text.trim(),
        idempotencyKey: key,
      );
      if (!mounted) return;
      Navigator.of(context).pop(result);
    } catch (error) {
      try {
        await widget.offlineService.savePaymentOffline(
          supplierId: widget.supplier.id,
          operationDate: _operationDate,
          amount: double.parse(_amountController.text.trim()),
          currency: yasinWorkshopCurrencyCode,
          reference: _referenceController.text.trim().isEmpty
              ? null
              : _referenceController.text.trim(),
          notes: _notesController.text.trim().isEmpty
              ? null
              : _notesController.text.trim(),
          idempotencyKey: key,
        );
        if (!mounted) return;
        Navigator.of(context).pop(<String, dynamic>{
          'offline': true,
          'idempotencyKey': key,
        });
        return;
      } catch (_) {}

      if (!mounted) return;
      setState(() {
        _isSaving = false;
        _errorMessage = error is OperationalApiException
            ? error.message
            : 'تعذر حفظ دفعة المورد.';
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: Text('دفعة للمورد - ${widget.supplier.name}'),
      content: SizedBox(
        width: 460,
        child: SingleChildScrollView(
          child: Form(
            key: _formKey,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                if (_errorMessage != null)
                  Text(_errorMessage!, style: TextStyle(color: Theme.of(context).colorScheme.error)),
                OutlinedButton.icon(
                  onPressed: () async {
                    final picked = await showDatePicker(
                      context: context,
                      initialDate: _operationDate,
                      firstDate: DateTime(2020),
                      lastDate: DateTime(2100),
                    );
                    if (picked != null) setState(() => _operationDate = picked);
                  },
                  icon: const Icon(Icons.calendar_today_rounded),
                  label: Text('التاريخ: ${_operationDate.year}-${_operationDate.month.toString().padLeft(2, '0')}-${_operationDate.day.toString().padLeft(2, '0')}'),
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _amountController,
                  decoration: const InputDecoration(labelText: 'المبلغ'),
                  keyboardType: const TextInputType.numberWithOptions(decimal: true),
                  validator: (value) {
                    final parsed = double.tryParse(value?.trim() ?? '');
                    return parsed == null || parsed <= 0
                        ? 'مبلغ صالح مطلوب'
                        : null;
                  },
                ),
                const SizedBox(height: 12),
                TextFormField(
                  controller: _referenceController,
                  decoration: const InputDecoration(labelText: 'مرجع اختياري'),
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
          child: Text(_isSaving ? 'جارٍ الحفظ...' : 'حفظ الدفعة'),
        ),
      ],
    );
  }
}

class _SupplierInvoiceCorrectionsDialog extends StatefulWidget {
  const _SupplierInvoiceCorrectionsDialog({required this.supplier, required this.apiService, required this.offlineService});

  final Supplier supplier;
  final SupplierApiService apiService;
  final SupplierOfflineService offlineService;

  @override
  State<_SupplierInvoiceCorrectionsDialog> createState() => _SupplierInvoiceCorrectionsDialogState();
}

class _SupplierInvoiceCorrectionsDialogState extends State<_SupplierInvoiceCorrectionsDialog> {
  List<Map<String, dynamic>> _invoices = [];
  bool _loading = true;
  String? _message;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() => _loading = true);
    try {
      final invoices = await widget.apiService.fetchInvoices(widget.supplier.id);
      await widget.offlineService.cacheInvoiceRecords(widget.supplier.id, invoices, userName: widget.apiService.userName);
      if (mounted) setState(() { _invoices = invoices; _loading = false; });
    } on OperationalApiException catch (error) {
      if (mounted) setState(() { _invoices = []; _loading = false; _message = error.message; });
    } catch (_) {
      final invoices = await widget.offlineService.getCachedInvoiceRecords(widget.supplier.id, userName: widget.apiService.userName);
      if (mounted) setState(() { _invoices = invoices; _loading = false; _message ??= 'تُعرض آخر بيانات محفوظة؛ التعديل يحتاج اعتماد الخادم.'; });
    }
  }

  Future<void> _correct(Map<String, dynamic> invoice) async {
    final id = (invoice['id'] ?? invoice['Id'] ?? '').toString();
    final version = (invoice['version'] ?? invoice['Version'] ?? '').toString();
    if (id.isEmpty || version.isEmpty) {
      setState(() => _message = 'يلزم تحديث الفاتورة من الخادم قبل تعديلها.');
      return;
    }
    final values = await showDialog<Map<String, dynamic>>(
      context: context, builder: (_) => _SupplierInvoiceCorrectionForm(invoice: invoice),
    );
    if (!mounted || values == null) return;
    try {
      await widget.offlineService.queueInvoiceCorrection(
        supplierId: widget.supplier.id, invoiceId: id, expectedVersion: version,
        invoiceNumber: values['invoiceNumber'] as String,
        lines: values['lines'] as List<Map<String, dynamic>>,
        reference: values['reference'] as String?, notes: values['notes'] as String?,
        reason: values['reason'] as String, userName: widget.apiService.userName,
      );
      final pushed = await widget.offlineService.pushPendingInvoiceCorrections(
        supplierId: widget.supplier.id, baseUrl: widget.apiService.config.baseUrl,
        authToken: widget.apiService.config.authToken, userName: widget.apiService.userName,
        client: widget.apiService.client,
      );
      if (mounted) setState(() => _message = pushed > 0 ? 'اعتُمد تعديل الفاتورة.' : 'التعديل بانتظار المزامنة.');
    } on StateError catch (error) {
      if (mounted) setState(() => _message = error.message.toString());
    } catch (_) {
      if (mounted) setState(() => _message = 'حُفظ التعديل وبانتظار اعتماد الخادم.');
    }
    if (mounted) await _load();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: Text('فواتير ${widget.supplier.name}'),
    content: SizedBox(width: 540, height: 360, child: Column(children: [
      if (_message != null) Padding(padding: const EdgeInsets.only(bottom: 8), child: Text(_message!)),
      Expanded(child: _loading ? const Center(child: CircularProgressIndicator()) : _invoices.isEmpty
        ? const Center(child: Text('لا توجد فواتير محفوظة.'))
        : ListView.builder(itemCount: _invoices.length, itemBuilder: (_, index) {
            final invoice = _invoices[index];
            final status = (invoice['status'] ?? invoice['Status'] ?? '').toString();
            return ListTile(
              title: Text('${invoice['invoiceNumber'] ?? invoice['InvoiceNumber'] ?? '-'}'),
              subtitle: Text('${invoice['totalAmount'] ?? invoice['TotalAmount'] ?? '-'} ${yasinWorkshopCurrencyDisplay((invoice['currency'] ?? invoice['Currency'])?.toString())}'),
              trailing: IconButton(tooltip: 'تعديل الفاتورة', icon: const Icon(Icons.edit_outlined),
                onPressed: status.toLowerCase() == 'posted' ? () => _correct(invoice) : null),
            );
          })),
    ])),
    actions: [TextButton(onPressed: () => Navigator.pop(context), child: const Text('إغلاق'))],
  );
}

class _SupplierInvoiceCorrectionForm extends StatefulWidget {
  const _SupplierInvoiceCorrectionForm({required this.invoice});
  final Map<String, dynamic> invoice;

  @override
  State<_SupplierInvoiceCorrectionForm> createState() => _SupplierInvoiceCorrectionFormState();
}

class _SupplierInvoiceCorrectionFormState extends State<_SupplierInvoiceCorrectionForm> {
  final _form = GlobalKey<FormState>();
  late final _number = TextEditingController(text: '${widget.invoice['invoiceNumber'] ?? widget.invoice['InvoiceNumber'] ?? ''}');
  late final _reference = TextEditingController(text: '${widget.invoice['reference'] ?? widget.invoice['Reference'] ?? ''}');
  late final _notes = TextEditingController(text: '${widget.invoice['notes'] ?? widget.invoice['Notes'] ?? ''}');
  final _reason = TextEditingController();
  final _lines = <_SupplierInvoiceLineDraft>[];
  final _removed = <_SupplierInvoiceLineDraft>[];

  @override
  void initState() {
    super.initState();
    final lines = widget.invoice['lines'] ?? widget.invoice['Lines'];
    if (lines is List) {
      for (final item in lines.whereType<Map<String, dynamic>>()) {
        final line = _SupplierInvoiceLineDraft();
        line.descriptionController.text = '${item['description'] ?? item['Description'] ?? ''}';
        line.quantityController.text = '${item['quantity'] ?? item['Quantity'] ?? ''}';
        line.unitPriceController.text = '${item['unitPrice'] ?? item['UnitPrice'] ?? ''}';
        _lines.add(line);
      }
    }
    if (_lines.isEmpty) _lines.add(_SupplierInvoiceLineDraft());
  }

  @override
  void dispose() {
    _number.dispose();
    _reference.dispose();
    _notes.dispose();
    _reason.dispose();
    for (final line in [..._lines, ..._removed]) { line.dispose(); }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: const Text('تعديل فاتورة المورد'),
    content: SizedBox(width: 540, child: Form(key: _form, child: SingleChildScrollView(child: Column(mainAxisSize: MainAxisSize.min, children: [
      TextFormField(controller: _number, maxLength: 64, decoration: const InputDecoration(labelText: 'رقم الفاتورة'),
        validator: (value) => value?.trim().isNotEmpty == true ? null : 'رقم الفاتورة مطلوب'),
      for (var index = 0; index < _lines.length; index++) ...[
        Row(children: [Expanded(child: Text('البند ${index + 1}')), IconButton(
          tooltip: 'حذف البند', icon: const Icon(Icons.delete_outline), onPressed: _lines.length > 1 ? () {
            setState(() => _removed.add(_lines.removeAt(index)));
          } : null)],),
        TextFormField(controller: _lines[index].descriptionController, maxLength: 512,
          decoration: const InputDecoration(labelText: 'الوصف'), validator: (value) => value?.trim().isNotEmpty == true ? null : 'الوصف مطلوب'),
        Row(children: [
          Expanded(child: TextFormField(controller: _lines[index].quantityController,
            keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'الكمية'),
            validator: (value) { final number = double.tryParse(value ?? ''); return number != null && number.isFinite && number > 0 ? null : 'كمية غير صالحة'; })),
          const SizedBox(width: 8),
          Expanded(child: TextFormField(controller: _lines[index].unitPriceController,
            keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'السعر'),
            validator: (value) { final number = double.tryParse(value ?? ''); return number != null && number.isFinite && number > 0 ? null : 'سعر غير صالح'; })),
        ]),
      ],
      TextButton.icon(onPressed: () => setState(() => _lines.add(_SupplierInvoiceLineDraft())), icon: const Icon(Icons.add), label: const Text('إضافة بند')),
      TextFormField(controller: _reference, maxLength: 128, decoration: const InputDecoration(labelText: 'المرجع')),
      TextFormField(controller: _notes, decoration: const InputDecoration(labelText: 'الملاحظات')),
      TextFormField(controller: _reason, maxLength: 512, decoration: const InputDecoration(labelText: 'سبب التعديل'),
        validator: (value) => value?.trim().isNotEmpty == true ? null : 'السبب مطلوب'),
    ])))),
    actions: [
      TextButton(onPressed: () => Navigator.pop(context), child: const Text('إلغاء')),
      FilledButton(onPressed: () {
        if (_form.currentState!.validate()) {
          Navigator.pop(context, {
            'invoiceNumber': _number.text.trim(), 'reference': _reference.text.trim(), 'notes': _notes.text.trim(),
            'reason': _reason.text.trim(),
            'lines': _lines.map((line) => <String, dynamic>{'description': line.descriptionController.text.trim(),
              'quantity': double.parse(line.quantityController.text), 'unitPrice': double.parse(line.unitPriceController.text)}).toList(),
          });
        }
      }, child: const Text('حفظ')),
    ],
  );
}

class _SupplierPaymentCorrectionsDialog extends StatefulWidget {
  const _SupplierPaymentCorrectionsDialog({required this.supplier, required this.apiService, required this.offlineService});

  final Supplier supplier;
  final SupplierApiService apiService;
  final SupplierOfflineService offlineService;

  @override
  State<_SupplierPaymentCorrectionsDialog> createState() => _SupplierPaymentCorrectionsDialogState();
}

class _SupplierPaymentCorrectionsDialogState extends State<_SupplierPaymentCorrectionsDialog> {
  List<Map<String, dynamic>> _payments = [];
  bool _loading = true;
  String? _message;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() => _loading = true);
    try {
      final payments = await widget.apiService.fetchPayments(widget.supplier.id);
      await widget.offlineService.cachePaymentRecords(widget.supplier.id, payments, userName: widget.apiService.userName);
      if (mounted) setState(() { _payments = payments; _loading = false; });
    } on OperationalApiException catch (error) {
      if (mounted) setState(() { _payments = []; _loading = false; _message = error.message; });
    } catch (_) {
      final payments = await widget.offlineService.getCachedPaymentRecords(widget.supplier.id, userName: widget.apiService.userName);
      if (mounted) setState(() { _payments = payments; _loading = false; _message ??= 'تُعرض آخر بيانات محفوظة؛ التصحيح يحتاج اعتماد الخادم.'; });
    }
  }

  Future<void> _correct(Map<String, dynamic> payment) async {
    final id = (payment['id'] ?? payment['Id'] ?? '').toString();
    final version = (payment['version'] ?? payment['Version'] ?? '').toString();
    if (id.isEmpty || version.isEmpty) {
      setState(() => _message = 'يلزم تحديث الدفعة من الخادم قبل تصحيحها.');
      return;
    }
    final values = await showDialog<Map<String, dynamic>>(
      context: context, builder: (_) => _SupplierPaymentCorrectionForm(payment: payment),
    );
    if (!mounted || values == null) return;
    try {
      await widget.offlineService.queuePaymentCorrection(
        supplierId: widget.supplier.id, paymentId: id, expectedVersion: version,
        amount: values['amount'] as double, reference: values['reference'] as String?,
        notes: values['notes'] as String?, reason: values['reason'] as String,
        userName: widget.apiService.userName,
      );
      final pushed = await widget.offlineService.pushPendingPaymentCorrections(
        supplierId: widget.supplier.id, baseUrl: widget.apiService.config.baseUrl,
        authToken: widget.apiService.config.authToken, userName: widget.apiService.userName,
        client: widget.apiService.client,
      );
      if (mounted) setState(() => _message = pushed > 0 ? 'اعتُمد تصحيح الدفعة.' : 'التصحيح بانتظار المزامنة.');
    } on StateError catch (error) {
      if (mounted) setState(() => _message = error.message.toString());
    } catch (_) {
      if (mounted) setState(() => _message = 'حُفظ التصحيح وبانتظار اعتماد الخادم.');
    }
    if (mounted) await _load();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: Text('دفعات ${widget.supplier.name}'),
    content: SizedBox(
      width: 540, height: 360,
      child: Column(children: [
        if (_message != null) Padding(padding: const EdgeInsets.only(bottom: 8), child: Text(_message!)),
        Expanded(child: _loading
          ? const Center(child: CircularProgressIndicator())
          : _payments.isEmpty
            ? const Center(child: Text('لا توجد دفعات محفوظة.'))
            : ListView.builder(itemCount: _payments.length, itemBuilder: (_, index) {
                final payment = _payments[index];
                final status = (payment['status'] ?? payment['Status'] ?? '').toString();
                return ListTile(
                  title: Text('${payment['amount'] ?? payment['Amount'] ?? '-'} ${yasinWorkshopCurrencyDisplay((payment['currency'] ?? payment['Currency'])?.toString())}'),
                  subtitle: Text('${payment['operationDate'] ?? payment['OperationDate'] ?? ''}'),
                  trailing: IconButton(
                    tooltip: 'تصحيح الدفعة', icon: const Icon(Icons.edit_outlined),
                    onPressed: status.toLowerCase() == 'posted' ? () => _correct(payment) : null,
                  ),
                );
              })),
      ]),
    ),
    actions: [TextButton(onPressed: () => Navigator.pop(context), child: const Text('إغلاق'))],
  );
}

class _SupplierPaymentCorrectionForm extends StatefulWidget {
  const _SupplierPaymentCorrectionForm({required this.payment});
  final Map<String, dynamic> payment;

  @override
  State<_SupplierPaymentCorrectionForm> createState() => _SupplierPaymentCorrectionFormState();
}

class _SupplierPaymentCorrectionFormState extends State<_SupplierPaymentCorrectionForm> {
  final _form = GlobalKey<FormState>();
  late final _amount = TextEditingController(text: '${widget.payment['amount'] ?? widget.payment['Amount'] ?? ''}');
  late final _reference = TextEditingController(text: '${widget.payment['reference'] ?? widget.payment['Reference'] ?? ''}');
  late final _notes = TextEditingController(text: '${widget.payment['notes'] ?? widget.payment['Notes'] ?? ''}');
  final _reason = TextEditingController();

  @override
  void dispose() {
    _amount.dispose();
    _reference.dispose();
    _notes.dispose();
    _reason.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: const Text('تصحيح دفعة المورد'),
    content: Form(key: _form, child: SingleChildScrollView(child: Column(mainAxisSize: MainAxisSize.min, children: [
      TextFormField(controller: _amount, keyboardType: const TextInputType.numberWithOptions(decimal: true),
        decoration: const InputDecoration(labelText: 'المبلغ'), validator: (value) {
          final amount = double.tryParse(value ?? '');
          return amount != null && amount.isFinite && amount > 0 ? null : 'أدخل مبلغًا صحيحًا';
        }),
      TextFormField(controller: _reference, maxLength: 128, decoration: const InputDecoration(labelText: 'المرجع')),
      TextFormField(controller: _notes, decoration: const InputDecoration(labelText: 'الملاحظات')),
      TextFormField(controller: _reason, maxLength: 512, decoration: const InputDecoration(labelText: 'سبب التصحيح'),
        validator: (value) => value?.trim().isNotEmpty == true ? null : 'السبب مطلوب'),
    ]))),
    actions: [
      TextButton(onPressed: () => Navigator.pop(context), child: const Text('إلغاء')),
      FilledButton(onPressed: () {
        if (_form.currentState!.validate()) {
          Navigator.pop(context, {'amount': double.parse(_amount.text), 'reference': _reference.text.trim(),
            'notes': _notes.text.trim(), 'reason': _reason.text.trim()});
        }
      }, child: const Text('حفظ')),
    ],
  );
}

class _SupplierStatementDialog extends StatefulWidget {
  const _SupplierStatementDialog({
    required this.supplier,
    required this.apiService,
  });

  final Supplier supplier;
  final SupplierApiService apiService;

  @override
  State<_SupplierStatementDialog> createState() =>
      _SupplierStatementDialogState();
}

class _SupplierStatementDialogState extends State<_SupplierStatementDialog> {
  bool _isLoading = false;
  String? _errorMessage;
  Map<String, dynamic>? _statement;
  DateTime _from = DateTime(DateTime.now().year, DateTime.now().month, 1);
  DateTime _to = DateTime.now();

  Future<void> _load() async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });
    try {
      final statement = await widget.apiService.fetchStatement(
        supplierId: widget.supplier.id,
        from: _from,
        to: _to,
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
            : 'تعذر تحميل كشف المورد.';
      });
    }
  }

  Future<void> _shareStatement() async {
    if (_statement == null) return;

    late final String fileName;
    late final File file;
    try {
      final bytes = await widget.apiService.fetchStatementPdf(
        supplierId: widget.supplier.id,
        from: _from,
        to: _to,
      );
      fileName = safePdfOwnerFileName(widget.supplier.name);
      file = File('${Directory.systemTemp.path}${Platform.pathSeparator}$fileName');
      await file.writeAsBytes(bytes, flush: true);
    } catch (_) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('تعذر تجهيز ملف PDF لكشف المورد.')),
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

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: Text('كشف المورد - ${widget.supplier.name}'),
      content: SizedBox(
        width: 560,
        height: 480,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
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
                      if (picked != null) setState(() => _from = picked);
                    },
                    child: Text('من: ${_from.year}-${_from.month.toString().padLeft(2, '0')}-${_from.day.toString().padLeft(2, '0')}'),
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
                      if (picked != null) setState(() => _to = picked);
                    },
                    child: Text('إلى: ${_to.year}-${_to.month.toString().padLeft(2, '0')}-${_to.day.toString().padLeft(2, '0')}'),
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
                  ? const OperationalLoadingPanel(label: 'جارٍ تحميل كشف المورد...')
                  : _errorMessage != null
                      ? OperationalErrorPanel(message: _errorMessage!, onRetry: _load)
                      : _statement == null
                          ? const OperationalEmptyPanel(message: 'اختر الفترة لعرض كشف المورد.')
                          : ListView(
                              children: [
                                OperationalSectionCard(
                                  title: 'ملخص الرصيد',
                                  child: Column(
                                    crossAxisAlignment: CrossAxisAlignment.start,
                                    children: [
                                      Text('المورد: ${_value(const ['SupplierName', 'supplierName']) ?? widget.supplier.name}'),
                                      Text('العملة: ${yasinWorkshopCurrencyDisplay(_value(const ['Currency', 'currency'])?.toString())}'),
                                      Text('الرصيد المشتق: ${_value(const ['DerivedBalance', 'derivedBalance']) ?? '-'}'),
                                      Text('الرصيد المستحق: ${_value(const ['OutstandingBalance', 'outstandingBalance']) ?? '-'}'),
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
        if (_statement != null)
          FilledButton.icon(
            onPressed: _shareStatement,
            icon: const Icon(Icons.share_outlined),
            label: const Text('مشاركة كشف المورد'),
          ),
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('إغلاق'),
        ),
      ],
    );
  }
}
