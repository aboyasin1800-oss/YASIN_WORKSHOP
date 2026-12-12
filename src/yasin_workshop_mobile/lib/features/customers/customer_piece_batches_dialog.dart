import 'dart:io';
import 'dart:math';

import 'package:flutter/material.dart';
import 'package:image_picker/image_picker.dart';
import 'package:flutter/services.dart';
import 'package:speech_to_text/speech_recognition_error.dart';
import 'package:speech_to_text/speech_recognition_result.dart';

import '../../core/offline/local_sync_store.dart';
import '../../core/operational_api_error.dart';
import 'models/customer.dart';
import 'services/customer_api_service.dart';
import 'services/customer_piece_batch_offline_service.dart';
import 'services/customer_piece_page_analysis_service.dart';
import 'services/customer_piece_voice_service.dart';

enum _PieceVoiceField { name, page }

enum _PieceVoiceUiState { idle, listening, converting, error, unavailable }

enum _CameraPreviewAction { use, retake, cancel }

class CustomerPieceBatchesDialog extends StatefulWidget {
  const CustomerPieceBatchesDialog({
    super.key,
    required this.customer,
    required this.apiService,
    required this.offlineService,
    required this.onSetMonthlyPrice,
  });

  final Customer customer;
  final CustomerApiService apiService;
  final CustomerPieceBatchOfflineService offlineService;
  final VoidCallback onSetMonthlyPrice;

  @override
  State<CustomerPieceBatchesDialog> createState() =>
      _CustomerPieceBatchesDialogState();
}

class _CustomerPieceBatchesDialogState
    extends State<CustomerPieceBatchesDialog> {
  bool _isLoading = true;
  String? _errorMessage;
  List<Map<String, dynamic>> _batches = const [];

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

    final local = await widget.offlineService.getLocalPieceBatches(
      widget.customer.id,
    );

    try {
      final online = await widget.apiService.fetchPieceBatches(
        customerId: widget.customer.id,
      );
      final merged = <String, Map<String, dynamic>>{};

      for (final batch in online) {
        merged[batch['id']?.toString() ?? batch['Id']?.toString() ?? ''] =
            batch;
      }

      for (final batch in local) {
        merged.putIfAbsent(
          batch.batchId,
          () => <String, dynamic>{
            'id': batch.batchId,
            'operationDate': batch.operationDate.toIso8601String(),
            'pieceCount': batch.pieceCount,
            'appliedUnitPrice': batch.appliedUnitPrice,
            'totalAmount': batch.totalAmount,
            'currency': batch.currency,
            'syncState': batch.syncState.name,
            'status': batch.syncState.name,
            'pieces': batch.pieces
                .map(
                  (piece) => <String, dynamic>{
                    'id': piece.pieceId,
                    'pieceName': piece.pieceName,
                    'pageNumber': piece.pageNumber,
                    'appliedUnitPrice': piece.appliedUnitPrice,
                  },
                )
                .toList(growable: false),
          },
        );
      }

      if (!mounted) return;
      setState(() {
        _batches = merged.values.toList(growable: false);
        _isLoading = false;
      });
    } catch (_) {
      final offlineMaps = local
          .map(
            (batch) => <String, dynamic>{
              'id': batch.batchId,
              'operationDate': batch.operationDate.toIso8601String(),
              'pieceCount': batch.pieceCount,
              'appliedUnitPrice': batch.appliedUnitPrice,
              'totalAmount': batch.totalAmount,
              'currency': batch.currency,
              'syncState': batch.syncState.name,
              'status': batch.syncState.name,
              'pieces': batch.pieces
                  .map(
                    (piece) => <String, dynamic>{
                      'id': piece.pieceId,
                      'pieceName': piece.pieceName,
                      'pageNumber': piece.pageNumber,
                      'appliedUnitPrice': piece.appliedUnitPrice,
                    },
                  )
                  .toList(growable: false),
            },
          )
          .toList(growable: false);

      if (!mounted) return;
      setState(() {
        _batches = offlineMaps;
        _isLoading = false;
      });
    }
  }

  Future<void> _showCreate() async {
    final saved = await Navigator.of(context).push<bool>(
      MaterialPageRoute<bool>(
        builder: (_) => CustomerAddPieceBatchScreen(
          customer: widget.customer,
          apiService: widget.apiService,
          offlineService: widget.offlineService,
          onSetMonthlyPrice: () {
            Navigator.of(context).pop(false);
            widget.onSetMonthlyPrice();
          },
        ),
      ),
    );

    if (saved == true) {
      await _load();
    }
  }

  Future<void> _syncNow() async {
    setState(() {
      _isLoading = true;
      _errorMessage = null;
    });

    try {
      await widget.offlineService.pushPendingPieceBatches(
        baseUrl: widget.apiService.config.baseUrl,
        authToken: widget.apiService.config.authToken,
        userName: widget.apiService.userName,
      );
      await widget.offlineService.pullPieceBatches(
        baseUrl: widget.apiService.config.baseUrl,
        authToken: widget.apiService.config.authToken,
        userName: widget.apiService.userName,
      );
      await _load();
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _isLoading = false;
        _errorMessage = 'تعذرت المزامنة. بقيت الدفعات محفوظة محليًا.';
      });
    }
  }

  Future<void> _showDetails(Map<String, dynamic> batch) async {
    var detail = batch;
    try {
      final batchId = batch['id']?.toString() ?? batch['Id']?.toString();
      if (batchId != null && batchId.isNotEmpty) {
        detail = await widget.apiService.fetchPieceBatch(
          customerId: widget.customer.id,
          batchId: batchId,
        );
      }
    } catch (_) {
      detail = batch;
    }

    if (!mounted) return;
    await showDialog<void>(
      context: context,
      barrierDismissible: false,
      builder: (_) {
        final size = MediaQuery.sizeOf(context);
        final narrow = size.width < 600;
        return AlertDialog(
          insetPadding: EdgeInsets.symmetric(
            horizontal: narrow ? 8 : 24,
            vertical: narrow ? 8 : 24,
          ),
          title: const Text('تفاصيل دفعة القطع'),
          content: SizedBox(
            width: narrow ? size.width - 16 : 620,
            height: narrow ? size.height - 32 : 480,
            child: _PieceBatchDetailView(detail: detail),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.of(context).pop(),
              child: const Text('إغلاق'),
            ),
          ],
        );
      },
    );
  }

  String _dateLabel(Map<String, dynamic> batch) {
    final value =
        batch['operationDate']?.toString() ??
        batch['OperationDate']?.toString();
    final date = DateTime.tryParse(value ?? '')?.toLocal();
    if (date == null) return '-';
    return '${date.year}-${date.month.toString().padLeft(2, '0')}-${date.day.toString().padLeft(2, '0')}';
  }

  String _numberLabel(dynamic value) {
    final number = (value as num?)?.toDouble();
    if (number == null) return '-';
    return number.toStringAsFixed(number % 1 == 0 ? 0 : 2);
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final size = MediaQuery.sizeOf(context);
    final narrow = size.width < 600;
    return AlertDialog(
      insetPadding: EdgeInsets.symmetric(horizontal: narrow ? 8 : 24, vertical: narrow ? 8 : 24),
      title: Text('دفعات القطع - ${widget.customer.name}'),
      content: SizedBox(
        width: narrow ? size.width - 16 : 760,
        height: narrow ? size.height - 32 : 620,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: [
                FilledButton.icon(
                  onPressed: _showCreate,
                  icon: const Icon(Icons.add_rounded),
                  label: const Text('إضافة دفعة قطع'),
                ),
                OutlinedButton.icon(
                  onPressed: _isLoading ? null : _syncNow,
                  icon: const Icon(Icons.sync_rounded),
                  label: const Text('مزامنة الآن'),
                ),
                IconButton(
                  tooltip: 'تحديث القائمة',
                  onPressed: _isLoading ? null : _load,
                  icon: const Icon(Icons.refresh_rounded),
                ),
              ],
            ),
            const SizedBox(height: 12),
            if (_errorMessage != null)
              Padding(
                padding: const EdgeInsets.only(bottom: 12),
                child: Text(
                  _errorMessage!,
                  style: TextStyle(color: theme.colorScheme.error),
                ),
              ),
            Expanded(
              child: _isLoading
                  ? const Center(child: CircularProgressIndicator())
                  : _batches.isEmpty
                  ? const Center(
                      child: Text('لا توجد دفعات قطع مسجلة لهذا العميل.'),
                    )
                  : ListView.separated(
                      itemCount: _batches.length,
                      separatorBuilder: (_, _) => const SizedBox(height: 8),
                      itemBuilder: (_, index) {
                        final batch = _batches[index];
                        final state =
                            batch['syncState']?.toString() ??
                            batch['status']?.toString() ??
                            'synced';
                        final stateLabel = _syncLabel(state);
                        final count =
                            (batch['pieceCount'] as num?)?.toInt() ??
                            (batch['PieceCount'] as num?)?.toInt() ??
                            0;
                        final unitPrice =
                            batch['appliedUnitPrice'] ??
                            batch['AppliedUnitPrice'];
                        final total =
                            batch['totalAmount'] ?? batch['TotalAmount'];
                        final currency =
                            batch['currency']?.toString() ??
                            batch['Currency']?.toString() ??
                            '';

                        return Card(
                          child: ListTile(
                            leading: const Icon(Icons.inventory_2_outlined),
                            title: Text('دفعة ${_dateLabel(batch)}'),
                            subtitle: Text(
                              'عدد القطع: $count  •  سعر القطعة: ${_numberLabel(unitPrice)} $currency  •  الإجمالي: ${_numberLabel(total)} $currency',
                            ),
                            trailing: _SyncStatusChip(
                              label: stateLabel,
                              state: state,
                            ),
                            onTap: () => _showDetails(batch),
                          ),
                        );
                      },
                    ),
            ),
          ],
        ),
      ),
      actions: [
        TextButton(
          onPressed: () => Navigator.of(context).pop(),
          child: const Text('إغلاق'),
        ),
      ],
    );
  }

  static String _syncLabel(String state) {
    switch (state.toLowerCase()) {
      case 'syncing':
        return 'تتم المزامنة';
      case 'synced':
      case 'posted':
      case 'created':
        return 'تمت المزامنة';
      case 'conflict':
        return 'تعارض';
      case 'failed':
        return 'فشل';
      case 'pending':
      default:
        return 'بانتظار المزامنة';
    }
  }
}

