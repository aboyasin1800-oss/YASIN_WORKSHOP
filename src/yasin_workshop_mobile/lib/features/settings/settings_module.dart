import 'package:flutter/material.dart';

import '../../core/auth/auth_session.dart';
import '../../core/operational_api_error.dart';
import '../../core/operational_ui.dart';
import 'settings_api_service.dart';

class SettingsModuleView extends StatefulWidget {
  const SettingsModuleView({
    super.key,
    required this.apiService,
    this.authController,
  });

  final SettingsApiService apiService;
  final AuthController? authController;

  @override
  State<SettingsModuleView> createState() => SettingsModuleViewState();
}

class SettingsModuleViewState extends State<SettingsModuleView> {
  final _confirmController = TextEditingController();
  final _geminiKeyController = TextEditingController();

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
  List<Map<String, dynamic>> _users = const [];
  bool _isLoadingUsers = false;
  bool _isSavingUser = false;
  String? _userActionMessage;
  bool _geminiConfigured = false;
  bool _isGeminiLoading = false;
  bool _isSavingGemini = false;
  bool _isTestingGemini = false;
  bool _isDeletingGemini = false;
  String? _geminiActionMessage;

  @override
  void initState() {
    super.initState();
    _load();
    if (widget.authController?.currentUser?.isOwner == true) {
      _loadUsers();
      _loadGeminiStatus();
    }
  }

