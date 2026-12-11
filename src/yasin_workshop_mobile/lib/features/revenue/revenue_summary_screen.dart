import 'dart:convert';

import 'package:flutter/material.dart';

import '../../core/offline/local_sync_store.dart';
import '../../core/operational_ui.dart';
import '../customers/services/customer_api_service.dart';

class RevenueSummaryScreen extends StatefulWidget {
  const RevenueSummaryScreen({
    super.key,
    required this.apiService,
  });

  final CustomerApiService apiService;

  @override
  State<RevenueSummaryScreen> createState() => _RevenueSummaryScreenState();
}

class _RevenueSummaryScreenState extends State<RevenueSummaryScreen> {
  final LocalSqliteStore _store = LocalSqliteStore();
  bool _isLoading = true;
  bool _isOfflineSummary = false;
  String? _errorMessage;
  Map<String, dynamic>? _summary;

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
      final summary = await widget.apiService.fetchRevenueSummary();
      await _store.saveAppSetting(
        'workshop_piece_revenue_summary',
        jsonEncode(summary),
      );
      if (!mounted) return;
      setState(() {
        _summary = summary;
        _isOfflineSummary = false;
        _isLoading = false;
      });
    } catch (_) {
      final cached = await _store.readAppSetting('workshop_piece_revenue_summary');
      if (!mounted) return;
      if (cached != null) {
        try {
          final decoded = jsonDecode(cached);
          if (decoded is Map<String, dynamic>) {
            setState(() {
              _summary = decoded;
              _isOfflineSummary = true;
              _isLoading = false;
            });
            return;
          }
        } catch (_) {}
      }
      setState(() {
        _isLoading = false;
        _errorMessage = 'تعذر تحميل ملخص إيرادات المعمل.';
      });
    }
  }

  double _number(Map<String, dynamic> map, List<String> names) {
    for (final name in names) {
      final value = map[name];
      if (value is num) return value.toDouble();
    }
    return 0;
  }

  int _count(Map<String, dynamic> map, List<String> names) {
    for (final name in names) {
      final value = map[name];
      if (value is num) return value.toInt();
    }
    return 0;
  }

  String _monthName(int month) {
    const names = <int, String>{
      1: 'يناير',
      2: 'فبراير',
      3: 'مارس',
      4: 'أبريل',
      5: 'مايو',
      6: 'يونيو',
      7: 'يوليو',
      8: 'أغسطس',
      9: 'سبتمبر',
      10: 'أكتوبر',
      11: 'نوفمبر',
      12: 'ديسمبر',
    };
    return names[month] ?? 'شهر';
  }

  @override
  Widget build(BuildContext context) {
    final narrow = MediaQuery.sizeOf(context).width < 600;

    return SafeArea(
      child: _isLoading
          ? const OperationalLoadingPanel(label: 'جارٍ تحميل إيرادات المعمل...')
          : _errorMessage != null
              ? OperationalErrorPanel(message: _errorMessage!, onRetry: _load)
              : Padding(
                  padding: EdgeInsets.all(narrow ? 12 : 24),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      if (_isOfflineSummary)
                        Container(
                          margin: const EdgeInsets.only(bottom: 12),
                          padding: const EdgeInsets.all(12),
                          decoration: BoxDecoration(
                            color: Theme.of(context).colorScheme.secondaryContainer,
                            borderRadius: BorderRadius.circular(8),
                          ),
                          child: const Text('هذه آخر بيانات تمت مزامنتها.'),
                        ),
                      Wrap(
                        spacing: 12,
                        runSpacing: 12,
                        children: [
                          _SummaryCard(
                            narrow: narrow,
                            title: 'إجمالي عدد القطع',
                            value: _count(_summary!, const ['totalPieces', 'TotalPieces']).toString(),
                          ),
                          _SummaryCard(
                            narrow: narrow,
                            title: 'إجمالي قيمة القطع',
                            value: '${_number(_summary!, const ['totalPieceValue', 'TotalPieceValue']).toStringAsFixed(2)} ر.س',
                          ),
                          _SummaryCard(
                            narrow: narrow,
                            title: 'إجمالي المدفوع',
                            value: '${_number(_summary!, const ['totalPaid', 'TotalPaid']).toStringAsFixed(2)} ر.س',
                          ),
                          _SummaryCard(
                            narrow: narrow,
                            title: 'إجمالي المتبقي',
                            value: '${_number(_summary!, const ['totalRemaining', 'TotalRemaining']).toStringAsFixed(2)} ر.س',
                          ),
                        ],
                      ),
                      const SizedBox(height: 16),
                      RevenuePieceCountSummary(
                        narrow: narrow,
                        summary: _summary!,
                      ),
                      const SizedBox(height: 16),
                      Expanded(
                        child: Builder(
                          builder: (context) {
                            final value = _summary!['monthly'] ?? _summary!['Monthly'];
                            final monthly = value is List
                                ? value.whereType<Map<String, dynamic>>().toList(growable: false)
                                : const <Map<String, dynamic>>[];
                            if (monthly.isEmpty) {
                              return const OperationalEmptyPanel(message: 'لا توجد إيرادات قطع مسجلة بعد.');
                            }
                            return ListView.separated(
                              itemCount: monthly.length,
                              separatorBuilder: (_, _) => const SizedBox(height: 8),
                              itemBuilder: (context, index) {
                                final item = monthly[index];
                                final year = _count(item, const ['year', 'Year']);
                                final month = _count(item, const ['month', 'Month']);
                                final pieceCount = _count(item, const ['totalPieces', 'TotalPieces']);
                                final pieceValue = _number(item, const ['pieceValue', 'PieceValue']);
                                final paid = _number(item, const ['paid', 'Paid']);
                                final remaining = _number(item, const ['remaining', 'Remaining']);
                                final hasMultipleRates = item['hasMultipleRates'] == true || item['HasMultipleRates'] == true;
                                final singleRate = item['singleRate'] ?? item['SingleRate'];

                                return Card(
                                  child: Padding(
                                    padding: const EdgeInsets.all(16),
                                    child: Column(
                                      crossAxisAlignment: CrossAxisAlignment.stretch,
                                      children: [
                                        Text('${_monthName(month)} $year', style: Theme.of(context).textTheme.titleMedium),
                                        const SizedBox(height: 8),
                                        Wrap(
                                          spacing: 16,
                                          runSpacing: 8,
                                          children: [
                                            Text('عدد القطع: $pieceCount'),
                                            Text('قيمة القطع: ${pieceValue.toStringAsFixed(2)} ر.س'),
                                            Text('المدفوع: ${paid.toStringAsFixed(2)} ر.س'),
                                            Text('المتبقي: ${remaining.toStringAsFixed(2)} ر.س'),
                                          ],
                                        ),
                                        const SizedBox(height: 8),
                                        Text(hasMultipleRates
                                            ? 'الأسعار متعددة حسب العميل والقطعة'
                                            : singleRate is num
                                                ? 'سعر الشهر: ${singleRate.toStringAsFixed(2)} ر.س'
                                                : 'لا يوجد سعر موحد مثبت لهذا الشهر'),
                                      ],
                                    ),
                                  ),
                                );
                              },
                            );
                          },
                        ),
                      ),
                    ],
                  ),
                ),
    );
  }
}

