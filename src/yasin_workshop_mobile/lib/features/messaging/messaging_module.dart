import 'package:flutter/material.dart';

import '../../core/operational_api_error.dart';
import '../../core/operational_ui.dart';
import 'messaging_api_service.dart';

class MessagingModuleView extends StatefulWidget {
  const MessagingModuleView({
    super.key,
    required this.apiService,
  });

  final MessagingApiService apiService;

  @override
  State<MessagingModuleView> createState() => MessagingModuleViewState();
}

class MessagingModuleViewState extends State<MessagingModuleView> {
  bool _isLoading = true;
  bool _isProcessing = false;
  String? _errorMessage;
  List<Map<String, dynamic>> _pending = const [];
  List<Map<String, dynamic>> _templates = const [];

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });

    try {
      final pending = await widget.apiService.fetchPending();
      final templates = await widget.apiService.fetchTemplates();
      if (!mounted) return;
      setState(() {
        _pending = pending;
        _templates = templates;
        _isLoading = false;
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isLoading = false;
        _errorMessage = error is OperationalApiException
            ? error.message
            : 'تعذر تحميل مراقبة الرسائل.';
      });
    }
  }

  Future<void> _process() async {
    if (_isProcessing) return;
    setState(() => _isProcessing = true);
    try {
      final processed = await widget.apiService.processPending();
      if (!mounted) return;
      setState(() {
        _pending = processed;
        _isProcessing = false;
      });
    } catch (error) {
      if (!mounted) return;
      setState(() => _isProcessing = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            error is OperationalApiException
                ? error.message
                : 'تعذر معالجة طابور الرسائل.',
          ),
        ),
      );
    }
  }

  Future<void> _openTemplateEditor(Map<String, dynamic>? template) async {
    final saved = await showDialog<bool>(
      context: context,
      barrierDismissible: false,
      builder: (_) => _TemplateEditorDialog(
        apiService: widget.apiService,
        template: template,
      ),
    );
    if (saved == true) await _load();
  }

  Future<void> _retry(String messageId) async {
    try {
      final result = await widget.apiService.retry(messageId);
      if (!mounted) return;
      final status = (result['Status'] ?? result['status'] ?? '-').toString();
      await _load();
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('حالة الرسالة بعد الإعادة: ${_arabicStatus(status)}')),
      );
    } catch (error) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            error is OperationalApiException
                ? error.message
                : 'تعذر جدولة إعادة المحاولة.',
          ),
        ),
      );
    }
  }

  String _value(Map<String, dynamic> item, List<String> names) {
    for (final name in names) {
      if (item[name] != null) return item[name].toString();
    }
    return '-';
  }

  String _arabicStatus(String status) {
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

  @override
  Widget build(BuildContext context) {
    if (_isLoading) {
      return const OperationalLoadingPanel(label: 'جارٍ تحميل الرسائل...');
    }
    if (_errorMessage != null) {
      return OperationalErrorPanel(message: _errorMessage!, onRetry: _load);
    }

    return DefaultTabController(
      length: 2,
      child: SafeArea(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            const TabBar(
              tabs: [
                Tab(text: 'Outbox'),
                Tab(text: 'القوالب'),
              ],
            ),
            Expanded(
              child: TabBarView(
                children: [
                  Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        FilledButton.icon(
                          onPressed: _isProcessing ? null : _process,
                          icon: const Icon(Icons.play_arrow_rounded),
                          label: Text(
                            _isProcessing
                                ? 'جارٍ المعالجة...'
                                : 'معالجة الرسائل المستحقة',
                          ),
                        ),
                        const SizedBox(height: 12),
                        Expanded(
                          child: _pending.isEmpty
                              ? const OperationalEmptyPanel(
                                  message: 'لا توجد رسائل معلقة في Outbox.',
                                )
                              : ListView.separated(
                                  itemCount: _pending.length,
                                  separatorBuilder: (_, _) =>
                                      const SizedBox(height: 8),
                                  itemBuilder: (context, index) {
                                    final item = _pending[index];
                                    final id = _value(item, const ['Id', 'id']);
                                    final status = _value(
                                      item,
                                      const ['Status', 'status'],
                                    );
                                    final attempts = _value(
                                      item,
                                      const ['AttemptCount', 'attemptCount'],
                                    );
                                    final failure = _value(
                                      item,
                                      const ['FailureMessage', 'failureMessage'],
                                    );
                                    return Card(
                                      child: ListTile(
                                        title: Text(
                                          _value(
                                            item,
                                            const ['TemplateCode', 'templateCode'],
                                          ),
                                        ),
                                        subtitle: Column(
                                          crossAxisAlignment:
                                              CrossAxisAlignment.start,
                                          children: [
                                            Text('المستلم: ${_value(item, const ['RecipientType', 'recipientType'])}'),
                                            Text('المحاولات: $attempts'),
                                            if (failure != '-')
                                              Text('تفاصيل الفشل: $failure'),
                                          ],
                                        ),
                                        trailing: Row(
                                          mainAxisSize: MainAxisSize.min,
                                          children: [
                                            OperationalStatusChip(
                                              label: _arabicStatus(status),
                                            ),
                                            if (status.toLowerCase() == 'failed')
                                              IconButton(
                                                tooltip: 'إعادة المحاولة',
                                                onPressed: id == '-' ? null : () => _retry(id),
                                                icon: const Icon(Icons.refresh_rounded),
                                              ),
                                          ],
                                        ),
                                      ),
                                    );
                                  },
                                ),
                        ),
                      ],
                    ),
                  ),
                  Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Align(
                          alignment: AlignmentDirectional.centerStart,
                          child: FilledButton.icon(
                            onPressed: () => _openTemplateEditor(null),
                            icon: const Icon(Icons.add_rounded),
                            label: const Text('إضافة قالب'),
                          ),
                        ),
                        const SizedBox(height: 12),
                        Expanded(
                          child: _templates.isEmpty
                              ? const OperationalEmptyPanel(
                                  message: 'لا توجد قوالب رسائل متاحة.',
                                )
                              : ListView.separated(
                                  itemCount: _templates.length,
                                  separatorBuilder: (_, _) =>
                                      const SizedBox(height: 8),
                                  itemBuilder: (context, index) {
                                    final item = _templates[index];
                                    final active = item['IsActive'] == true ||
                                        item['isActive'] == true;
                                    final id = _value(item, const ['Id', 'id']);
                                    return Card(
                                      child: ListTile(
                                        onTap: id == '-'
                                            ? null
                                            : () => _openTemplateEditor(item),
                                        title: Text(
                                          _value(item, const ['TemplateName', 'templateName']),
                                        ),
                                        subtitle: Column(
                                          crossAxisAlignment:
                                              CrossAxisAlignment.start,
                                          children: [
                                            Text('الكود: ${_value(item, const ['TemplateCode', 'templateCode'])}'),
                                            Text('القناة: ${_value(item, const ['Channel', 'channel'])}'),
                                          ],
                                        ),
                                        trailing: Wrap(
                                          spacing: 8,
                                          children: [
                                            OperationalStatusChip(
                                              label: active ? 'نشط' : 'غير نشط',
                                            ),
                                            const Icon(Icons.edit_outlined),
                                          ],
                                        ),
                                      ),
                                    );
                                  },
                                ),
                        ),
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

class _TemplateEditorDialog extends StatefulWidget {
  const _TemplateEditorDialog({
    required this.apiService,
    this.template,
  });

  final MessagingApiService apiService;
  final Map<String, dynamic>? template;

  @override
  State<_TemplateEditorDialog> createState() => _TemplateEditorDialogState();
}

class _TemplateEditorDialogState extends State<_TemplateEditorDialog> {
  static const _variables = <String>[
    'recipientName',
    'customerName',
    'employeeName',
    'supplierName',
    'year',
    'month',
    'statementPeriod',
    'currency',
    'outstandingBalance',
    'derivedBalance',
    'invoiceNumber',
    'paymentAmount',
    'settlementAmount',
    'debtAmount',
  ];

  final _formKey = GlobalKey<FormState>();
  final _codeController = TextEditingController();
  final _nameController = TextEditingController();
  final _subjectController = TextEditingController();
  final _bodyController = TextEditingController();
  bool _isActive = true;
  bool _isSaving = false;
  bool _dirty = false;
  String? _errorMessage;

  bool get _isCreate => widget.template == null;

  @override
  void initState() {
    super.initState();
    final template = widget.template;
    if (template != null) {
      _codeController.text = _value(template, const ['TemplateCode', 'templateCode']);
      _nameController.text = _value(template, const ['TemplateName', 'templateName']);
      _subjectController.text = _value(template, const ['Subject', 'subject']);
      _bodyController.text = _value(template, const ['BodyTemplate', 'bodyTemplate']);
      _isActive = template['IsActive'] == true || template['isActive'] == true;
    }
  }

  @override
  void dispose() {
    _codeController.dispose();
    _nameController.dispose();
    _subjectController.dispose();
    _bodyController.dispose();
    super.dispose();
  }

  String _value(Map<String, dynamic> item, List<String> names) {
    for (final name in names) {
      if (item[name] != null) return item[name].toString();
    }
    return '';
  }

  void _markDirty([String? _]) {
    if (!_dirty) setState(() => _dirty = true);
  }

  String get _preview {
    var text = _bodyController.text;
    const examples = <String, String>{
      'recipientName': 'اسم المستلم',
      'customerName': 'عميل المعمل',
      'employeeName': 'الموظف',
      'supplierName': 'المورد',
      'year': '2026',
      'month': '12',
      'statementPeriod': 'ديسمبر 2026',
      'currency': 'ر.س',
      'outstandingBalance': '1,250',
      'derivedBalance': '1,250',
      'invoiceNumber': 'INV-001',
      'paymentAmount': '500',
      'settlementAmount': '300',
      'debtAmount': '200',
    };
    examples.forEach((key, value) {
      text = text.replaceAll('{{$key}}', value);
    });
    return text.isEmpty ? 'المعاينة ستظهر عند إدخال محتوى القالب.' : text;
  }

  Future<bool> _confirmClose() async {
    if (!_dirty || _isSaving) return true;
    final discard = await showDialog<bool>(
      context: context,
      barrierDismissible: false,
      builder: (_) => AlertDialog(
        title: const Text('تجاهل تغييرات القالب؟'),
        content: const Text('توجد تغييرات غير محفوظة.'),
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
    if (await _confirmClose() && mounted) Navigator.of(context).pop(false);
  }

  Future<void> _submit() async {
    if (_isSaving || !(_formKey.currentState?.validate() ?? false)) return;
    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });

    try {
      final subject = _subjectController.text.trim();
      if (_isCreate) {
        await widget.apiService.createTemplate(
          templateCode: _codeController.text.trim(),
          templateName: _nameController.text.trim(),
          subject: subject.isEmpty ? null : subject,
          bodyTemplate: _bodyController.text.trim(),
          isActive: _isActive,
        );
      } else {
        final id = _value(widget.template!, const ['Id', 'id']);
        await widget.apiService.updateTemplate(
          templateId: id,
          templateName: _nameController.text.trim(),
          subject: subject.isEmpty ? null : subject,
          bodyTemplate: _bodyController.text.trim(),
          isActive: _isActive,
        );
      }
      if (!mounted) return;
      Navigator.of(context).pop(true);
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isSaving = false;
        _errorMessage = error is OperationalApiException
            ? error.message
            : 'تعذر حفظ قالب الرسالة.';
      });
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
      child: AlertDialog(
        insetPadding: EdgeInsets.symmetric(
          horizontal: narrow ? 8 : 24,
          vertical: narrow ? 8 : 24,
        ),
        title: Text(_isCreate ? 'إضافة قالب رسالة' : 'تعديل قالب الرسالة'),
        content: SizedBox(
          width: narrow ? size.width - 16 : 720,
          height: narrow ? size.height - 32 : 620,
          child: Form(
            key: _formKey,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                if (_errorMessage != null)
                  Text(
                    _errorMessage!,
                    style: TextStyle(color: Theme.of(context).colorScheme.error),
                  ),
                Expanded(
                  child: SingleChildScrollView(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        TextFormField(
                          controller: _nameController,
                          enabled: !_isSaving,
                          onChanged: _markDirty,
                          decoration: const InputDecoration(labelText: 'الاسم العربي للقالب'),
                          validator: (value) => value == null || value.trim().isEmpty
                              ? 'اسم القالب مطلوب'
                              : null,
                        ),
                        const SizedBox(height: 12),
                        TextFormField(
                          controller: _codeController,
                          enabled: !_isSaving && _isCreate,
                          onChanged: _markDirty,
                          decoration: const InputDecoration(
                            labelText: 'الكود التقني للقالب',
                            helperText: 'مثال: customer_statement',
                          ),
                          validator: (value) => _isCreate &&
                                  (value == null || value.trim().isEmpty)
                              ? 'الكود التقني مطلوب'
                              : null,
                        ),
                        const SizedBox(height: 12),
                        TextFormField(
                          controller: _subjectController,
                          enabled: !_isSaving,
                          onChanged: _markDirty,
                          decoration: const InputDecoration(labelText: 'الموضوع الاختياري'),
                        ),
                        const SizedBox(height: 12),
                        TextFormField(
                          controller: _bodyController,
                          enabled: !_isSaving,
                          onChanged: (_) {
                            _markDirty();
                            setState(() {});
                          },
                          decoration: const InputDecoration(labelText: 'محتوى القالب'),
                          minLines: 5,
                          maxLines: 8,
                          validator: (value) => value == null || value.trim().isEmpty
                              ? 'محتوى القالب مطلوب'
                              : null,
                        ),
                        const SizedBox(height: 12),
                        const Text('المتغيرات المتاحة'),
                        const SizedBox(height: 8),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: _variables
                              .map((variable) => Chip(label: Text('{{$variable}}')))
                              .toList(growable: false),
                        ),
                        const SizedBox(height: 12),
                        Card(
                          child: Padding(
                            padding: const EdgeInsets.all(12),
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(
                                  'معاينة القالب',
                                  style: Theme.of(context).textTheme.titleSmall,
                                ),
                                const SizedBox(height: 8),
                                Text(_preview),
                              ],
                            ),
                          ),
                        ),
                        const SizedBox(height: 12),
                        SwitchListTile(
                          value: _isActive,
                          onChanged: _isSaving
                              ? null
                              : (value) {
                                  setState(() {
                                    _isActive = value;
                                    _dirty = true;
                                  });
                                },
                          title: const Text('تفعيل القالب'),
                          subtitle: Text(_isActive ? 'القالب متاح للاستخدام' : 'القالب معطّل'),
                        ),
                        const SizedBox(height: 8),
                        const Text('القناة المعتمدة: واتساب'),
                      ],
                    ),
                  ),
                ),
              ],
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
            child: Text(_isSaving ? 'جارٍ الحفظ...' : 'حفظ القالب'),
          ),
        ],
      ),
    );
  }
}
