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
  final Map<String, String> _settingEditorValues = {};

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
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
        _settingEditorValues
          ..clear()
          ..addEntries(settings.map((item) {
            final key = _value(item, const ['Key', 'key']);
            final value = _value(item, const ['Value', 'value']);
            return MapEntry(key, value == '-' ? '' : value);
          }));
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

  bool _isSecretKey(String key) {
    final lower = key.toLowerCase();
    return lower.contains('secret') ||
        lower.contains('password') ||
        lower.contains('token') ||
        lower.contains('credential') ||
        lower.contains('api_key') ||
        lower.contains('apikey');
  }

  String _friendlySettingLabel(String key) {
    final lower = key.toLowerCase();
    if (lower.contains('company') && lower.contains('name')) {
      return 'اسم المنشأة';
    }
    if (lower.contains('governance') || lower.contains('proof')) {
      return 'إثبات الحوكمة الداخلي';
    }
    if (lower.contains('message') || lower.contains('template')) {
      return 'إعداد الرسائل';
    }
    if (lower.contains('whatsapp')) return 'إعداد واتساب';
    if (lower.contains('timezone') || lower.contains('time')) {
      return 'المنطقة الزمنية';
    }
    if (lower.contains('currency')) return 'عملة النظام';
    if (lower.contains('language') || lower.contains('locale')) {
      return 'لغة النظام';
    }
    return key;
  }

  String _settingDescription(String key) {
    final lower = key.toLowerCase();
    if (lower.contains('company') && lower.contains('name')) {
      return 'الاسم الذي يظهر للمستخدم والرسائل والسجلات.';
    }
    if (lower.contains('governance') || lower.contains('proof')) {
      return 'إثبات تشغيلي داخلي غير مخصص للتعديل التشغيلي.';
    }
    if (lower.contains('message') || lower.contains('template') ||
        lower.contains('whatsapp')) {
      return 'إعداد مرتبط بتكوين الرسائل المعتمد.';
    }
    if (lower.contains('timezone') || lower.contains('time')) {
      return 'تحديد التوقيت المستخدم في عرض البيانات.';
    }
    if (lower.contains('currency')) return 'العملة المعتمدة للنظام.';
    return 'إعداد تشغيلي موجود فعليًا في محرك الإعدادات.';
  }

  String _settingGroup(String key) {
    final lower = key.toLowerCase();
    if (lower.contains('company') || lower.contains('organization') ||
        lower.contains('establishment')) {
      return 'facility';
    }
    if (lower.contains('message') || lower.contains('template') ||
        lower.contains('whatsapp') || lower.contains('sms')) {
      return 'messages';
    }
    return 'system';
  }

  Future<void> _saveSettingItem(String key, String valueType) async {
    if (_isSaving) return;
    final value = (_settingEditorValues[key] ?? '').trim();
    if (value.isEmpty) {
      setState(() => _actionMessage = 'القيمة مطلوبة لهذا الإعداد.');
      return;
    }

    setState(() {
      _isSaving = true;
      _actionMessage = null;
    });
    try {
      await widget.apiService.saveSetting(
        key: key,
        value: value,
        valueType: valueType,
      );
      await _load();
      if (!mounted) return;
      setState(() => _actionMessage = 'تم حفظ الإعداد التشغيلي.');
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

  Widget _settingsGroupCard({
    required String title,
    required String group,
  }) {
    final visible = _settings.where((item) {
      final key = _value(item, const ['Key', 'key']);
      if (_isSecretKey(key)) return false;
      if (_settingGroup(key) != group) return false;
      final lower = key.toLowerCase();
      if (lower.contains('governance') || lower.contains('proof')) {
        return _isDevelopment;
      }
      return true;
    }).toList(growable: false);

    if (visible.isEmpty) {
      return OperationalSectionCard(
        title: title,
        child: const Text('لا توجد إعدادات معتمدة لهذه المجموعة حاليًا.'),
      );
    }

    return OperationalSectionCard(
      title: title,
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: visible.map((item) {
          final key = _value(item, const ['Key', 'key']);
          final valueType = _value(item, const ['ValueType', 'valueType']).toLowerCase();
          final effectiveType = valueType == '-' ? 'string' : valueType;
          final value = _settingEditorValues[key] ?? '';
          final boolValue = value.toLowerCase() == 'true' || value == '1';

          if (effectiveType == 'bool' || effectiveType == 'boolean') {
            return SwitchListTile(
              contentPadding: EdgeInsets.zero,
              value: boolValue,
              onChanged: _isSaving
                  ? null
                  : (newValue) {
                      setState(() {
                        _settingEditorValues[key] = newValue ? 'true' : 'false';
                      });
                      _saveSettingItem(key, 'bool');
                    },
              title: Text(_friendlySettingLabel(key)),
              subtitle: Text(_settingDescription(key)),
            );
          }

          return Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Text(
                _friendlySettingLabel(key),
                style: Theme.of(context).textTheme.titleSmall,
              ),
              const SizedBox(height: 4),
              Text(_settingDescription(key)),
              const SizedBox(height: 8),
              TextFormField(
                initialValue: value,
                enabled: !_isSaving,
                keyboardType: effectiveType == 'number' ||
                        effectiveType == 'int' ||
                        effectiveType == 'decimal'
                    ? const TextInputType.numberWithOptions(decimal: true)
                    : TextInputType.text,
                decoration: InputDecoration(
                  labelText: _friendlySettingLabel(key),
                  helperText: _isDevelopment ? 'المفتاح التشخيصي: $key' : null,
                ),
                onChanged: (newValue) => _settingEditorValues[key] = newValue,
              ),
              const SizedBox(height: 8),
              Align(
                alignment: AlignmentDirectional.centerEnd,
                child: OutlinedButton.icon(
                  onPressed: _isSaving
                      ? null
                      : () => _saveSettingItem(key, effectiveType),
                  icon: const Icon(Icons.save_outlined),
                  label: const Text('حفظ'),
                ),
              ),
              const Divider(height: 24),
            ],
          );
        }).toList(growable: false),
      ),
    );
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
            _settingsGroupCard(title: 'بيانات المنشأة', group: 'facility'),
            const SizedBox(height: 12),
            _settingsGroupCard(title: 'إعدادات الرسائل', group: 'messages'),
            const SizedBox(height: 12),
            _settingsGroupCard(title: 'إعدادات النظام', group: 'system'),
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
