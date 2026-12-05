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
                              return Card(
                                child: ListTile(
                                  title: Text(
                                    _value(
                                      item,
                                      const ['TemplateCode', 'templateCode'],
                                    ),
                                  ),
                                  subtitle: Text(
                                    _value(
                                      item,
                                      const ['TemplateName', 'templateName', 'Channel', 'channel'],
                                    ),
                                  ),
                                  trailing: OperationalStatusChip(
                                    label: active ? 'نشط' : 'غير نشط',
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
    );
  }
}