int revenuePieceCount(Map<String, dynamic> map, List<String> names) {
  for (final name in names) {
    final value = map[name];
    if (value is num) return value.toInt();
  }
  return 0;
}

class RevenuePieceCountSummary extends StatelessWidget {
  const RevenuePieceCountSummary({
    super.key,
    required this.narrow,
    required this.summary,
  });

  final bool narrow;
  final Map<String, dynamic> summary;

  @override
  Widget build(BuildContext context) {
    final deliveredPieces = revenuePieceCount(summary, const ['deliveredPieces', 'DeliveredPieces']);
    final remainingPieces = revenuePieceCount(summary, const ['remainingUndeliveredPieces', 'RemainingUndeliveredPieces']);
    final totalPieces = deliveredPieces + remainingPieces;

    return Wrap(
      spacing: 12,
      runSpacing: 12,
      children: [
        _SummaryCard(narrow: narrow, title: 'إجمالي القطع', value: totalPieces.toString()),
        _SummaryCard(narrow: narrow, title: 'إجمالي القطع المسلّمة', value: deliveredPieces.toString()),
        _SummaryCard(narrow: narrow, title: 'القطع المتبقية غير المسلّمة', value: remainingPieces.toString()),
      ],
    );
  }
}

class _SummaryCard extends StatelessWidget {
  const _SummaryCard({
    required this.narrow,
    required this.title,
    required this.value,
  });

  final bool narrow;
  final String title;
  final String value;

  @override
  Widget build(BuildContext context) {
    final width = MediaQuery.sizeOf(context).width;
    final cardWidth = narrow ? (width - 36) / 2 : 210.0;
    return SizedBox(
      width: cardWidth,
      child: Card(
        margin: EdgeInsets.zero,
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(title),
              const SizedBox(height: 8),
              Text(value, style: Theme.of(context).textTheme.titleLarge),
            ],
          ),
        ),
      ),
    );
  }
}