class _SyncStatusChip extends StatelessWidget {
  const _SyncStatusChip({required this.label, required this.state});

  final String label;
  final String state;

  @override
  Widget build(BuildContext context) {
    final colors = Theme.of(context).colorScheme;
    Color foreground;
    switch (state.toLowerCase()) {
      case 'conflict':
        foreground = colors.error;
        break;
      case 'failed':
        foreground = colors.error;
        break;
      case 'syncing':
        foreground = colors.primary;
        break;
      case 'synced':
      case 'posted':
      case 'created':
        foreground = colors.tertiary;
        break;
      default:
        foreground = colors.secondary;
    }

    return Chip(
      label: Text(label),
      labelStyle: TextStyle(color: foreground),
      side: BorderSide(color: foreground),
    );
  }
}

class _PieceBatchDetailView extends StatelessWidget {
  const _PieceBatchDetailView({required this.detail});

  final Map<String, dynamic> detail;

  @override
  Widget build(BuildContext context) {
    final piecesValue = detail['pieces'] ?? detail['Pieces'];
    final pieces = piecesValue is List
        ? piecesValue.whereType<Map<String, dynamic>>().toList(growable: false)
        : const <Map<String, dynamic>>[];

    final date = DateTime.tryParse(
      detail['operationDate']?.toString() ??
          detail['OperationDate']?.toString() ??
          '',
    );
    final count =
        (detail['pieceCount'] as num?)?.toInt() ??
        (detail['PieceCount'] as num?)?.toInt() ??
        pieces.length;
    final unitPrice =
        (detail['appliedUnitPrice'] as num?)?.toDouble() ??
        (detail['AppliedUnitPrice'] as num?)?.toDouble() ??
        0;
    final total =
        (detail['totalAmount'] as num?)?.toDouble() ??
        (detail['TotalAmount'] as num?)?.toDouble() ??
        unitPrice * count;

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Wrap(
          spacing: 12,
          runSpacing: 8,
          children: [
            Text(
              'التاريخ: ${date == null ? '-' : '${date.year}-${date.month.toString().padLeft(2, '0')}-${date.day.toString().padLeft(2, '0')}'}',
            ),
            Text('عدد القطع: $count'),
            Text(
              'سعر القطعة: ${unitPrice.toStringAsFixed(unitPrice % 1 == 0 ? 0 : 2)}',
            ),
            Text('الإجمالي: ${total.toStringAsFixed(total % 1 == 0 ? 0 : 2)}'),
          ],
        ),
        const SizedBox(height: 12),
        Expanded(
          child: pieces.isEmpty
              ? const Center(child: Text('لا توجد قطع ضمن هذه الدفعة.'))
              : ListView.separated(
                  itemCount: pieces.length,
                  separatorBuilder: (_, _) => const Divider(height: 1),
                  itemBuilder: (_, index) {
                    final piece = pieces[index];
                    final name =
                        piece['pieceName']?.toString() ??
                        piece['PieceName']?.toString() ??
                        '-';
                    final page =
                        piece['pageNumber']?.toString() ??
                        piece['PageNumber']?.toString() ??
                        '-';
                    return ListTile(
                      leading: CircleAvatar(child: Text('${index + 1}')),
                      title: Text(name),
                      subtitle: Text('رقم الصفحة: $page'),
                    );
                  },
                ),
        ),
      ],
    );
  }
}

