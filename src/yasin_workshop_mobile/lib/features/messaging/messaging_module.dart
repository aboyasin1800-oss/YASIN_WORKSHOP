import 'dart:async';

import 'package:flutter/material.dart';
import 'package:qr_flutter/qr_flutter.dart';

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
  bool _isGatewayProcessing = false;
  String? _errorMessage;
  String? _gatewayError;
  List<Map<String, dynamic>> _history = const [];
  Map<String, dynamic>? _historySummary;
  List<Map<String, dynamic>> _templates = const [];
  Map<String, dynamic>? _gatewayStatus;
  Map<String, dynamic>? _linkMaterial;

  @override
  void initState() {
    super.initState();
    unawaited(_refreshAll());
  }

  Future<void> _load() async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });

    try {
      final history = await widget.apiService.fetchHistory();
      final historySummary = await widget.apiService.fetchHistorySummary();
      final templates = await widget.apiService.fetchTemplates();
      if (!mounted) return;
      setState(() {
        _history = history;
        _historySummary = historySummary;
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

  Future<void> _loadGatewayStatus() async {
    try {
      final status = await widget.apiService.fetchGatewayStatus();
      if (!mounted) return;
      setState(() {
        _gatewayStatus = status;
        _gatewayError = null;
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _gatewayError = error is OperationalApiException
            ? error.message
            : 'تعذر تحميل حالة قناة واتساب المحلية.';
      });
    }
  }

  Future<void> _refreshAll() async {
    await Future.wait([_load(), _loadGatewayStatus()]);
  }

  Future<void> _gatewayAction(String action) async {
    if (_isGatewayProcessing) return;

    if (action == 'replace') {
      final confirmed = await showDialog<bool>(
        context: context,
        barrierDismissible: false,
        builder: (_) => AlertDialog(
          title: const Text('استبدال حساب واتساب؟'),
          content: const Text(
            'سيتم تسجيل خروج الحساب الحالي وربط حساب جديد. لن يتم إرسال أي رسالة حقيقية من هذه الشاشة.',
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.of(context).pop(false),
              child: const Text('إلغاء'),
            ),
            FilledButton(
              onPressed: () => Navigator.of(context).pop(true),
              child: const Text('استبدال الحساب'),
            ),
          ],
        ),
      );
      if (confirmed != true) return;
    }

    if (action == 'link') {
      try {
        final currentStatus = await widget.apiService.fetchGatewayStatus();
        final currentState = _value(currentStatus, const ['State', 'state']);
        if (currentState == 'Linking') {
          setState(() {
            _gatewayStatus = currentStatus;
            _isGatewayProcessing = true;
            _gatewayError = null;
          });
          await _waitForQrAndShow();
          if (!mounted) return;
          setState(() => _isGatewayProcessing = false);
          await _loadGatewayStatus();
          return;
        }
        if (currentState == 'Connected') {
          setState(() {
            _gatewayStatus = currentStatus;
            _isGatewayProcessing = false;
          });
          return;
        }
      } catch (_) {
      }
    }

    setState(() {
      _isGatewayProcessing = true;
      _gatewayError = null;
    });

    try {
      final status = await widget.apiService.gatewaySessionAction(action);
      if (!mounted) return;
      setState(() {
        _gatewayStatus = status;
        _isGatewayProcessing = false;
      });

      if (action == 'link' || action == 'replace') {
        await _waitForQrAndShow();
      }

      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('تم تنفيذ إجراء قناة واتساب المحلية.')),
      );
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isGatewayProcessing = false;
        _gatewayError = error is OperationalApiException
            ? error.message
            : 'تعذر تنفيذ إجراء قناة واتساب المحلية.';
      });
    }
  }

  Future<void> _waitForQrAndShow() async {
    final deadline = DateTime.now().add(const Duration(seconds: 180));

    while (DateTime.now().isBefore(deadline) && mounted) {
      try {
        final status = await widget.apiService.fetchGatewayStatus();
        final state = _value(status, const ['State', 'state']);
        if (state != 'Linking') {
          if (!mounted) return;
          setState(() => _gatewayStatus = status);
          return;
        }

        final material = await widget.apiService.fetchLinkMaterial();
        final kind = (material['kind'] ?? material['Kind'] ?? '').toString();
        final qr = (material['qr'] ?? '').toString();
        final expiresRaw = (material['expiresAt'] ?? material['ExpiresAt'] ?? '').toString();
        final expiresAt = DateTime.tryParse(expiresRaw);

        if (kind == 'qr' && qr.isNotEmpty &&
            (expiresAt == null || expiresAt.isAfter(DateTime.now()))) {
          if (!mounted) return;
          setState(() => _linkMaterial = material);
          await _showQrMaterial(material);
          await _loadGatewayStatus();
          return;
        }
      } catch (_) {
        // Keep the bounded QR polling loop; the user can retry from the channel panel.
      }

      await Future<void>.delayed(const Duration(seconds: 1));
    }

    if (!mounted) return;
    setState(() {
      _gatewayError = 'تعذر ظهور رمز الربط حاليًا. تأكد من جاهزية القناة وحاول مرة أخرى.';
    });
  }

  Future<void> _showQrMaterial(Map<String, dynamic> material) async {
    final kind = (material['kind'] ?? material['Kind'] ?? '').toString();
    if (kind != 'qr') return;
    final qr = (material['qr'] ?? '').toString();
    if (qr.isEmpty) return;

    final expiresRaw = (material['expiresAt'] ?? material['ExpiresAt'] ?? '').toString();
    final expiresAt = DateTime.tryParse(expiresRaw);
    if (expiresAt != null && !expiresAt.isAfter(DateTime.now())) return;

    Timer? statusTimer;
    Timer? expiryTimer;

    statusTimer = Timer.periodic(const Duration(seconds: 1), (_) async {
      if (!mounted) {
        statusTimer?.cancel();
        return;
      }
      try {
        final status = await widget.apiService.fetchGatewayStatus();
        final state = _value(status, const ['State', 'state']);
        if (state != 'Linking') {
          statusTimer?.cancel();
          if (mounted && Navigator.of(context).canPop()) {
            Navigator.of(context).pop();
          }
          await _loadGatewayStatus();
        }
      } catch (_) {
        statusTimer?.cancel();
      }
    });

    if (expiresAt != null) {
      final remaining = expiresAt.difference(DateTime.now());
      if (remaining.isNegative) {
        statusTimer.cancel();
        return;
      }
      expiryTimer = Timer(remaining, () {
        statusTimer?.cancel();
        if (mounted && Navigator.of(context).canPop()) {
          Navigator.of(context).pop();
        }
      });
    }

    await showDialog<void>(
      context: context,
      barrierDismissible: false,
      builder: (_) => AlertDialog(
        title: const Text('ربط حساب واتساب'),
        content: SizedBox(
          width: 280,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              QrImageView(data: qr, size: 240, backgroundColor: Colors.white),
              const SizedBox(height: 12),
              const Text('امسح رمز الربط من الأجهزة المرتبطة بحساب الاختبار المصرح به.'),
            ],
          ),
        ),
        actions: [
          FilledButton(
            onPressed: () => Navigator.of(context).pop(),
            child: const Text('إغلاق'),
          ),
        ],
      ),
    );

    statusTimer.cancel();
    expiryTimer?.cancel();
  }

  Future<void> _process() async {
    if (_isProcessing) return;
    setState(() => _isProcessing = true);
    try {
      final processed = await widget.apiService.processPending();
      if (!mounted) return;
      await _load();
      if (!mounted) return;
      setState(() {
        _isProcessing = false;
      });
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('تمت معالجة دفعة محدودة: ${processed.length} رسالة.')),
      );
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

  bool _boolValue(Map<String, dynamic> item, List<String> names) {
    for (final name in names) {
      final value = item[name];
      if (value == null) continue;
      if (value is bool) return value;
      final normalized = value.toString().trim().toLowerCase();
      if (normalized == 'true' || normalized == '1' || normalized == 'yes') {
        return true;
      }
      if (normalized == 'false' || normalized == '0' || normalized == 'no') {
        return false;
      }
    }
    return false;
  }

  bool _channelIsReady() {
    final status = _gatewayStatus;
    if (status == null) return false;

    final state = _value(status, const ['State', 'state']).trim().toLowerCase();
    final linked = _boolValue(status, const ['Linked', 'linked']);
    final readyToSend = _boolValue(status, const ['ReadyToSend', 'readyToSend']);
    final gatewayAvailable = _boolValue(status, const ['GatewayAvailable', 'gatewayAvailable']);
    final currentNumber = _value(status, const [
      'currentNumber',
      'CurrentNumber',
      'currentNumberMasked',
      'CurrentNumberMasked',
    ]);

    return state == 'connected' &&
        linked &&
        readyToSend &&
        gatewayAvailable &&
        currentNumber != '-' &&
        currentNumber.trim().isNotEmpty;
  }

  bool _gatewayAvailable() {
    final status = _gatewayStatus;
    if (status == null) return false;

    for (final name in const ['GatewayAvailable', 'gatewayAvailable']) {
      if (status[name] != null) {
        return _boolValue(status, [name]);
      }
    }
    return _boolValue(status, const ['gatewayHealthy', 'GatewayHealthy']);
  }

  bool _hasValidProviderReference(Map<String, dynamic> item) {
    final providerReference = _value(item, const [
      'ProviderReference',
      'providerReference',
    ]).trim();
    if (providerReference == '-' || providerReference.isEmpty) return false;

    final normalized = providerReference.toLowerCase();
    return normalized != 'null' &&
        normalized != 'undefined' &&
        !normalized.startsWith('placeholder') &&
        !normalized.startsWith('fallback') &&
        !normalized.startsWith('mock') &&
        !normalized.startsWith('fake') &&
        !normalized.startsWith('test');
  }

  int? _historyAckLevel(Map<String, dynamic> item) {
    final raw = _value(item, const [
      'AckLevel',
      'ackLevel',
      'ProviderAckLevel',
      'providerAckLevel',
    ]);
    if (raw == '-') return null;
    return int.tryParse(raw);
  }

  String _historyAckStatus(Map<String, dynamic> item) {
    return _value(item, const [
      'AckStatus',
      'ackStatus',
      'ProviderAckStatus',
      'providerAckStatus',
      'DeliveryStatus',
      'deliveryStatus',
    ]).trim().toLowerCase();
  }

  String _historyDisplayStatus(Map<String, dynamic> item) {
    final status = _value(item, const ['Status', 'status']).trim().toLowerCase();
    final failure = _value(item, const ['FailureMessage', 'failureMessage']);
    final ackLevel = _historyAckLevel(item);
    final ackStatus = _historyAckStatus(item);
    final hasProviderReference = _hasValidProviderReference(item);

    if (ackStatus == 'delivered' || ackLevel != null && ackLevel >= 2) {
      return 'تم التسليم';
    }
    if (ackStatus == 'sent' || ackLevel != null && ackLevel >= 1) {
      return 'تم الإرسال';
    }
    if (status == 'sent' ||
        status == 'outbox_message_sent' ||
        status == 'succeeded') {
      return hasProviderReference ? 'تم الإرسال' : _arabicStatus(status);
    }
    if (status == 'unconfirmed' ||
        failure.toUpperCase().startsWith('UNCONFIRMED:')) {
      return hasProviderReference ? 'تم الإرسال' : 'إرسال غير مؤكد';
    }

    return _arabicStatus(status);
  }

  Widget _historyStatusChip(String label) {
    final normalized = label.toLowerCase();
    final color = label == 'تم الإرسال' || label == 'تم التسليم'
        ? Colors.green
        : normalized == 'failed' ||
                normalized == 'فشل' ||
                normalized == 'inactive' ||
                normalized == 'غير نشط'
            ? Colors.red
            : Colors.orange;

    return Chip(
      label: Text(label),
      side: BorderSide(color: color.withValues(alpha: 0.5)),
      backgroundColor: color.withValues(alpha: 0.10),
    );
  }

  String _arabicStatus(String status) {
    switch (status.toLowerCase()) {
      case 'queued':
        return 'بانتظار المعالجة';
      case 'processing':
        return 'قيد المعالجة';
      case 'retryscheduled':
        return 'مجدولة لإعادة المحاولة';
      case 'sent':
        return 'تم الارسال';
      case 'failed':
        return 'فشلت';
      case 'unconfirmed':
        return 'إرسال غير مؤكد';
      default:
        return 'رسالة نظام';
    }
  }

  String _arabicFailureMessage(String failure) {
    if (failure.toUpperCase().startsWith('UNCONFIRMED:')) {
      return 'إرسال غير مؤكد';
    }
    if (failure.contains('LOCAL_GATEWAY_NOT_READY')) {
      return 'قناة واتساب غير جاهزة للإرسال';
    }
    if (failure.contains('SEND_UNCONFIRMED')) {
      return 'تم طلب الإرسال ولكن لم يصل تأكيد تقني من واتساب';
    }
    if (failure.contains('Recipient has no approved WhatsApp destination')) {
      return 'المستلم ليس لديه رقم واتساب معتمد';
    }
    if (failure.contains('Recipient WhatsApp destination')) {
      return 'رقم المستلم غير معتمد للإرسال';
    }
    if (failure.contains('INVALID_MESSAGE')) {
      return 'تعذر إنشاء طلب إرسال صالح';
    }
    return 'تعذر إتمام الإرسال بسبب فشل التشغيل الآمن';
  }

  String _arabicTemplateCode(String code) {
    switch (code.toLowerCase()) {
      case 'customer_statement':
      case 'customer_monthly_statement':
      case 'customer_daily_summary':
        return 'كشف العميل';
      case 'customer_payment_recorded':
        return 'تسجيل دفعة العميل';
      case 'customer_piece_batch_recorded':
        return 'تسجيل دفعة أكوات';
      case 'customer_piece_delivery':
        return 'تسليم أكوات';
      case 'employee_production_recorded':
        return 'تسجيل إنتاج الموظف';
      case 'employee_expense_recorded':
        return 'تسجيل مصروف الموظف';
      case 'employee_monthly_statement':
      case 'employee_statement':
      case 'employee_daily_summary':
        return 'كشف الموظف';
      case 'supplier_invoice_created':
        return 'تسجيل فاتورة المورد';
      case 'supplier_payment_recorded':
        return 'تسجيل دفعة المورد';
      case 'supplier_monthly_statement':
      case 'supplier_statement':
        return 'كشف المورد';
      default:
        return 'رسالة نظام';
    }
  }

  String _arabicRecipientType(String type) {
    switch (type.toLowerCase()) {
      case 'customer':
        return 'عميل';
      case 'employee':
        return 'موظف';
      case 'supplier':
        return 'مورد';
      default:
        return 'مستلم غير متاح';
    }
  }

  String _formatDateTime(String raw) {
    final value = DateTime.tryParse(raw);
    if (value == null) return '-';
    final local = value.toLocal();
    final month = local.month.toString().padLeft(2, '0');
    final day = local.day.toString().padLeft(2, '0');
    final hour = local.hour.toString().padLeft(2, '0');
    final minute = local.minute.toString().padLeft(2, '0');
    return '${local.year}-$month-$day $hour:$minute';
  }

  String _channelNotReadyReason() {
    final status = _gatewayStatus;
    if (status == null) return 'جارٍ فحص حالة القناة.';

    if (_channelIsReady()) {
      return 'الحساب متصل وجاهز للإرسال.';
    }

    final warning = _value(status, const ['warning', 'Warning']);
    final lastError = _value(status, const ['lastError', 'LastError']);
    switch (lastError) {
      case 'SEND_UNCONFIRMED':
        return 'إرسال غير مؤكد؛ لم تثبت نتيجة الإرسال النهائية.';
      case 'SESSION_LOGGED_OUT':
        return 'تم تسجيل خروج الحساب؛ يلزم الربط مرة أخرى.';
      case 'CONNECTION_LOST':
        return 'فُقد الاتصال بالحساب المرتبط.';
      case 'SESSION_CONNECTION_FAILED':
        return 'تعذر تأسيس اتصال جلسة واتساب.';
      case 'CURRENT_NUMBER_UNCONFIRMED':
        return 'تعذر تأكيد رقم الحساب المرتبط.';
      case 'SESSION_STORAGE_ERROR':
        return 'تعذر الوصول الآمن إلى جلسة واتساب المحلية.';
    }

    final state = _value(status, const ['State', 'state']).toLowerCase();
    if (state == 'reconnecting') return 'قناة واتساب المحلية تعيد الاتصال حاليًا.';
    if (state == 'disconnected') return 'القناة غير متصلة بالحساب المحلي.';
    if (state == 'loggedout') return 'الحساب غير مرتبط حاليًا.';
    if (state == 'linking') return 'جارٍ الربط بحساب واتساب.';
    if (state == 'notlinked') return 'الحساب غير مرتبط؛ يلزم ربطه أولًا.';
    if (state == 'error') return 'حدث خطأ في جلسة واتساب المحلية.';

    final linked = _boolValue(status, const ['Linked', 'linked']);
    if (!linked) return 'الحساب غير مرتبط حاليًا.';
    if (!_boolValue(status, const ['GatewayAvailable', 'gatewayAvailable'])) {
      return 'Gateway غير متاح حاليًا.';
    }
    if (!_boolValue(status, const ['ReadyToSend', 'readyToSend'])) {
      return 'غير جاهز للإرسال حاليًا.';
    }
    if (warning != '-') return warning;
    return 'لا تتوفر الجاهزية للإرسال حاليًا.';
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
      length: 3,
      child: SafeArea(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            const TabBar(
              tabs: [
                Tab(text: 'سجل الرسائل'),
                Tab(text: 'القوالب'),
                Tab(text: 'قناة واتساب'),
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
                        Row(
                          children: [
                            Expanded(
                              child: FilledButton.icon(
                                onPressed: _isProcessing ? null : _process,
                                icon: const Icon(Icons.play_arrow_rounded),
                                label: Text(
                                  _isProcessing
                                      ? 'جارٍ المعالجة...'
                                      : 'معالجة الرسائل المستحقة',
                                ),
                              ),
                            ),
                            const SizedBox(width: 8),
                            IconButton(
                              tooltip: 'تحديث السجل',
                              onPressed: _refreshAll,
                              icon: const Icon(Icons.refresh_rounded),
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),
                        if (_historySummary != null)
                          Wrap(
                            spacing: 8,
                            runSpacing: 8,
                            children: [
                              Text('الإجمالي: ${_value(_historySummary!, const ['TotalCount', 'totalCount'])}'),
                              Text('أُرسلت: ${_value(_historySummary!, const ['SentCount', 'sentCount'])}'),
                              Text('بانتظار الإرسال: ${_value(_historySummary!, const ['PendingCount', 'pendingCount'])}'),
                              Text('مجدولة: ${_value(_historySummary!, const ['RetryScheduledCount', 'retryScheduledCount'])}'),
                              Text('غير مؤكد: ${_value(_historySummary!, const ['UnconfirmedCount', 'unconfirmedCount'])}'),
                              Text('فشلت: ${_value(_historySummary!, const ['FailedCount', 'failedCount'])}'),
                            ],
                          ),
                        const SizedBox(height: 12),
                        Expanded(
                          child: _history.isEmpty
                              ? const OperationalEmptyPanel(
                                  message: 'لا توجد رسائل في السجل.',
                                )
                              : ListView.separated(
                                  itemCount: _history.length,
                                  separatorBuilder: (_, _) =>
                                      const SizedBox(height: 8),
                                  itemBuilder: (context, index) {
                                    final item = _history[index];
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
                                    final templateCode = _value(item, const ['TemplateCode', 'templateCode']);
                                    final recipientName = _value(item, const ['RecipientName', 'recipientName']);
                                    final recipientType = _arabicRecipientType(
                                      _value(item, const ['RecipientType', 'recipientType']),
                                    );
                                    final phoneMasked = _value(item, const ['RecipientPhoneMasked', 'recipientPhoneMasked']);
                                    final createdAt = _formatDateTime(_value(item, const ['CreatedAt', 'createdAt']));
                                    final lastAttemptAt = _formatDateTime(_value(item, const ['LastAttemptAt', 'lastAttemptAt']));
                                    final sentAt = _formatDateTime(_value(item, const ['SentAt', 'sentAt']));
                                    final renderedContent = _value(item, const ['RenderedContent', 'renderedContent']);
                                    final templateDisplay = _arabicTemplateCode(templateCode);
                                    final displayStatus = _historyDisplayStatus(item);
                                    return Card(
                                      child: ListTile(
                                        title: Text(templateDisplay),
                                        subtitle: Column(
                                          crossAxisAlignment:
                                              CrossAxisAlignment.start,
                                          children: [
                                            Text('المستلم: $recipientName'),
                                            Text('النوع: $recipientType'),
                                            Text('الرقم: $phoneMasked'),
                                            Text('القناة: واتساب محلي'),
                                            Text('المحاولات: $attempts'),
                                            Text('وقت الإنشاء: $createdAt'),
                                            Text('آخر محاولة: $lastAttemptAt'),
                                            if (displayStatus == 'تم الإرسال' ||
                                                displayStatus == 'تم التسليم')
                                              Text('وقت الإرسال: $sentAt'),
                                            if (renderedContent != '-')
                                              Text('نص الرسالة: $renderedContent'),
                                            if (failure != '-' &&
                                                displayStatus != 'تم الإرسال' &&
                                                displayStatus != 'تم التسليم')
                                              Text('تفاصيل الفشل: ${_arabicFailureMessage(failure)}'),
                                          ],
                                        ),
                                        trailing: Row(
                                          mainAxisSize: MainAxisSize.min,
                                          children: [
                                            _historyStatusChip(displayStatus),
                                            if (status.toLowerCase() == 'failed'
                                                && !failure.toUpperCase().startsWith('UNCONFIRMED:')
                                                && !failure.contains('LOCAL_GATEWAY_NOT_READY'))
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
                  Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        if (_gatewayError != null)
                          OperationalErrorPanel(
                            message: _gatewayError!,
                            onRetry: _loadGatewayStatus,
                          ),
                        if (_gatewayError == null)
                          Expanded(
                            child: ListView(
                              children: [
                                Card(
                                  child: ListTile(
                                    leading: const Icon(Icons.router_rounded),
                                    title: const Text('قناة واتساب المحلية'),
                                    subtitle: Text(
                                      _gatewayStatus == null
                                          ? 'جارٍ فحص الحالة'
                                          : 'حالة الجلسة: ${_value(_gatewayStatus!, const ['State', 'state'])}',
                                    ),
                                    trailing: OperationalStatusChip(
                                      label: _gatewayAvailable()
                                          ? 'Gateway متاح'
                                          : 'Gateway غير متاح',
                                    ),
                                  ),
                                ),
                                const SizedBox(height: 8),
                                Card(
                                  child: ListTile(
                                    leading: const Icon(Icons.phone_android_rounded),
                                    title: const Text('الحساب المرتبط'),
                                    subtitle: Text(
                                      _gatewayStatus == null
                                          ? 'الرقم: جارٍ الفحص'
                                          : 'الرقم: ${_value(_gatewayStatus!, const ['currentNumberMasked', 'CurrentNumberMasked'])}\n${_channelNotReadyReason()}',
                                    ),
                                    trailing: OperationalStatusChip(
                                      label: _channelIsReady()
                                          ? 'جاهز للإرسال'
                                          : 'غير جاهز للإرسال',
                                    ),
                                  ),
                                ),
                                const SizedBox(height: 12),
                                Wrap(
                                  spacing: 8,
                                  runSpacing: 8,
                                  children: [
                                    FilledButton.icon(
                                      onPressed: _isGatewayProcessing
                                          ? null
                                          : () => _gatewayAction('link'),
                                      icon: const Icon(Icons.link_rounded),
                                      label: const Text('ربط الحساب'),
                                    ),
                                    OutlinedButton.icon(
                                      onPressed: _isGatewayProcessing
                                          ? null
                                          : () => _gatewayAction('reconnect'),
                                      icon: const Icon(Icons.refresh_rounded),
                                      label: const Text('إعادة الاتصال'),
                                    ),
                                    OutlinedButton.icon(
                                      onPressed: _isGatewayProcessing
                                          ? null
                                          : () => _gatewayAction('disconnect'),
                                      icon: const Icon(Icons.link_off_rounded),
                                      label: const Text('فصل مؤقت'),
                                    ),
                                    OutlinedButton.icon(
                                      onPressed: _isGatewayProcessing
                                          ? null
                                          : () => _gatewayAction('logout'),
                                      icon: const Icon(Icons.logout_rounded),
                                      label: const Text('تسجيل الخروج'),
                                    ),
                                    OutlinedButton.icon(
                                      onPressed: _isGatewayProcessing
                                          ? null
                                          : () => _gatewayAction('replace'),
                                      icon: const Icon(Icons.swap_horiz_rounded),
                                      label: const Text('استبدال الحساب'),
                                    ),
                                  ],
                                ),
                                if (_linkMaterial != null) ...[
                                  const SizedBox(height: 12),
                                  OutlinedButton.icon(
                                    onPressed: () => _showQrMaterial(_linkMaterial!),
                                    icon: const Icon(Icons.qr_code_2_rounded),
                                    label: const Text('عرض QR الحالي'),
                                  ),
                                ],
                              ],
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
    'date',
    'pieceCount',
    'pieceTotal',
    'productionQuantity',
    'productionValue',
    'expenseAmount',
    'establishmentName',
    'employeeCode',
    'invoiceItemCount',
    'invoiceTotal',
    'paymentReference',
    'allocatedInvoices',
    'reference',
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
      'date': '2026-12-07',
      'pieceCount': '12',
      'pieceTotal': '1,200',
      'productionQuantity': '25',
      'productionValue': '750',
      'expenseAmount': '100',
      'establishmentName': 'اسم المنشأة',
      'employeeCode': 'EMP-001',
      'invoiceItemCount': '4',
      'invoiceTotal': '2,500',
      'paymentReference': 'PAY-001',
      'allocatedInvoices': 'INV-001، INV-002',
      'reference': 'مرجع رسمي',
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
