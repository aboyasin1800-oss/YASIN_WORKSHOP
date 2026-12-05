import 'package:flutter/material.dart';

import '../../core/operational_api_error.dart';
import '../../core/operational_ui.dart';
import 'settings_api_service.dart';

class SettingsModuleView extends StatefulWidget {
  const SettingsModuleView({
    super.key,
    required this.apiService,
  });

  final SettingsApiService apiService;

  @override
  State<SettingsModuleView> createState() => SettingsModuleViewState();
}

class SettingsModuleViewState extends State<SettingsModuleView> {
  final _keyController = TextEditingController();
  final _valueController = TextEditingController();
  final _confirmController = TextEditingController();

  bool _isLoading = true;
  bool _isSaving = false;
  bool _isPreviewing = false;
  bool _isExecuting = false;
  bool _confirmedReset = false;
  String? _errorMessage;
  String? _actionMessage;
  Map<String, dynamic>? _status;
  List<Map<String, dynamic>> _settings = const [];
  Map<String, dynamic>? _resetPreview;

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    _keyController.dispose();
    _valueController.dispose();
    _confirmController.dispose();
    super.dispose();
  }

  bool get _isDevelopment {
    final status = _status;
    if (status == null) return false;
    final environment = (status['Environment'] ?? status['environment'] ?? '')
        .toString()
        .toLowerCase();
    return environment == 'development';
  }

  Future<void> _load() async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });

    try {
      final status = await widget.apiService.fetchStatus();
      final settings = await widget.apiService.fetchSettings();
      if (!mounted) return;
      setState(() {
        _status = status;
        _settings = settings;
        _isLoading = false;
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isLoading = false;
        _errorMessage = error is OperationalApiException
            ? error.message
            : 'تعذر تحميل الإعدادات.';
      });
    }
  }

  Future<void> _saveSetting() async {
    final key = _keyController.text.trim();
    final value = _valueController.text.trim();
    if (key.isEmpty || value.isEmpty) {
      setState(() => _actionMessage = 'المفتاح والقيمة مطلوبان.');
      return;
    }
    if (_isSaving) return;

    setState(() {
      _isSaving = true;
      _actionMessage = null;
    });

    try {
      await widget.apiService.saveSetting(key: key, value: value);
      _keyController.clear();
      _valueController.clear();
      await _load();
      if (!mounted) return;
      setState(() => _actionMessage = 'تم حفظ الإعداد.');
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _actionMessage = error is OperationalApiException
            ? error.message
            : 'تعذر حفظ الإعداد.';
      });
    } finally {
      if (mounted) setState(() => _isSaving = false);
    }
  }

  Future<void> _previewReset() async {
    if (!_isDevelopment) {
      setState(() => _actionMessage = 'أداة التصفير متاحة في Development فقط.');
      return;
    }

    setState(() {
      _isPreviewing = true;
      _actionMessage = null;
      _resetPreview = null;
      _confirmedReset = false;
      _confirmController.clear();
    });

    try {
      final preview = await widget.apiService.resetPreview();
      if (!mounted) return;
      setState(() {
        _resetPreview = preview;
        _isPreviewing = false;
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isPreviewing = false;
        _actionMessage = error is OperationalApiException
            ? error.message
            : 'تعذر عرض معاينة التصفير.';
      });
    }
  }

  Future<void> _executeReset() async {
    if (!_isDevelopment || _resetPreview == null) return;

    final token = (_resetPreview!['ConfirmationToken'] ??
            _resetPreview!['confirmationToken'])
        ?.toString();
    final databaseName = (_resetPreview!['DatabaseName'] ??
            _resetPreview!['databaseName'])
        ?.toString();

    if (!_confirmedReset || token == null || token.isEmpty) {
      setState(() => _actionMessage = 'يتطلب التنفيذ تأكيدًا ورمز معاينة صالحًا.');
      return;
    }
    if (_confirmController.text.trim() != databaseName) {
      setState(() => _actionMessage = 'اكتب اسم قاعدة التطوير مطابقًا للمعاينة للتأكيد.');
      return;
    }

    setState(() {
      _isExecuting = true;
      _actionMessage = null;
    });

    try {
      final result = await widget.apiService.resetExecute(
        confirmationToken: token,
      );
      if (!mounted) return;
      setState(() {
        _resetPreview = null;
        _confirmedReset = false;
        _confirmController.clear();
        _actionMessage =
            'تمت إعادة التصفير. الصفوف المحذوفة: ${result['DeletedRows'] ?? result['deletedRows'] ?? 0}';
      });
      await _load();
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _actionMessage = error is OperationalApiException
            ? error.message
            : 'تعذر تنفيذ إعادة التصفير.';
      });
    } finally {
      if (mounted) setState(() => _isExecuting = false);
    }
  }

  String _value(Map<String, dynamic> item, List<String> names) {
    for (final name in names) {
      if (item[name] != null) return item[name].toString();
    }
    return '-';
  }

  @override
  Widget build(BuildContext context) {
    if (_isLoading) {
      return const OperationalLoadingPanel(label: 'جارٍ تحميل الإعدادات...');
    }
    if (_errorMessage != null) {
      return OperationalErrorPanel(message: _errorMessage!, onRetry: _load);
    }

    final environment = _status == null
        ? '-'
        : _value(_status!, const ['Environment', 'environment']);

    return SafeArea(
      child: Padding(
        padding: const EdgeInsets.all(16),
        child: ListView(
          children: [
            OperationalSectionCard(
              title: 'بيئة التشغيل',
              child: Text('البيئة: $environment'),
            ),
            const SizedBox(height: 12),
            OperationalSectionCard(
              title: 'الإعدادات',
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  TextFormField(
                    controller: _keyController,
                    enabled: !_isSaving,
                    decoration: const InputDecoration(labelText: 'مفتاح الإعداد'),
                  ),
                  const SizedBox(height: 12),
                  TextFormField(
                    controller: _valueController,
                    enabled: !_isSaving,
                    decoration: const InputDecoration(labelText: 'القيمة'),
                  ),
                  const SizedBox(height: 12),
                  FilledButton.icon(
                    onPressed: _isSaving ? null : _saveSetting,
                    icon: const Icon(Icons.save_rounded),
                    label: Text(_isSaving ? 'جارٍ الحفظ...' : 'حفظ الإعداد'),
                  ),
                  if (_actionMessage != null) ...[
                    const SizedBox(height: 12),
                    Text(
                      _actionMessage!,
                      style: TextStyle(
                        color: _actionMessage!.contains('تم')
                            ? Colors.green
                            : Theme.of(context).colorScheme.error,
                      ),
                    ),
                  ],
                  const SizedBox(height: 12),
                  if (_settings.isEmpty)
                    const OperationalEmptyPanel(message: 'لا توجد إعدادات محفوظة.')
                  else
                    ..._settings.map(
                      (item) => ListTile(
                        contentPadding: EdgeInsets.zero,
                        title: Text(_value(item, const ['Key', 'key'])),
                        subtitle: Text(_value(item, const ['ValueType', 'valueType'])),
                        trailing: Text(_value(item, const ['Value', 'value'])),
                      ),
                    ),
                ],
              ),
            ),
            if (_isDevelopment) ...[
              const SizedBox(height: 12),
              OperationalSectionCard(
                title: 'أدوات التطوير',
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    OutlinedButton.icon(
                      onPressed: _isPreviewing ? null : _previewReset,
                      icon: const Icon(Icons.preview_rounded),
                      label: Text(
                        _isPreviewing
                            ? 'جارٍ المعاينة...'
                            : 'معاينة تصفير بيانات التشغيل',
                      ),
                    ),
                    if (_resetPreview != null) ...[
                      const SizedBox(height: 12),
                      Container(
                        padding: const EdgeInsets.all(12),
                        decoration: BoxDecoration(
                          color: Theme.of(context).colorScheme.errorContainer,
                          borderRadius: BorderRadius.circular(8),
                        ),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              'تحذير شديد: سيحذف التصفير بيانات التشغيل ولا يعيد RBAC bootstrap.',
                              style: TextStyle(
                                color: Theme.of(context)
                                    .colorScheme
                                    .onErrorContainer,
                                fontWeight: FontWeight.bold,
                              ),
                            ),
                            const SizedBox(height: 8),
                            Text('قاعدة البيانات: ${_value(_resetPreview!, const ['DatabaseName', 'databaseName'])}'),
                            Text('إجمالي قابل للتصفير: ${_value(_resetPreview!, const ['TotalResettableRows', 'totalResettableRows'])}'),
                            Text('إجمالي محمي: ${_value(_resetPreview!, const ['TotalProtectedRows', 'totalProtectedRows'])}'),
                          ],
                        ),
                      ),
                      const SizedBox(height: 12),
                      CheckboxListTile(
                        value: _confirmedReset,
                        onChanged: (value) => setState(
                          () => _confirmedReset = value ?? false,
                        ),
                        controlAffinity: ListTileControlAffinity.leading,
                        title: const Text('أفهم أن العملية تحذف بيانات التشغيل في قاعدة التطوير فقط.'),
                      ),
                      TextField(
                        controller: _confirmController,
                        enabled: !_isExecuting,
                        decoration: const InputDecoration(
                          labelText: 'اكتب اسم قاعدة التطوير للتأكيد',
                        ),
                      ),
                      const SizedBox(height: 12),
                      FilledButton.icon(
                        onPressed: _isExecuting ? null : _executeReset,
                        icon: const Icon(Icons.delete_forever_rounded),
                        label: Text(
                          _isExecuting
                              ? 'جارٍ التصفير...'
                              : 'تنفيذ التصفير في Development',
                        ),
                      ),
                    ],
                  ],
                ),
              ),
            ],
          ],
        ),
      ),
    );
  }
}
