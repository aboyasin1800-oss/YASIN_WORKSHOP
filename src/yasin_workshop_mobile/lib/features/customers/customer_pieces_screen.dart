import 'package:flutter/material.dart';

import 'models/customer.dart';
import 'services/customer_api_service.dart';
import 'services/customer_piece_batch_offline_service.dart';

bool customerPieceMatchesSearch(Map<String, dynamic> piece, String query) {
  final normalized = query.trim().toLowerCase();
  if (normalized.isEmpty) return true;
  final name = (piece['PieceName'] ?? piece['pieceName'] ?? '')
      .toString()
      .toLowerCase();
  final page = (piece['PageNumber'] ?? piece['pageNumber'] ?? '')
      .toString()
      .toLowerCase();
  return name.contains(normalized) || page.contains(normalized);
}

bool customerPieceIsDelivered(Map<String, dynamic> piece) {
  return piece['IsDelivered'] == true || piece['isDelivered'] == true;
}

int customerPiecesDeliveredCount(List<Map<String, dynamic>> pieces) {
  return pieces.where(customerPieceIsDelivered).length;
}

List<Map<String, dynamic>> customerPiecesFiltered(List<Map<String, dynamic>> pieces, String query) {
  final normalizedQuery = query.trim().toLowerCase();
  final filtered = normalizedQuery.isEmpty
      ? pieces.toList(growable: true)
      : pieces
          .where((piece) => customerPieceMatchesSearch(piece, normalizedQuery))
          .toList(growable: true);

  filtered.sort((left, right) {
    final leftDelivered = customerPieceIsDelivered(left);
    final rightDelivered = customerPieceIsDelivered(right);
    if (leftDelivered != rightDelivered) return leftDelivered ? 1 : -1;
    final leftDate = DateTime.tryParse(left['OperationDate']?.toString() ?? left['operationDate']?.toString() ?? '') ?? DateTime.fromMillisecondsSinceEpoch(0);
    final rightDate = DateTime.tryParse(right['OperationDate']?.toString() ?? right['operationDate']?.toString() ?? '') ?? DateTime.fromMillisecondsSinceEpoch(0);
    return rightDate.compareTo(leftDate);
  });
  return filtered;
}

String customerPieceDeliveryOperationKey(String customerId, Iterable<String> pieceIds) {
  final sortedIds = pieceIds.toList(growable: false)..sort();
  var hash = 0x811c9dc5;
  for (final codeUnit in '$customerId:${sortedIds.join(',')}'.codeUnits) {
    hash ^= codeUnit;
    hash = (hash * 0x01000193) & 0xffffffff;
  }
  return 'customer-piece-delivery-$customerId-${hash.toRadixString(16)}';
}

class CustomerPiecesScreen extends StatefulWidget {
  const CustomerPiecesScreen({
    super.key,
    required this.customer,
    required this.apiService,
    required this.offlineService,
  });

  final Customer customer;
  final CustomerApiService apiService;
  final CustomerPieceBatchOfflineService offlineService;

  @override
  State<CustomerPiecesScreen> createState() => _CustomerPiecesScreenState();
}