class CustomerPieceVoiceReviewPanel extends StatelessWidget {
  const CustomerPieceVoiceReviewPanel({
    super.key,
    required this.controller,
    required this.actionLabel,
    required this.onApply,
    required this.onCancel,
  });

  final TextEditingController controller;
  final String actionLabel;
  final VoidCallback onApply;
  final VoidCallback onCancel;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return Container(
      margin: const EdgeInsets.only(bottom: 8),
      padding: const EdgeInsets.all(10),
      decoration: BoxDecoration(
        border: Border.all(color: theme.colorScheme.primary),
        borderRadius: BorderRadius.circular(8),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          TextField(
            controller: controller,
            decoration: const InputDecoration(
              labelText: 'مراجعة النص العربي المحول من الصوت',
            ),
            maxLines: 2,
          ),
          const SizedBox(height: 8),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: [
              FilledButton.icon(
                onPressed: onApply,
                icon: const Icon(Icons.check_rounded),
                label: Text(actionLabel),
              ),
              OutlinedButton(
                onPressed: onCancel,
                child: const Text('إلغاء النص'),
              ),
            ],
          ),
        ],
      ),
    );
  }
}

class _PieceDraft {
  _PieceDraft()
    : nameController = TextEditingController(),
      pageController = TextEditingController(),
      nameFocus = FocusNode(),
      pageFocus = FocusNode();

  final TextEditingController nameController;
  final TextEditingController pageController;
  final FocusNode nameFocus;
  PiecePageReviewStatus? aiStatus;
  final FocusNode pageFocus;

  void dispose() {
    nameController.dispose();
    pageController.dispose();
    nameFocus.dispose();
    pageFocus.dispose();
  }
}

class CustomerAddPieceBatchScreen extends StatefulWidget {
  const CustomerAddPieceBatchScreen({
    super.key,
    required this.customer,
    required this.apiService,
    required this.offlineService,
    required this.onSetMonthlyPrice,
    this.piecePageAnalysisService,
    this.cameraPicker,
  });

  final Customer customer;
  final CustomerApiService apiService;
  final CustomerPieceBatchOfflineService offlineService;
  final VoidCallback onSetMonthlyPrice;
  final CustomerPiecePageAnalysisService? piecePageAnalysisService;
  final Future<XFile?> Function()? cameraPicker;

  @override
  State<CustomerAddPieceBatchScreen> createState() =>
      _CustomerAddPieceBatchScreenState();
}

