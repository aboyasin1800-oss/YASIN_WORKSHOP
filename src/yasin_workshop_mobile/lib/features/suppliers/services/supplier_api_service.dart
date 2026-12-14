import 'dart:convert';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

import '../../../core/app_config.dart';
import '../../../core/operational_api_error.dart';
import '../models/supplier.dart';

class SupplierApiService {
  SupplierApiService({
    required this.config,
    http.Client? client,
    String? userName,
  })  : client = client ?? http.Client(),
        userName = userName ?? config.defaultUserName;

  final AppConfig config;
  final http.Client client;
  final String userName;

  Map<String, String> get _headers => config.authHeaders;

  Future<List<Supplier>> fetchSuppliers({
    String? search,
    String? status,
    String? type,
  }) async {
    final baseUri = Uri.parse('${config.baseUrl}/api/suppliers');
    final hasFilters = (search != null && search.trim().isNotEmpty) ||
        (status != null && status.trim().isNotEmpty) ||
        (type != null && type.trim().isNotEmpty);
    final uri = hasFilters
        ? baseUri.replace(
            queryParameters: {
              if (search != null && search.trim().isNotEmpty)
                'search': search.trim(),
              if (status != null && status.trim().isNotEmpty)
                'status': status.trim(),
              if (type != null && type.trim().isNotEmpty) 'type': type.trim(),
            },
          )
        : baseUri;
    final response = await client
        .get(uri, headers: _headers)
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);

    final decoded = jsonDecode(response.body);
    if (decoded is! List) {
      throw const OperationalApiException(500, 'استجابة الموردين غير صالحة.');
    }
    return decoded
        .whereType<Map<String, dynamic>>()
        .map(Supplier.fromJson)
        .toList(growable: false);
  }

  Future<Supplier> fetchSupplier(String id) async {
    final response = await client
        .get(
          Uri.parse('${config.baseUrl}/api/suppliers/$id'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const OperationalApiException(500, 'استجابة تفاصيل المورد غير صالحة.');
    }
    return Supplier.fromJson(decoded);
  }

  Future<Supplier> createSupplier(SupplierDraft draft) async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/suppliers'),
          headers: _headers,
          body: jsonEncode(draft.toJson()),
        )
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const OperationalApiException(500, 'استجابة إنشاء المورد غير صالحة.');
    }
    return Supplier.fromJson(decoded);
  }

  Future<Supplier> updateSupplier(String id, SupplierDraft draft) async {
    final response = await client
        .patch(
          Uri.parse('${config.baseUrl}/api/suppliers/$id'),
          headers: _headers,
          body: jsonEncode(draft.toJson()),
        )
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const OperationalApiException(500, 'استجابة تحديث المورد غير صالحة.');
    }
    return Supplier.fromJson(decoded);
  }

  Future<List<Map<String, dynamic>>> fetchInvoices(String supplierId) async {
    final response = await client
        .get(
          Uri.parse('${config.baseUrl}/api/suppliers/$supplierId/invoices'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);

    final decoded = jsonDecode(response.body);
    if (decoded is! List) {
      throw const OperationalApiException(500, 'استجابة فواتير المورد غير صالحة.');
    }
    return decoded.whereType<Map<String, dynamic>>().toList(growable: false);
  }

  Future<Map<String, dynamic>> createInvoice({
    required String supplierId,
    required String invoiceNumber,
    required DateTime operationDate,
    required String currency,
    required List<Map<String, dynamic>> lines,
    String? reference,
    String? notes,
    required String idempotencyKey,
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/suppliers/$supplierId/invoices'),
          headers: {..._headers, 'Idempotency-Key': idempotencyKey},
          body: jsonEncode({
            'InvoiceNumber': invoiceNumber,
            'OperationDate': operationDate.toUtc().toIso8601String(),
            'Currency': currency,
            'Lines': lines,
            'Reference': reference,
            'Notes': notes,
            'IdempotencyKey': idempotencyKey,
          }),
        )
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const OperationalApiException(500, 'استجابة إنشاء فاتورة المورد غير صالحة.');
    }
    return decoded;
  }

  Future<List<Map<String, dynamic>>> fetchPayments(String supplierId) async {
    final response = await client
        .get(
          Uri.parse('${config.baseUrl}/api/suppliers/$supplierId/payments'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);

    final decoded = jsonDecode(response.body);
    if (decoded is! List) {
      throw const OperationalApiException(500, 'استجابة دفعات المورد غير صالحة.');
    }
    return decoded.whereType<Map<String, dynamic>>().toList(growable: false);
  }

  Future<Map<String, dynamic>> createPayment({
    required String supplierId,
    required DateTime operationDate,
    required double amount,
    required String currency,
    String? reference,
    String? notes,
    required String idempotencyKey,
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.baseUrl}/api/suppliers/$supplierId/payments'),
          headers: {..._headers, 'Idempotency-Key': idempotencyKey},
          body: jsonEncode({
            'OperationDate': operationDate.toUtc().toIso8601String(),
            'Amount': amount,
            'Currency': currency,
            'Reference': reference,
            'Notes': notes,
            'IdempotencyKey': idempotencyKey,
          }),
        )
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const OperationalApiException(500, 'استجابة إنشاء دفعة المورد غير صالحة.');
    }
    return decoded;
  }

  Future<Map<String, dynamic>> fetchStatement({
    required String supplierId,
    DateTime? from,
    DateTime? to,
  }) async {
    final uri = Uri.parse(
      '${config.baseUrl}/api/suppliers/$supplierId/statement',
    ).replace(
      queryParameters: {
        if (from != null) 'from': from.toUtc().toIso8601String(),
        if (to != null) 'to': to.toUtc().toIso8601String(),
      },
    );
    final response = await client
        .get(uri, headers: _headers)
        .timeout(const Duration(seconds: 8));
    _ensureSuccess(response);

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const OperationalApiException(500, 'استجابة كشف المورد غير صالحة.');
    }
    return decoded;
  }

  Future<Uint8List> fetchStatementPdf({
    required String supplierId,
    DateTime? from,
    DateTime? to,
  }) async {
    final uri = Uri.parse(
      '${config.baseUrl}/api/suppliers/$supplierId/statement/pdf',
    ).replace(
      queryParameters: {
        if (from != null) 'from': from.toUtc().toIso8601String(),
        if (to != null) 'to': to.toUtc().toIso8601String(),
      },
    );
    final response = await client
        .get(uri, headers: _headers)
        .timeout(const Duration(seconds: 12));
    _ensureSuccess(response);
    return response.bodyBytes;
  }

  void _ensureSuccess(http.Response response) {
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw operationalApiError(response);
    }
  }
}