class _CustomerPiecesScreenState extends State<CustomerPiecesScreen> {
  final _searchController = TextEditingController();
  List<Map<String, dynamic>> _pieces = const [];
  bool _isLoading = true;
  bool _isSyncing = false;
  String? _errorMessage;
  final Set<String> _selectedPieceIds = <String>{};

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    _searchController.dispose();
    super.dispose();
  }

  Future<void> _load() async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });

    try {
      final online = await widget.apiService.fetchPieces(
        customerId: widget.customer.id,
      );
      try {
        await widget.offlineService.cachePieceVersions(online);
      } catch (_) {}
      if (!mounted) return;
      setState(() {
        _pieces = online;
        _isLoading = false;
      });
    } catch (_) {
      final local = await widget.offlineService.getLocalPieces(widget.customer.id);
      final versions = await Future.wait(local.map(
        (piece) => widget.offlineService.getPieceVersion(piece.pieceId),
      ));
      if (!mounted) return;
      setState(() {
        _pieces = local.asMap().entries
            .map((entry) => <String, dynamic>{
                  'Version': versions[entry.key],
                  'Id': entry.value.pieceId,
                  'BatchId': entry.value.batchId,
                  'CustomerId': entry.value.customerId,
                  'OperationDate': entry.value.operationDate.toIso8601String(),
                  'PieceName': entry.value.pieceName,
                  'PageNumber': entry.value.pageNumber,
                  'Status': entry.value.status,
                  'IsDelivered': entry.value.isDelivered,
                  'DeliveredAt': entry.value.deliveredAt?.toIso8601String(),
                  'DeliveredBy': entry.value.deliveredBy,
                  'DeliverySyncState': entry.value.deliverySyncState.name,
                  'CreatedAt': entry.value.createdAt.toIso8601String(),
                })
            .toList(growable: false);
        _isLoading = false;
        _errorMessage = 'يعرض الشاشة آخر قطع محفوظة محليًا.';
      });
    }
  }

  List<Map<String, dynamic>> get _filteredPieces {
    return customerPiecesFiltered(_pieces, _searchController.text);
  }

  int get _deliveredCount {
    return customerPiecesDeliveredCount(_pieces);
  }

  void _togglePieceSelection(Map<String, dynamic> piece) {
    final isDelivered = piece['IsDelivered'] == true || piece['isDelivered'] == true;
    if (isDelivered) return;

    final pieceId = (piece['Id'] ?? piece['id'] ?? '').toString();
    if (pieceId.isEmpty) return;

    setState(() {
      if (_selectedPieceIds.contains(pieceId)) {
        _selectedPieceIds.remove(pieceId);
      } else {
        _selectedPieceIds.add(pieceId);
      }
    });
  }

  Future<void> _confirmSelectedDelivery() async {
    if (_selectedPieceIds.isEmpty) return;

    final selectedCount = _selectedPieceIds.length;
    final confirm = await showDialog<bool>(
      context: context,
      barrierDismissible: false,
      builder: (_) => AlertDialog(
        title: const Text('تأكيد التسليم'),
        content: Text('هل تريد تأكيد تسليم $selectedCount قطع للعميل؟'),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(context).pop(false),
            child: const Text('إلغاء'),
          ),
          FilledButton(
            onPressed: () => Navigator.of(context).pop(true),
            child: const Text('تأكيد التسليم'),
          ),
        ],
      ),
    );
    if (confirm != true) return;

    final sortedIds = _selectedPieceIds.toList(growable: false)..sort();
    final idempotencyKey = customerPieceDeliveryOperationKey(
      widget.customer.id,
      sortedIds,
    );
    final now = DateTime.now().toUtc();

    try {
      await widget.apiService.deliverPieces(
        customerId: widget.customer.id,
        pieceIds: sortedIds,
        idempotencyKey: idempotencyKey,
      );
      await widget.offlineService.markPiecesDeliveredSynced(
        pieceIds: sortedIds,
        idempotencyKey: idempotencyKey,
        deliveredAt: now,
        deliveredBy: widget.apiService.userName,
      );
      if (!mounted) return;
      setState(() {
        for (final pieceId in sortedIds) {
          final index = _pieces.indexWhere((item) =>
              (item['Id'] ?? item['id'] ?? '').toString() == pieceId);
          if (index >= 0) {
            _pieces[index] = {
              ..._pieces[index],
              'IsDelivered': true,
              'isDelivered': true,
              'DeliveredAt': now.toIso8601String(),
              'DeliveredBy': widget.apiService.userName,
              'DeliverySyncState': 'synced',
            };
          }
        }
        _selectedPieceIds.clear();
        _errorMessage = null;
      });
    } catch (_) {
      try {
        await widget.offlineService.markPiecesDeliveredOffline(
          pieceIds: sortedIds,
          customerId: widget.customer.id,
          idempotencyKey: idempotencyKey,
          deliveredBy: widget.apiService.userName,
        );
        if (!mounted) return;
        setState(() {
          for (final pieceId in sortedIds) {
            final index = _pieces.indexWhere((item) =>
                (item['Id'] ?? item['id'] ?? '').toString() == pieceId);
            if (index >= 0) {
              _pieces[index] = {
                ..._pieces[index],
                'IsDelivered': true,
                'isDelivered': true,
                'DeliveredAt': now.toIso8601String(),
                'DeliveredBy': widget.apiService.userName,
                'DeliverySyncState': 'pending',
              };
            }
          }
          _selectedPieceIds.clear();
          _errorMessage = 'تم حفظ التسليم محليًا وبانتظار الاعتماد والمزامنة.';
        });
      } catch (error) {
        if (!mounted) return;
        setState(() => _errorMessage = 'تعذر حفظ حالة التسليم: $error');
      }
    }
  }

  Future<void> _sync() async {
    if (_isSyncing) return;
    setState(() => _isSyncing = true);
    try {
      await widget.offlineService.pushPendingPieceCorrections(
        customerId: widget.customer.id,
        baseUrl: widget.apiService.config.baseUrl,
        authToken: widget.apiService.config.authToken,
        userName: widget.apiService.userName,
        client: widget.apiService.client,
      );
      await widget.offlineService.pushPendingPieceDeliveries(
        baseUrl: widget.apiService.config.baseUrl,
        authToken: widget.apiService.config.authToken,
        userName: widget.apiService.userName,
      );
      await _load();
    } catch (error) {
      if (mounted) setState(() => _errorMessage = 'تعذرت المزامنة: $error');
    } finally {
      if (mounted) setState(() => _isSyncing = false);
    }
  }

  Future<void> _correctPiece(Map<String, dynamic> piece) async {
    final originalName = (piece['PieceName'] ?? piece['pieceName'] ?? '').toString();
    final originalPage = (piece['PageNumber'] ?? piece['pageNumber'] ?? '').toString();
    final pieceId = (piece['Id'] ?? piece['id'] ?? '').toString();
    final version = (piece['Version'] ?? piece['version'] ?? '').toString();
    if (version.isEmpty) {
      setState(() => _errorMessage = 'يلزم تحديث القطعة من الخادم قبل تصحيحها.');
      return;
    }
    final values = await showDialog<List<String>>(
      context: context,
      builder: (_) => _PieceCorrectionDialog(name: originalName, page: originalPage),
    );
    if (!mounted || values == null || pieceId.isEmpty) return;
    try {
      await widget.offlineService.queuePieceCorrection(
        customerId: widget.customer.id, pieceId: pieceId,
        originalPieceName: originalName, originalPageNumber: originalPage,
        expectedVersion: version,
        pieceName: values[0], pageNumber: values[1], reason: values[2],
        userName: widget.apiService.userName,
      );
      try {
        await widget.offlineService.pushPendingPieceCorrections(
          customerId: widget.customer.id,
          baseUrl: widget.apiService.config.baseUrl,
          authToken: widget.apiService.config.authToken,
          userName: widget.apiService.userName,
          client: widget.apiService.client,
        );
        if (mounted) await _load();
      } on StateError catch (error) {
        if (mounted) setState(() => _errorMessage = error.message.toString());
      } catch (_) {
        if (mounted) setState(() => _errorMessage = 'حُفظ التصحيح محليًا وبانتظار اعتماد الخادم.');
      }
    } catch (error) {
      if (mounted) setState(() => _errorMessage = 'تعذر حفظ التصحيح: $error');
    }
  }

  String _dateLabel(dynamic value) {
    final date = DateTime.tryParse(value?.toString() ?? '')?.toLocal();
    return date == null
        ? '-'
        : '${date.year}-${date.month.toString().padLeft(2, '0')}-${date.day.toString().padLeft(2, '0')}';
  }

  @override
  Widget build(BuildContext context) {
    final narrow = MediaQuery.sizeOf(context).width < 600;
    final filtered = _filteredPieces;
    final deliveredCount = _deliveredCount;
    final remaining = _pieces.length - deliveredCount;

    return Scaffold(
      appBar: AppBar(
        title: Text('قطع العميل — ${widget.customer.name}'),
        actions: [
          IconButton(
            tooltip: 'مزامنة التسليمات',
            onPressed: _isSyncing ? null : _sync,
            icon: _isSyncing
                ? const SizedBox.square(dimension: 18, child: CircularProgressIndicator(strokeWidth: 2))
                : const Icon(Icons.sync_rounded),
          ),
        ],
      ),
      body: SafeArea(
        child: Padding(
          padding: EdgeInsets.all(narrow ? 12 : 24),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              LayoutBuilder(
                builder: (context, constraints) {
                  final counters = <Widget>[
                    _CounterChip(label: 'إجمالي القطع', value: _pieces.length),
                    _CounterChip(label: 'تم تسليمها', value: deliveredCount),
                    _CounterChip(label: 'المتبقي للتسليم', value: remaining),
                  ];
                  if (constraints.maxWidth < 600) {
                    return Wrap(spacing: 8, runSpacing: 8, children: counters);
                  }
                  return Row(
                    children: counters
                        .map((counter) => Expanded(child: Padding(padding: const EdgeInsetsDirectional.only(end: 8), child: counter)))
                        .toList(growable: false),
                  );
                },
              ),
              const SizedBox(height: 12),
              TextField(
                controller: _searchController,
                onChanged: (_) => setState(() {}),
                decoration: InputDecoration(
                  labelText: 'البحث بالاسم أو رقم الصفحة',
                  prefixIcon: const Icon(Icons.search_rounded),
                  suffixIcon: _searchController.text.isEmpty
                      ? null
                      : IconButton(
                          tooltip: 'مسح البحث',
                          onPressed: () {
                            _searchController.clear();
                            setState(() {});
                          },
                          icon: const Icon(Icons.clear_rounded),
                        ),
                ),
              ),
              const SizedBox(height: 12),
              if (_errorMessage != null)
                Padding(
                  padding: const EdgeInsets.only(bottom: 8),
                  child: Text(_errorMessage!, style: TextStyle(color: Theme.of(context).colorScheme.error)),
                ),
              if (_selectedPieceIds.isNotEmpty)
                Padding(
                  padding: const EdgeInsets.only(bottom: 8),
                  child: FilledButton.icon(
                    onPressed: _confirmSelectedDelivery,
                    icon: const Icon(Icons.local_shipping_rounded),
                    label: Text('تسليم ${_selectedPieceIds.length} قطع'),
                  ),
                ),
              Expanded(
                child: _isLoading
                    ? const Center(child: CircularProgressIndicator())
                    : filtered.isEmpty
                        ? const Center(child: Text('لا توجد قطع تطابق البحث الحالي.'))
                        : ListView.separated(
                            itemCount: filtered.length,
                            separatorBuilder: (_, _) => const SizedBox(height: 8),
                            itemBuilder: (context, index) {
                              final piece = filtered[index];
                              final name = (piece['PieceName'] ?? piece['pieceName'] ?? '').toString();
                              final page = (piece['PageNumber'] ?? piece['pageNumber'] ?? '').toString();
                              final isDelivered = piece['IsDelivered'] == true || piece['isDelivered'] == true;
                              final operationDate = piece['OperationDate'] ?? piece['operationDate'];
                              final deliveredAt = piece['DeliveredAt'] ?? piece['deliveredAt'];
                              final sync = piece['DeliverySyncState']?.toString() ?? piece['deliverySyncState']?.toString();

                              return Card(
                                child: Padding(
                                  padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 6),
                                  child: Row(
                                    crossAxisAlignment: CrossAxisAlignment.start,
                                    children: [
                                      Checkbox(
                                        value: isDelivered || _selectedPieceIds.contains((piece['Id'] ?? piece['id'] ?? '').toString()),
                                        onChanged: isDelivered ? null : (_) => _togglePieceSelection(piece),
                                      ),
                                      Expanded(
                                        child: Padding(
                                          padding: const EdgeInsets.only(top: 8),
                                          child: Column(
                                            crossAxisAlignment: CrossAxisAlignment.start,
                                            children: [
                                              Text(name, style: Theme.of(context).textTheme.titleMedium),
                                              const SizedBox(height: 4),
                                              Wrap(
                                                spacing: 12,
                                                runSpacing: 4,
                                                children: [
                                                  Text('رقم الصفحة: $page'),
                                                  Text('تاريخ التسجيل: ${_dateLabel(operationDate)}'),
                                                  Text(isDelivered
                                                      ? 'تم تسليمها'
                                                      : _selectedPieceIds.contains((piece['Id'] ?? piece['id'] ?? '').toString())
                                                          ? 'محدد للتسليم'
                                                          : 'لم تُسلّم'),
                                                  if (isDelivered)
                                                    Text('تاريخ التسليم: ${_dateLabel(deliveredAt)}'),
                                                  if (sync == 'pending' || sync == 'syncing')
                                                    const Text('بانتظار المزامنة'),
                                                ],
                                              ),
                                            ],
                                          ),
                                        ),
                                      ),
                                      IconButton(
                                        tooltip: 'تصحيح القطعة',
                                        onPressed: () => _correctPiece(piece),
                                        icon: const Icon(Icons.edit_outlined),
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
      ),
    );
  }
}

class _PieceCorrectionDialog extends StatefulWidget {
  const _PieceCorrectionDialog({required this.name, required this.page});

  final String name;
  final String page;

  @override
  State<_PieceCorrectionDialog> createState() => _PieceCorrectionDialogState();
}

class _PieceCorrectionDialogState extends State<_PieceCorrectionDialog> {
  final _formKey = GlobalKey<FormState>();
  late final _name = TextEditingController(text: widget.name);
  late final _page = TextEditingController(text: widget.page);
  final _reason = TextEditingController();

  @override
  void dispose() {
    _name.dispose();
    _page.dispose();
    _reason.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: const Text('تصحيح القطعة'),
      content: Form(
        key: _formKey,
        child: SingleChildScrollView(
          child: Column(mainAxisSize: MainAxisSize.min, children: [
            TextFormField(controller: _name, maxLength: 512, decoration: const InputDecoration(labelText: 'اسم القطعة'), validator: (value) => value?.trim().isNotEmpty == true ? null : 'الاسم مطلوب'),
            TextFormField(controller: _page, maxLength: 128, decoration: const InputDecoration(labelText: 'رقم الصفحة'), validator: (value) => value?.trim().isNotEmpty == true ? null : 'رقم الصفحة مطلوب'),
            TextFormField(controller: _reason, maxLength: 512, decoration: const InputDecoration(labelText: 'سبب التصحيح'), validator: (value) => value?.trim().isNotEmpty == true ? null : 'السبب مطلوب'),
          ]),
        ),
      ),
      actions: [
        TextButton(onPressed: () => Navigator.pop(context), child: const Text('إلغاء')),
        FilledButton(onPressed: () {
          if (_formKey.currentState!.validate()) {
            Navigator.pop(context, [_name.text.trim(), _page.text.trim(), _reason.text.trim()]);
          }
        }, child: const Text('حفظ')),
      ],
    );
  }
}

class _CounterChip extends StatelessWidget {
  const _CounterChip({required this.label, required this.value});

  final String label;
  final int value;

  @override
  Widget build(BuildContext context) {
    return Card(
      margin: EdgeInsets.zero,
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(label),
            const SizedBox(height: 4),
            Text('$value', style: Theme.of(context).textTheme.titleLarge),
          ],
        ),
      ),
    );
  }
}