class _CustomerAddPieceBatchScreenState
    extends State<CustomerAddPieceBatchScreen> {
  final _notesController = TextEditingController();
  DateTime _operationDate = DateTime.now();
  double? _appliedUnitPrice;
  String _currency = '';
  String? _monthlyPriceId;
  bool _isLoadingPrice = true;
  bool _isSaving = false;
  bool _dirty = false;
  String? _errorMessage;
  final List<_PieceDraft> _pieces = [];
  late final CustomerPieceVoiceService _voiceService;
  final TextEditingController _voiceReviewController = TextEditingController();
  bool _voiceInitialized = false;
  int? _activeVoicePieceIndex;
  _PieceVoiceField? _activeVoiceField;
  int? _voiceReviewPieceIndex;
  _PieceVoiceField? _voiceReviewField;
  _PieceVoiceUiState _voiceUiState = _PieceVoiceUiState.idle;
  String? _voiceMessage;
  late final CustomerPiecePageAnalysisService _piecePageAnalysisService;
  bool _isAnalyzingPage = false;
  String? _cameraMessage;

  @override
  void initState() {
    super.initState();
    _voiceService = CustomerPieceVoiceService();
    _piecePageAnalysisService = widget.piecePageAnalysisService ??
        CustomerPiecePageAnalysisService(
          config: widget.apiService.config,
          client: widget.apiService.client,
        );
    _pieces.add(_PieceDraft());
    _loadPrice();
  }

  @override
  void dispose() {
    if (_voiceService.isListening) {
      _voiceService.cancel();
    }
    _notesController.dispose();
    _voiceReviewController.dispose();
    for (final piece in _pieces) {
      piece.dispose();
    }
    super.dispose();
  }

  void _markDirty() {
    if (!_dirty) {
      setState(() => _dirty = true);
    }
  }

  Future<void> _loadPrice() async {
    setState(() {
      _isLoadingPrice = true;
      _errorMessage = null;
      _appliedUnitPrice = null;
      _monthlyPriceId = null;
    });

    try {
      final prices = await widget.apiService.fetchMonthlyPrices(
        customerId: widget.customer.id,
      );
      final matching = prices
          .where((price) {
            final year =
                (price['year'] as num?)?.toInt() ??
                (price['Year'] as num?)?.toInt();
            final month =
                (price['month'] as num?)?.toInt() ??
                (price['Month'] as num?)?.toInt();
            return year == _operationDate.year && month == _operationDate.month;
          })
          .toList(growable: false);

      if (matching.isNotEmpty) {
        final price = matching.first;
        final amount =
            (price['monthlyRate'] as num?)?.toDouble() ??
            (price['MonthlyRate'] as num?)?.toDouble();
        if (!mounted) return;
        setState(() {
          _appliedUnitPrice = amount;
          _currency =
              price['currency']?.toString() ??
              price['Currency']?.toString() ??
              '';
          _monthlyPriceId = price['id']?.toString() ?? price['Id']?.toString();
          _isLoadingPrice = false;
        });
        return;
      }

      await _loadLocalPrice();
    } catch (_) {
      await _loadLocalPrice();
    }
  }

  Future<void> _loadLocalPrice() async {
    try {
      final store = LocalSqliteStore(
        databasePath: 'yasin_workshop_customer_local.db',
      );
      final prices = await store.getLocalCustomerMonthlyPrices();
      await store.close();
      final matching = prices
          .where((price) {
            return price.customerId == widget.customer.id &&
                price.year == _operationDate.year &&
                price.month == _operationDate.month;
          })
          .toList(growable: false);

      if (!mounted) return;
      if (matching.isNotEmpty) {
        setState(() {
          _appliedUnitPrice = matching.first.monthlyRate;
          _currency = matching.first.currency;
          _monthlyPriceId = matching.first.idempotencyKey;
          _isLoadingPrice = false;
        });
      } else {
        setState(() {
          _appliedUnitPrice = null;
          _isLoadingPrice = false;
        });
      }
    } catch (_) {
      if (!mounted) return;
      setState(() {
        _appliedUnitPrice = null;
        _isLoadingPrice = false;
      });
    }
  }

  void _onVoiceStatus(String status) {
    if (!mounted) return;

    if (status == 'listening') {
      setState(() {
        _voiceUiState = _PieceVoiceUiState.listening;
        _voiceMessage = 'جاري الاستماع العربية الواضحة…';
      });
      return;
    }

    if (status == 'notListening' || status == 'done') {
      setState(() {
        if (_voiceUiState != _PieceVoiceUiState.error &&
            _voiceReviewController.text.trim().isEmpty) {
          _voiceUiState = _PieceVoiceUiState.converting;
          _voiceMessage = 'جارٍ مراجعة النص المحول إلى نص صوتي.';
        }
      });
    }
  }

  void _onVoiceError(SpeechRecognitionError error) {
    if (!mounted) return;
    setState(() {
      _voiceUiState = _PieceVoiceUiState.error;
      _voiceMessage = CustomerPieceVoiceService.mapRecognitionError(error);
    });
  }

  Future<bool> _ensureVoiceAvailable() async {
    if (_voiceInitialized) {
      return true;
    }

    setState(() {
      _voiceUiState = _PieceVoiceUiState.converting;
      _voiceMessage = 'جارٍ التحقق من الميكروفون والتعرف العربي…';
    });

    final result = await _voiceService.initialize(
      onStatus: _onVoiceStatus,
      onError: _onVoiceError,
    );

    if (!mounted) return false;

    setState(() {
      if (result.support == CustomerPieceVoiceSupport.supported) {
        _voiceInitialized = true;
        _voiceUiState = _PieceVoiceUiState.idle;
        _voiceMessage = 'الصوت العربي متاح وقد يحتاج إلى اتصال بالإنترنت حسب خدمة الجهاز. الإدخال اليدوي يعمل دائمًا.';
        return;
      }

      _voiceInitialized = false;
      _voiceUiState =
          result.support == CustomerPieceVoiceSupport.permissionDenied
          ? _PieceVoiceUiState.error
          : result.support == CustomerPieceVoiceSupport.unsupportedPlatform
          ? _PieceVoiceUiState.unavailable
          : _PieceVoiceUiState.error;
      _voiceMessage = result.message;
    });

    return result.support == CustomerPieceVoiceSupport.supported;
  }

  void _onVoiceResult(SpeechRecognitionResult result) {
    if (!mounted) return;

    final text = result.recognizedWords.trim();
    if (text.isEmpty) return;

    setState(() {
      _voiceReviewPieceIndex = _activeVoicePieceIndex;
      _voiceReviewField = _activeVoiceField;
      _voiceReviewController.text = text;
      _voiceUiState = result.finalResult
          ? _PieceVoiceUiState.idle
          : _PieceVoiceUiState.listening;
      _voiceMessage = result.finalResult
          ? 'تم تحويل الصوت إلى نص. راجعه وعدّله ثم اعتمد النص للحقل المحدد.'
          : 'جارٍ تحويل الصوت… راجع النص جزئيًا ولن يُحفظ قبل الاعتماد.';
    });
  }

  Future<void> _toggleVoice(int index, _PieceVoiceField field) async {
    if (_isSaving) return;

    if (_voiceService.isListening &&
        _activeVoicePieceIndex == index &&
        _activeVoiceField == field) {
      await _voiceService.stop();
      if (!mounted) return;
      setState(() {
        _voiceUiState = _PieceVoiceUiState.idle;
        _voiceMessage = 'تم إيقاف الاستماع. راجع أي نص صوتي قبل الاعتماد.';
      });
      return;
    }

    if (_voiceService.isListening) {
      await _voiceService.stop();
    }

    setState(() {
      _activeVoicePieceIndex = index;
      _activeVoiceField = field;
      _voiceReviewController.clear();
      _voiceUiState = _PieceVoiceUiState.converting;
      _voiceMessage = 'جارٍ تهيئة الإدخال الصوتي العربي…';
    });

    final available = await _ensureVoiceAvailable();
    if (!available || !mounted) return;

    setState(() {
      _voiceUiState = _PieceVoiceUiState.listening;
      _voiceMessage = 'جاري الاستماع العربية الواضحة… لا يفتح الحفظ تلقائيًا.';
    });

    final started = await _voiceService.startListening(
      onResult: _onVoiceResult,
    );

    if (!started && mounted) {
      setState(() {
        _voiceUiState = _PieceVoiceUiState.error;
        _voiceMessage = 'تعذر بدء الاستماع. لم تفقد القطع المدخلة؛ يمكنك الإدخال يدويًا أو المحاولة مرة أخرى.';
      });
    }
  }

  void _applyVoiceReview() {
    final text = _voiceReviewController.text.trim();
    final pieceIndex = _voiceReviewPieceIndex;
    final field = _voiceReviewField;
    if (text.isEmpty || pieceIndex == null || pieceIndex >= _pieces.length) {
      setState(() {
        _voiceUiState = _PieceVoiceUiState.error;
        _voiceMessage = 'لا يوجد نص صوتي جاهز للاعتماد.';
      });
      return;
    }

    setState(() {
      if (field == _PieceVoiceField.name) {
        _pieces[pieceIndex].nameController.text = text;
      } else if (field == _PieceVoiceField.page) {
        _pieces[pieceIndex].pageController.text = text;
      }
      _dirty = true;
      _voiceReviewController.clear();
      _voiceReviewPieceIndex = null;
      _voiceReviewField = null;
      _voiceUiState = _PieceVoiceUiState.idle;
      _voiceMessage = 'تم اعتماد النص في الحقل المحدد بعد المراجعة.';
    });
  }

  void _cancelVoiceReview() {
    setState(() {
      _voiceReviewController.clear();
      _voiceReviewPieceIndex = null;
      _voiceReviewField = null;
      _voiceUiState = _PieceVoiceUiState.idle;
      _voiceMessage = 'تم إلغاء النص الصوتي دون تغيير بقية القطع.';
    });
  }

  void _addPiece({bool requestFocus = true}) {
    setState(() {
      final piece = _PieceDraft();
      _pieces.add(piece);
      if (requestFocus) {
        WidgetsBinding.instance.addPostFrameCallback((_) {
          piece.nameFocus.requestFocus();
        });
      }
      _dirty = true;
    });
  }

  Future<_CameraPreviewAction?> _showCameraPreview(XFile image) async {
    if (!mounted) return null;

    return showDialog<_CameraPreviewAction>(
      context: context,
      barrierDismissible: false,
      builder: (dialogContext) {
        return AlertDialog(
          title: const Text('معاينة صورة الدفتر'),
          content: SizedBox(
            width: 720,
            height: 520,
            child: FutureBuilder<Uint8List>(
              future: image.readAsBytes(),
              builder: (context, snapshot) {
                if (snapshot.hasError) {
                  return const Center(child: Text('تعذر عرض الصورة مؤقتًا.'));
                }
                if (!snapshot.hasData) {
                  return const Center(child: CircularProgressIndicator());
                }
                return InteractiveViewer(
                  minScale: 0.8,
                  maxScale: 4,
                  child: Image.memory(
                    snapshot.data!,
                    fit: BoxFit.contain,
                  ),
                );
              },
            ),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.of(dialogContext).pop(
                _CameraPreviewAction.cancel,
              ),
              child: const Text('إلغاء'),
            ),
            OutlinedButton.icon(
              onPressed: () => Navigator.of(dialogContext).pop(
                _CameraPreviewAction.retake,
              ),
              icon: const Icon(Icons.camera_alt_outlined),
              label: const Text('إعادة التصوير'),
            ),
            FilledButton.icon(
              onPressed: () => Navigator.of(dialogContext).pop(
                _CameraPreviewAction.use,
              ),
              icon: const Icon(Icons.check_rounded),
              label: const Text('استخدام الصورة'),
            ),
          ],
        );
      },
    );
  }

  Future<void> _deleteTemporaryImage(XFile image) async {
    try {
      if (image.path.isNotEmpty) {
        await File(image.path).delete();
      }
    } catch (_) {}
  }

  Future<void> _captureAndAnalyzePage() async {
    if (_isSaving || _isAnalyzingPage) return;

    setState(() {
      _cameraMessage = null;
    });

    while (mounted) {
      XFile? image;
      try {
        image = await (widget.cameraPicker?.call() ??
            ImagePicker().pickImage(
              source: ImageSource.camera,
              maxWidth: 3000,
              maxHeight: 3000,
              imageQuality: 85,
            ));
      } catch (_) {
        if (!mounted) return;
        setState(() {
          _cameraMessage = 'تعذر فتح الكاميرا. يمكنك الإدخال يدويًا.';
        });
        return;
      }

      if (image == null) return;

      final action = await _showCameraPreview(image);
      if (action == null || action == _CameraPreviewAction.cancel) {
        await _deleteTemporaryImage(image);
        return;
      }

      if (action == _CameraPreviewAction.retake) {
        await _deleteTemporaryImage(image);
        continue;
      }

      await _analyzeCapturedPage(image);
      return;
    }
  }

  Future<void> _analyzeCapturedPage(XFile image) async {
    setState(() {
      _isAnalyzingPage = true;
      _cameraMessage = 'جارٍ تحليل صورة الدفتر واستخراج الاسم ورقم الصفحة فقط…';
    });

    try {
      final result = await _piecePageAnalysisService.analyzeImage(
        customerId: widget.customer.id,
        image: image,
      );

      if (!mounted) return;
      setState(() {
        if (_pieces.length == 1 &&
            _pieces.first.nameController.text.trim().isEmpty &&
            _pieces.first.pageController.text.trim().isEmpty) {
          final blank = _pieces.removeAt(0);
          blank.dispose();
        }

        for (final row in result.rows) {
          final piece = _PieceDraft()
            ..nameController.text = row.name
            ..pageController.text = row.pageNumber
            ..aiStatus = row.status;
          _pieces.add(piece);
        }

        _dirty = true;
        _cameraMessage = result.rows.isEmpty
            ? 'لم يتم العثور على صفوف واضحة في الصورة. راجع الصورة وأضف صفحة أخرى أو أدخل القطع يدويًا.'
            : 'تمت إضافة ${result.rows.length} صفًا إلى المسودة للمراجعة فقط.';
      });
    } catch (error) {
      if (!mounted) return;
      setState(() {
        if (error is PiecePageAnalysisException) {
          _cameraMessage = error.message;
        } else {
          _cameraMessage = 'تعذر تحليل الصورة حاليًا. لم تتغير مسودة القطع.';
        }
      });
    } finally {
      await _deleteTemporaryImage(image);
      if (mounted) {
        setState(() {
          _isAnalyzingPage = false;
        });
      }
    }
  }

  void _onPieceFieldChanged(int index) {
    _markDirty();
    final piece = _pieces[index];
    if (piece.aiStatus != null &&
        piece.aiStatus != PiecePageReviewStatus.clear &&
        piece.nameController.text.trim().isNotEmpty &&
        piece.pageController.text.trim().isNotEmpty) {
      setState(() {
        piece.aiStatus = null;
      });
    }
  }

  void _removePiece(int index) {
    if (_pieces.length == 1) {
      _pieces[index].nameController.clear();
      _pieces[index].pageController.clear();
      _markDirty();
      return;
    }

    setState(() {
      final removed = _pieces.removeAt(index);
      removed.dispose();
      _dirty = true;
    });
  }

  Future<void> _pickDate() async {
    final date = await showDatePicker(
      context: context,
      initialDate: _operationDate,
      firstDate: DateTime(1900),
      lastDate: DateTime(2100),
    );
    if (date == null) return;

    setState(() {
      _operationDate = date;
      _dirty = true;
    });
    await _loadPrice();
  }

  Future<void> _tryClose() async {
    if (!_dirty) {
      Navigator.of(context).pop();
      return;
    }

    final discard = await showDialog<bool>(
      context: context,
      barrierDismissible: false,
      builder: (_) => AlertDialog(
        title: const Text('مسودة دفعة قطع غير محفوظة'),
        content: const Text(
          'سيتم فقدان القطع التي أدخلتها ولم يتم اعتمادها. هل تريد التخلص من المسودة؟',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.of(context).pop(false),
            child: const Text('متابعة الإدخال'),
          ),
          FilledButton(
            onPressed: () => Navigator.of(context).pop(true),
            child: const Text('التخلص من المسودة'),
          ),
        ],
      ),
    );

    if (discard == true && mounted) {
      Navigator.of(context).pop();
    }
  }

  Future<void> _save() async {
    if (_isSaving) return;

    final normalizedPieces = _pieces
        .map(
          (piece) => <String, dynamic>{
            'pieceId': _newGuid(),
            'pieceName': piece.nameController.text.trim(),
            'pageNumber': piece.pageController.text.trim(),
          },
        )
        .where(
          (piece) =>
              piece['pieceName'].toString().isNotEmpty ||
              piece['pageNumber'].toString().isNotEmpty,
        )
        .toList(growable: false);

    if (normalizedPieces.isEmpty) {
      setState(
        () => _errorMessage = 'أدخل قطعة واحدة على الأقل بالاسم ورقم الصفحة.',
      );
      return;
    }

    for (var index = 0; index < normalizedPieces.length; index++) {
      if (normalizedPieces[index]['pieceName'].toString().isEmpty ||
          normalizedPieces[index]['pageNumber'].toString().isEmpty) {
        setState(() {
          _errorMessage =
              'يجب إدخال اسم القطعة ورقم الصفحة في الصف ${index + 1}.';
        });
        return;
      }
    }

    if (_appliedUnitPrice == null) {
      setState(() {
        _errorMessage = 'سعر قطعة العميل لهذا الشهر غير محدد. حدد سعر الشهر قبل حفظ الدفعة.';
      });
      return;
    }

    setState(() {
      _isSaving = true;
      _errorMessage = null;
    });

    final batchId = _newGuid();
    final idempotencyKey =
        'customer-piece-batch-${widget.customer.id}-$batchId';

    try {
      final response = await widget.apiService.createPieceBatch(
        customerId: widget.customer.id,
        batchId: batchId,
        idempotencyKey: idempotencyKey,
        operationDate: _operationDate,
        pieces: normalizedPieces,
      );

      if (!mounted) return;
      final serverAppliedPrice =
          (response['AppliedUnitPrice'] as num?)?.toDouble() ??
          (response['appliedUnitPrice'] as num?)?.toDouble() ??
          _appliedUnitPrice!;
      final serverPieces = response['Pieces'] is List
          ? response['Pieces'] as List
          : const [];

      final piecesToSave = normalizedPieces
          .map((piece) {
            Map<String, dynamic>? serverPiece;
            for (final value
                in serverPieces.whereType<Map<String, dynamic>>()) {
              final page =
                  value['PageNumber']?.toString() ??
                  value['pageNumber']?.toString();
              if (page == piece['pageNumber'].toString()) {
                serverPiece = value;
                break;
              }
            }
            return <String, dynamic>{
              'pieceId':
                  serverPiece?['Id']?.toString() ??
                  serverPiece?['id']?.toString() ??
                  piece['pieceId'],
              'pieceName': piece['pieceName'],
              'pageNumber': piece['pageNumber'],
            };
          })
          .toList(growable: false);

      await widget.offlineService.savePieceBatchSynced(
        batchId:
            response['Id']?.toString() ?? response['id']?.toString() ?? batchId,
        customerId: widget.customer.id,
        idempotencyKey: idempotencyKey,
        operationDate: _operationDate,
        appliedUnitPrice: serverAppliedPrice,
        currency:
            response['Currency']?.toString() ??
            response['currency']?.toString() ??
            _currency,
        pieces: piecesToSave,
        monthlyPriceId: _monthlyPriceId,
        notes: _notesController.text.trim(),
        createdBy:
            response['CreatedBy']?.toString() ??
            response['createdBy']?.toString() ??
            'online',
      );

      if (!mounted) return;
      Navigator.of(context).pop(true);
    } catch (error) {
      final text = error.toString();
      if (text.contains('سعر قطعة العميل') ||
          text.toLowerCase().contains('monthly-price-missing')) {
        if (!mounted) return;
        setState(() {
          _isSaving = false;
          _errorMessage = 'سعر قطعة العميل لهذا الشهر غير محدد. حدد سعر الشهر قبل حفظ الدفعة.';
        });
        return;
      }

      if (!isNetworkSaveError(error)) {
        if (!mounted) return;
        setState(() {
          _isSaving = false;
          _errorMessage = error is OperationalApiException
              ? error.message
              : 'تعذر اعتماد دفعة القطع في الخادم.';
        });
        return;
      }

      try {
        await widget.offlineService.savePieceBatchOffline(
          customerId: widget.customer.id,
          operationDate: _operationDate,
          appliedUnitPrice: _appliedUnitPrice!,
          currency: _currency,
          monthlyPriceId: _monthlyPriceId,
          notes: _notesController.text.trim(),
          pieces: normalizedPieces,
        );
        if (!mounted) return;
        Navigator.of(context).pop(false);
      } catch (_) {
        if (!mounted) return;
        setState(() {
          _isSaving = false;
          _errorMessage =
              'تعذر الحفظ محليًا. لم تفقد مسودة الإدخال؛ حاول مرة أخرى.';
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final count = _pieces
        .where(
          (piece) =>
              piece.nameController.text.trim().isNotEmpty &&
              piece.pageController.text.trim().isNotEmpty,
        )
        .length;
    final total = _appliedUnitPrice == null ? null : _appliedUnitPrice! * count;
    final canUseCamera = Platform.isAndroid || widget.cameraPicker != null;

    return Scaffold(
        appBar: AppBar(
          title: Text('إضافة دفعة قطع للعميل - ${widget.customer.name}'),
          leading: IconButton(
            tooltip: 'رجوع',
            onPressed: _tryClose,
            icon: const Icon(Icons.arrow_back_rounded),
          ),
          actions: [
            TextButton.icon(
              onPressed: _isSaving || _appliedUnitPrice == null ? null : _save,
              icon: _isSaving
                  ? const SizedBox.square(
                      dimension: 18,
                      child: CircularProgressIndicator(strokeWidth: 2),
                    )
                  : const Icon(Icons.save_rounded),
              label: Text(_isSaving ? 'جارٍ الاعتماد...' : 'اعتماد الدفعة'),
            ),
          ],
        ),
        body: SafeArea(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              LayoutBuilder(
                builder: (context, constraints) {
                  final dateButton = OutlinedButton.icon(
                    onPressed: _isSaving ? null : _pickDate,
                    icon: const Icon(Icons.calendar_month_rounded),
                    label: Text(
                      '${_operationDate.year}-${_operationDate.month.toString().padLeft(2, '0')}-${_operationDate.day.toString().padLeft(2, '0')}',
                    ),
                  );

                  if (constraints.maxWidth < 560) {
                    return Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        dateButton,
                        const SizedBox(height: 8),
                        TextField(
                          controller: _notesController,
                          onChanged: (_) => _markDirty(),
                          decoration: const InputDecoration(
                            labelText: 'ملاحظات اختيارية',
                          ),
                        ),
                      ],
                    );
                  }

                  return Row(
                    children: [
                      Expanded(child: dateButton),
                      const SizedBox(width: 12),
                      Expanded(
                        child: TextField(
                          controller: _notesController,
                          onChanged: (_) => _markDirty(),
                          decoration: const InputDecoration(
                            labelText: 'ملاحظات اختيارية',
                          ),
                        ),
                      ),
                    ],
                  );
                },
              ),
              const SizedBox(height: 12),
              if (_isLoadingPrice)
                const LinearProgressIndicator()
              else if (_appliedUnitPrice == null)
                Container(
                  padding: const EdgeInsets.all(12),
                  decoration: BoxDecoration(
                    border: Border.all(color: theme.colorScheme.error),
                    borderRadius: BorderRadius.circular(8),
                  ),
                  child: Row(
                    children: [
                      Expanded(
                        child: Text(
                          'سعر قطعة العميل لهذا الشهر غير محدد. لا يمكن حفظ الدفعة بسعر مجهول.',
                          style: TextStyle(color: theme.colorScheme.error),
                        ),
                      ),
                      const SizedBox(width: 8),
                      OutlinedButton(
                        onPressed: widget.onSetMonthlyPrice,
                        child: const Text('إعداد سعر القطعة للشهر'),
                      ),
                    ],
                  ),
                )
              else
                Wrap(
                  spacing: 16,
                  runSpacing: 8,
                  children: [
                    Text('عدد القطع: $count'),
                    Text(
                      'سعر القطعة لهذا الشهر: ${_appliedUnitPrice!.toStringAsFixed(_appliedUnitPrice! % 1 == 0 ? 0 : 2)} $_currency',
                    ),
                    Text(
                      'إجمالي الدفعة: ${total == null ? '-' : total.toStringAsFixed(total % 1 == 0 ? 0 : 2)} $_currency',
                    ),
                  ],
                ),
              const SizedBox(height: 12),
              Align(
                alignment: AlignmentDirectional.centerStart,
                child: OutlinedButton.icon(
                  onPressed: !canUseCamera || _isSaving || _isAnalyzingPage
                      ? null
                      : _captureAndAnalyzePage,
                  icon: _isAnalyzingPage
                      ? const SizedBox.square(
                          dimension: 18,
                          child: CircularProgressIndicator(strokeWidth: 2),
                        )
                      : const Icon(Icons.camera_alt_rounded),
                  label: Text(
                    _isAnalyzingPage
                        ? 'جارٍ التحليل…'
                        : 'قراءة الدفتر بالكاميرا',
                  ),
                ),
              ),
              if (!canUseCamera)
                const Padding(
                  padding: EdgeInsets.only(top: 6),
                  child: Text('قراءة الدفتر بالكاميرا متاحة حاليًا من أجهزة Android.'),
                ),
              if (_cameraMessage != null)
                Container(
                  width: double.infinity,
                  margin: const EdgeInsets.only(top: 8),
                  padding: const EdgeInsets.all(10),
                  decoration: BoxDecoration(
                    border: Border.all(
                      color: _cameraMessage == 'GEMINI_API_KEY_REQUIRED'
                          ? theme.colorScheme.error
                          : theme.colorScheme.outline,
                    ),
                    borderRadius: BorderRadius.circular(8),
                  ),
                  child: Text(_cameraMessage!),
                ),
              if (_errorMessage != null)
                Padding(
                  padding: const EdgeInsets.only(bottom: 8),
                  child: Text(
                    _errorMessage!,
                    style: TextStyle(color: theme.colorScheme.error),
                  ),
                ),
              if (_voiceMessage != null)
                Container(
                  width: double.infinity,
                  margin: const EdgeInsets.only(bottom: 8),
                  padding: const EdgeInsets.all(10),
                  decoration: BoxDecoration(
                    border: Border.all(
                      color: _voiceUiState == _PieceVoiceUiState.error
                          ? theme.colorScheme.error
                          : theme.colorScheme.outline,
                    ),
                    borderRadius: BorderRadius.circular(8),
                  ),
                  child: Row(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Icon(
                        _voiceUiState == _PieceVoiceUiState.listening
                            ? Icons.mic_rounded
                            : _voiceUiState == _PieceVoiceUiState.error
                            ? Icons.error_outline_rounded
                            : Icons.record_voice_over_outlined,
                        color: _voiceUiState == _PieceVoiceUiState.error
                            ? theme.colorScheme.error
                            : theme.colorScheme.primary,
                      ),
                      const SizedBox(width: 8),
                      Expanded(child: Text(_voiceMessage!)),
                    ],
                  ),
                ),
              if (_voiceReviewPieceIndex != null)
                CustomerPieceVoiceReviewPanel(
                  controller: _voiceReviewController,
                  actionLabel: _voiceReviewField == _PieceVoiceField.name
                      ? 'اعتماد للاسم'
                      : 'اعتماد لرقم الصفحة',
                  onApply: _applyVoiceReview,
                  onCancel: _cancelVoiceReview,
                ),
              Expanded(
                child: ListView.separated(
                  itemCount: _pieces.length,
                  separatorBuilder: (_, _) => const SizedBox(height: 8),
                  itemBuilder: (context, index) {
                    final piece = _pieces[index];
                    return LayoutBuilder(
                      builder: (context, constraints) {
                        final nameField = TextField(
                          controller: piece.nameController,
                          focusNode: piece.nameFocus,
                          textInputAction: TextInputAction.next,
                          maxLength: 512,
                          onChanged: (_) => _onPieceFieldChanged(index),
                          onSubmitted: (_) => piece.pageFocus.requestFocus(),
                          decoration: InputDecoration(
                            labelText: 'اسم القطعة',
                            suffixIcon: _buildVoiceMicButton(
                              index,
                              _PieceVoiceField.name,
                              'إدخال اسم القطعة بالصوت العربي',
                            ),
                          ),
                        );
                        final pageField = TextField(
                          controller: piece.pageController,
                          focusNode: piece.pageFocus,
                          textInputAction: TextInputAction.next,
                          maxLength: 128,
                          onChanged: (_) => _onPieceFieldChanged(index),
                          onSubmitted: (_) {
                            if (index == _pieces.length - 1) {
                              _addPiece();
                            } else {
                              _pieces[index + 1].nameFocus.requestFocus();
                            }
                          },
                          decoration: InputDecoration(
                            labelText: 'رقم الصفحة',
                            suffixIcon: _buildVoiceMicButton(
                              index,
                              _PieceVoiceField.page,
                              'إدخال رقم الصفحة بالصوت العربي',
                            ),
                          ),
                        );

                        final fields = constraints.maxWidth < 560
                            ? Column(
                                crossAxisAlignment: CrossAxisAlignment.stretch,
                                children: [
                                  nameField,
                                  const SizedBox(height: 8),
                                  pageField,
                                ],
                              )
                            : Row(
                                children: [
                                  Expanded(flex: 3, child: nameField),
                                  const SizedBox(width: 12),
                                  Expanded(flex: 2, child: pageField),
                                ],
                              );

                        final status = piece.aiStatus;
                        Widget reviewFields = fields;
                        if (status == PiecePageReviewStatus.review ||
                            status == PiecePageReviewStatus.uncertain) {
                          final uncertain = status == PiecePageReviewStatus.uncertain;
                          final statusColor = uncertain
                              ? theme.colorScheme.error
                              : Colors.amber.shade700;
                          reviewFields = Container(
                            width: double.infinity,
                            padding: const EdgeInsets.all(8),
                            decoration: BoxDecoration(
                              color: uncertain
                                  ? theme.colorScheme.errorContainer
                                  : Colors.amber.shade50,
                              border: Border.all(color: statusColor, width: 1.5),
                              borderRadius: BorderRadius.circular(8),
                            ),
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.stretch,
                              children: [
                                Row(
                                  children: [
                                    Icon(
                                      uncertain
                                          ? Icons.warning_amber_rounded
                                          : Icons.help_outline_rounded,
                                      color: statusColor,
                                      size: 20,
                                    ),
                                    const SizedBox(width: 6),
                                    Expanded(
                                      child: Text(
                                        uncertain
                                            ? 'قراءة شديدة الشك تحتاج مراجعة'
                                            : 'قراءة تحتاج مراجعة',
                                        style: TextStyle(
                                          color: statusColor,
                                          fontWeight: FontWeight.w600,
                                        ),
                                      ),
                                    ),
                                  ],
                                ),
                                const SizedBox(height: 8),
                                fields,
                              ],
                            ),
                          );
                        }

                        return Row(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Expanded(child: reviewFields),
                            IconButton(
                              tooltip: 'حذف الصف',
                              onPressed: () => _removePiece(index),
                              icon: const Icon(Icons.delete_outline_rounded),
                            ),
                          ],
                        );
                      },
                    );
                  },
                ),
              ),
              const SizedBox(height: 8),
              Align(
                alignment: AlignmentDirectional.centerStart,
                child: OutlinedButton.icon(
                  onPressed: _isSaving ? null : () => _addPiece(),
                  icon: const Icon(Icons.add_rounded),
                  label: const Text('إضافة قطعة'),
                ),
              ),
            ],
          ),
        ),
      );
  }

  Widget _buildVoiceMicButton(
    int index,
    _PieceVoiceField field,
    String tooltip,
  ) {
    final active =
        _activeVoicePieceIndex == index && _activeVoiceField == field;
    final listening = active && _voiceUiState == _PieceVoiceUiState.listening;

    return SizedBox(
      width: 48,
      height: 48,
      child: IconButton(
        tooltip: listening ? 'إيقاف الاستماع الصوتي' : tooltip,
        onPressed: _isSaving ? null : () => _toggleVoice(index, field),
        icon: Icon(
          listening ? Icons.stop_circle_outlined : Icons.mic_rounded,
          color: listening ? Theme.of(context).colorScheme.error : null,
        ),
      ),
    );
  }

  static String _newGuid() {
    final random = Random.secure();
    final values = List<int>.generate(16, (_) => random.nextInt(256));
    values[6] = (values[6] & 0x0F) | 0x40;
    values[8] = (values[8] & 0x3F) | 0x80;
    final hex = values
        .map((value) => value.toRadixString(16).padLeft(2, '0'))
        .join();
    return '${hex.substring(0, 8)}-${hex.substring(8, 12)}-${hex.substring(12, 16)}-${hex.substring(16, 20)}-${hex.substring(20)}';
  }
}