  @override
  void dispose() {
    _confirmController.dispose();
    _geminiKeyController.dispose();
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

  Future<void> _loadUsers() async {
    setState(() {
      _isLoadingUsers = true;
      _userActionMessage = null;
    });

    try {
      final users = await widget.apiService.fetchUsers();
      if (!mounted) return;
      setState(() {
        _users = users;
        _isLoadingUsers = false;
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isLoadingUsers = false;
        _userActionMessage = error is OperationalApiException
            ? error.message
            : 'تعذر تحميل المستخدمين.';
      });
    }
  }

  Future<void> _loadGeminiStatus() async {
    setState(() {
      _isGeminiLoading = true;
      _geminiActionMessage = null;
    });

    try {
      final status = await widget.apiService.fetchGeminiStatus();
      if (!mounted) return;
      setState(() {
        _geminiConfigured =
            status['isConfigured'] == true || status['IsConfigured'] == true;
        _isGeminiLoading = false;
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isGeminiLoading = false;
        _geminiActionMessage = error is OperationalApiException
            ? error.message
            : 'تعذر تحميل حالة Gemini.';
      });
    }
  }

  Future<void> _saveGeminiKey() async {
    final apiKey = _geminiKeyController.text.trim();
    if (apiKey.isEmpty) {
      setState(() {
        _geminiActionMessage = 'أدخل مفتاح Gemini API.';
      });
      return;
    }

    setState(() {
      _isSavingGemini = true;
      _geminiActionMessage = null;
    });

    try {
      final status = await widget.apiService.saveGeminiKey(apiKey: apiKey);
      if (!mounted) return;
      setState(() {
        _geminiConfigured =
            status['isConfigured'] == true || status['IsConfigured'] == true;
        _geminiKeyController.clear();
        _isSavingGemini = false;
        _geminiActionMessage = 'تم حفظ مفتاح Gemini بشكل آمن.';
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isSavingGemini = false;
        _geminiActionMessage = error is OperationalApiException
            ? error.message
            : 'تعذر حفظ مفتاح Gemini.';
      });
    }
  }

  Future<void> _deleteGeminiKey() async {
    setState(() {
      _isDeletingGemini = true;
      _geminiActionMessage = null;
    });

    try {
      await widget.apiService.deleteGeminiKey();
      if (!mounted) return;
      setState(() {
        _geminiConfigured = false;
        _geminiKeyController.clear();
        _isDeletingGemini = false;
        _geminiActionMessage = 'تم حذف مفتاح Gemini.';
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isDeletingGemini = false;
        _geminiActionMessage = error is OperationalApiException
            ? error.message
            : 'تعذر حذف مفتاح Gemini.';
      });
    }
  }

  Future<void> _testGeminiConnection() async {
    setState(() {
      _isTestingGemini = true;
      _geminiActionMessage = null;
    });

    try {
      await widget.apiService.testGeminiConnection();
      if (!mounted) return;
      setState(() {
        _isTestingGemini = false;
        _geminiActionMessage = 'تم اختبار الاتصال بنجاح.';
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isTestingGemini = false;
        _geminiActionMessage = error is OperationalApiException
            ? error.message
            : 'تعذر اختبار اتصال Gemini.';
      });
    }
  }

  String _userValue(Map<String, dynamic> user, List<String> names) {
    for (final name in names) {
      final value = user[name];
      if (value != null) return value.toString();
    }
    return '-';
  }

  String _screenLabel(String key) {
    switch (key) {
      case 'customers':
        return 'العملاء';
      case 'employees':
        return 'الموظفون';
      case 'suppliers':
        return 'الموردون';
      case 'statements_messages':
        return 'الكشوف والرسائل';
      case 'revenue':
        return 'إيرادات المعمل';
      case 'settings':
        return 'الإعدادات';
      default:
        return key;
    }
  }

  Future<void> _showCreateUserDialog() async {
    final userNameController = TextEditingController();
    final displayNameController = TextEditingController();
    final passwordController = TextEditingController();

    await showDialog<void>(
      context: context,
      builder: (dialogContext) {
        return AlertDialog(
          title: const Text('إنشاء مستخدم'),
          content: SizedBox(
            width: 420,
            child: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  TextField(
                    controller: userNameController,
                    decoration: const InputDecoration(labelText: 'اسم المستخدم'),
                  ),
                  const SizedBox(height: 12),
                  TextField(
                    controller: displayNameController,
                    decoration: const InputDecoration(labelText: 'الاسم الظاهر'),
                  ),
                  const SizedBox(height: 12),
                  TextField(
                    controller: passwordController,
                    obscureText: true,
                    decoration: const InputDecoration(labelText: 'كلمة المرور'),
                  ),
                ],
              ),
            ),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.of(dialogContext).pop(),
              child: const Text('إلغاء'),
            ),
            FilledButton(
              onPressed: _isSavingUser
                  ? null
                  : () async {
                      final userName = userNameController.text.trim();
                      final displayName = displayNameController.text.trim();
                      final password = passwordController.text;
                      if (userName.isEmpty || password.length < 8) {
                        setState(() => _userActionMessage =
                            'اسم المستخدم مطلوب وكلمة المرور لا تقل عن 8 أحرف.');
                        Navigator.of(dialogContext).pop();
                        return;
                      }

                      setState(() {
                        _isSavingUser = true;
                        _userActionMessage = null;
                      });
                      try {
                        await widget.apiService.createUser(
                          userName: userName,
                          displayName:
                              displayName.isEmpty ? userName : displayName,
                          password: password,
                        );
                        if (!mounted) return;
                        await _loadUsers();
                        if (!dialogContext.mounted) return;
                        setState(() => _userActionMessage =
                            'تم إنشاء المستخدم بنجاح.');
                        Navigator.of(dialogContext).pop();
                      } catch (error) {
                        if (!mounted) return;
                        if (!dialogContext.mounted) return;
                        setState(() => _userActionMessage =
                            error is OperationalApiException
                                ? error.message
                                : 'تعذر إنشاء المستخدم.');
                        Navigator.of(dialogContext).pop();
                      } finally {
                        if (mounted) {
                          setState(() => _isSavingUser = false);
                        }
                      }
                    },
              child: const Text('إنشاء'),
            ),
          ],
        );
      },
    );

    userNameController.dispose();
    displayNameController.dispose();
    passwordController.dispose();
  }

  Future<void> _showUserPermissionsDialog(
      Map<String, dynamic> user) async {
    final userId = _userValue(user, const ['Id', 'id']);
    final userName = _userValue(user, const ['UserName', 'userName']);
    if (userId == '-' || userName == 'yasin') {
      return;
    }

    var isActive = user['IsActive'] == true || user['isActive'] == true;
    Set<String> screenKeys = <String>{};
    const customerPieceBatchesPermission = 'customer_piece_batches.create';
    const customerPaymentsPermission = 'customer_payments.create';
    const customerFinancialsReadPermission = 'customer_financials.read';
    try {
      screenKeys = (await widget.apiService.fetchUserScreens(userId: userId))
          .toSet();
    } catch (error) {
      if (!mounted) return;
      setState(() => _userActionMessage =
          error is OperationalApiException
              ? error.message
              : 'تعذر تحميل صلاحيات المستخدم.');
      return;
    }

    if (!mounted || !context.mounted) return;
    await showDialog<void>(
      context: context,
      builder: (dialogContext) {
        return StatefulBuilder(
          builder: (context, setDialogState) {
            return AlertDialog(
              title: Text(userName),
              content: SizedBox(
                width: 420,
                child: SingleChildScrollView(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      SwitchListTile(
                        contentPadding: EdgeInsets.zero,
                        value: isActive,
                        onChanged: (value) =>
                            setDialogState(() => isActive = value),
                        title: const Text('حساب نشط'),
                      ),
                      const Divider(),
                      for (final key in const <String>[
                        'customers',
                        'employees',
                        'suppliers',
                        'statements_messages',
                        'revenue',
                        'settings',
                      ]) ...[
                        CheckboxListTile(
                          contentPadding: EdgeInsets.zero,
                          value: screenKeys.contains(key),
                          onChanged: (value) {
                            setDialogState(() {
                              if (value == true) {
                                screenKeys.add(key);
                              } else {
                                screenKeys.remove(key);
                                if (key == 'customers') {
                                  screenKeys.remove(customerPieceBatchesPermission);
                                  screenKeys.remove(customerPaymentsPermission);
                                  screenKeys.remove(customerFinancialsReadPermission);
                                }
                              }
                            });
                          },
                          title: Text(_screenLabel(key)),
                        ),
                        if (key == 'customers' && screenKeys.contains('customers')) ...[
                          Padding(
                            padding: const EdgeInsetsDirectional.only(start: 24),
                            child: CheckboxListTile(
                              contentPadding: EdgeInsets.zero,
                              value: screenKeys.contains(customerPieceBatchesPermission),
                              onChanged: (value) {
                                setDialogState(() {
                                  if (value == true) {
                                    screenKeys.add(customerPieceBatchesPermission);
                                  } else {
                                    screenKeys.remove(customerPieceBatchesPermission);
                                  }
                                });
                              },
                              title: const Text('إضافة دفعة قطع'),
                            ),
                          ),
                          Padding(
                            padding: const EdgeInsetsDirectional.only(start: 24),
                            child: CheckboxListTile(
                              contentPadding: EdgeInsets.zero,
                              value: screenKeys.contains(customerPaymentsPermission),
                              onChanged: (value) {
                                setDialogState(() {
                                  if (value == true) {
                                    screenKeys.add(customerPaymentsPermission);
                                  } else {
                                    screenKeys.remove(customerPaymentsPermission);
                                  }
                                });
                              },
                              title: const Text('إضافة دفعة مالية'),
                            ),
                          ),
                          Padding(
                            padding: const EdgeInsetsDirectional.only(start: 24),
                            child: CheckboxListTile(
                              contentPadding: EdgeInsets.zero,
                              value: screenKeys.contains(customerFinancialsReadPermission),
                              onChanged: (value) {
                                setDialogState(() {
                                  if (value == true) {
                                    screenKeys.add(customerFinancialsReadPermission);
                                  } else {
                                    screenKeys.remove(customerFinancialsReadPermission);
                                  }
                                });
                              },
                              title: const Text('عرض مالية العميل وكشف الحساب'),
                            ),
                          ),
                        ],
                      ],
                    ],
                  ),
                ),
              ),
              actions: [
                TextButton(
                  onPressed: () => Navigator.of(dialogContext).pop(),
                  child: const Text('إلغاء'),
                ),
                FilledButton(
                  onPressed: _isSavingUser
                      ? null
                      : () async {
                          setState(() {
                            _isSavingUser = true;
                            _userActionMessage = null;
                          });
                          try {
                            await widget.apiService.toggleUserStatus(
                              userId: userId,
                              isActive: isActive,
                            );
                            await widget.apiService.saveUserScreens(
                              userId: userId,
                              screenKeys: screenKeys.toList(growable: false),
                            );
                            await _loadUsers();
                            if (!mounted) return;
                            if (!dialogContext.mounted) return;
                            setState(() => _userActionMessage =
                                'تم حفظ حالة المستخدم وصلاحيات الشاشات.');
                            Navigator.of(dialogContext).pop();
                          } catch (error) {
                            if (!mounted) return;
                            if (!dialogContext.mounted) return;
                            setState(() => _userActionMessage =
                                error is OperationalApiException
                                    ? error.message
                                    : 'تعذر حفظ صلاحيات المستخدم.');
                            Navigator.of(dialogContext).pop();
                          } finally {
                            if (mounted) {
                              setState(() => _isSavingUser = false);
                            }
                          }
                        },
                  child: const Text('حفظ'),
                ),
              ],
            );
          },
        );
      },
    );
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
            if (widget.authController?.currentUser?.isOwner == true) ...[
              const SizedBox(height: 12),
              OperationalSectionCard(
                title: 'إعدادات الذكاء الاصطناعي Gemini',
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Row(
                      children: [
                        Icon(
                          _geminiConfigured
                              ? Icons.check_circle_rounded
                              : Icons.error_outline_rounded,
                          color: _geminiConfigured
                              ? Colors.green
                              : Theme.of(context).colorScheme.error,
                        ),
                        const SizedBox(width: 8),
                        Text(
                          'الحالة: ${_geminiConfigured ? 'مهيأ' : 'غير مهيأ'}',
                          style: Theme.of(context).textTheme.titleSmall,
                        ),
                      ],
                    ),
                    const SizedBox(height: 12),
                    TextField(
                      controller: _geminiKeyController,
                      obscureText: true,
                      enableSuggestions: false,
                      autocorrect: false,
                      decoration: const InputDecoration(
                        labelText: 'مفتاح Gemini API',
                      ),
                    ),
                    const SizedBox(height: 12),
                    if (_isGeminiLoading)
                      const LinearProgressIndicator()
                    else
                      Wrap(
                        spacing: 8,
                        runSpacing: 8,
                        children: [
                          FilledButton.icon(
                            onPressed: _isSavingGemini
                                ? null
                                : _saveGeminiKey,
                            icon: const Icon(Icons.save_rounded),
                            label: Text(
                              _geminiConfigured
                                  ? 'استبدال المفتاح'
                                  : 'حفظ المفتاح',
                            ),
                          ),
                          if (_geminiConfigured)
                            OutlinedButton.icon(
                              onPressed: _isDeletingGemini
                                  ? null
                                  : _deleteGeminiKey,
                              icon: const Icon(Icons.delete_outline_rounded),
                              label: const Text('حذف المفتاح'),
                            ),
                          OutlinedButton.icon(
                            onPressed: _isTestingGemini
                                ? null
                                : _testGeminiConnection,
                            icon: _isTestingGemini
                                ? const SizedBox.square(
                                    dimension: 18,
                                    child: CircularProgressIndicator(
                                      strokeWidth: 2,
                                    ),
                                  )
                                : const Icon(Icons.cable_rounded),
                            label: const Text('اختبار الاتصال'),
                          ),
                        ],
                      ),
                    if (_geminiActionMessage != null)
                      Padding(
                        padding: const EdgeInsets.only(top: 8),
                        child: Text(_geminiActionMessage!),
                      ),
                  ],
                ),
              ),
              const SizedBox(height: 12),
              OperationalSectionCard(
                title: 'المستخدمون والصلاحيات',
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Align(
                      alignment: AlignmentDirectional.centerEnd,
                      child: OutlinedButton.icon(
                        onPressed:
                            _isSavingUser ? null : _showCreateUserDialog,
                        icon: const Icon(Icons.person_add_alt_rounded),
                        label: const Text('إنشاء مستخدم'),
                      ),
                    ),
                    if (_isLoadingUsers)
                      const Padding(
                        padding: EdgeInsets.symmetric(vertical: 12),
                        child: LinearProgressIndicator(),
                      ),
                    if (_userActionMessage != null)
                      Padding(
                        padding: const EdgeInsets.only(top: 8),
                        child: Text(_userActionMessage!),
                      ),
                    for (final user in _users)
                      Builder(builder: (context) {
                        final userName =
                            _userValue(user, const ['UserName', 'userName']);
                        final displayName =
                            _userValue(user, const ['DisplayName', 'displayName']);
                        final isActive =
                            user['IsActive'] == true || user['isActive'] == true;
                        final isOwner = userName.toLowerCase() == 'yasin';
                        return ListTile(
                          contentPadding: EdgeInsets.zero,
                          leading: Icon(
                            isOwner
                                ? Icons.admin_panel_settings_rounded
                                : isActive
                                    ? Icons.person_rounded
                                    : Icons.person_off_rounded,
                          ),
                          title: Text(displayName == '-' ? userName : displayName),
                          subtitle: Text(
                            isOwner
                                ? 'المدير الرئيسي - كامل الصلاحيات'
                                : '$userName - ${isActive ? 'نشط' : 'معطل'}',
                          ),
                          trailing: isOwner
                              ? const Icon(Icons.lock_rounded)
                              : const Icon(Icons.chevron_right_rounded),
                          onTap: isOwner
                              ? null
                              : () => _showUserPermissionsDialog(user),
                        );
                      }),
                  ],
                ),
              ),
            ],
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
