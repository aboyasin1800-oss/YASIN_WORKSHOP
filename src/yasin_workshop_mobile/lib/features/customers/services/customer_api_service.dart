import 'dart:convert';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

import '../../../core/app_config.dart';
import '../../../core/operational_api_error.dart';
import '../models/customer.dart';

class CustomerApiService {
  CustomerApiService({
    required this.config,
    http.Client? client,
    String? userName,
  })  : client = client ?? http.Client(),
        userName = userName ?? config.defaultUserName;

  final AppConfig config;
  final http.Client client;
  final String userName;

  Map<String, String> get _headers => {
        'Content-Type': 'application/json',
        'X-User-Name': userName,
      };

  Future<List<Customer>> fetchCustomers({String? search, String? status}) async {
    final query = <String, String>{};
    if (search != null && search.trim().isNotEmpty) {
      query['search'] = search.trim();
    }
    if (status != null && status.trim().isNotEmpty) {
      query['status'] = status.trim();
    }

    final uri = query.isEmpty ? Uri.parse(config.customersUrl) : Uri.parse(config.customersUrl).replace(queryParameters: query);
    final response = await client.get(uri, headers: _headers).timeout(const Duration(seconds: 6));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! List) {
      throw const FormatException('Customer list payload is invalid.');
    }

    return decoded
        .whereType<Map<String, dynamic>>()
        .map(Customer.fromJson)
        .toList(growable: false);
  }

  Future<Customer> fetchCustomer(String id) async {
    final response = await client.get(Uri.parse(config.customerUrl(id)), headers: _headers).timeout(const Duration(seconds: 6));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const FormatException('Customer payload is invalid.');
    }

    return Customer.fromJson(decoded);
  }

  Future<Customer> createCustomer(CustomerDraft draft) async {
    final response = await client
        .post(
          Uri.parse(config.customersUrl),
          headers: _headers,
          body: jsonEncode(draft.toJson()),
        )
        .timeout(const Duration(seconds: 6));

    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const FormatException('Customer create response is invalid.');
    }

    return Customer.fromJson(decoded);
  }

  Future<Customer> updateCustomer(String id, CustomerDraft draft) async {
    final response = await client
        .patch(
          Uri.parse(config.customerUrl(id)),
          headers: _headers,
          body: jsonEncode(draft.toJson()),
        )
        .timeout(const Duration(seconds: 6));

    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const FormatException('Customer update response is invalid.');
    }

    return Customer.fromJson(decoded);
  }

  Future<Map<String, dynamic>> setMonthlyPrice({
    required String customerId,
    required int year,
    required int month,
    required double monthlyRate,
    String? currency,
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.customerUrl(customerId)}/monthly-price'),
          headers: _headers,
          body: jsonEncode({
            'Year': year,
            'Month': month,
            'MonthlyRate': monthlyRate,
            if (currency != null && currency.trim().isNotEmpty)
              'Currency': currency.trim(),
          }),
        )
        .timeout(const Duration(seconds: 6));

    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const FormatException('Customer monthly-price response is invalid.');
    }
    return decoded;
  }

  Future<List<Map<String, dynamic>>> fetchMonthlyPrices({
    required String customerId,
  }) async {
    final response = await client
        .get(Uri.parse('${config.customerUrl(customerId)}/monthly-prices'), headers: _headers)
        .timeout(const Duration(seconds: 6));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! List) {
      throw const FormatException('Customer monthly-prices payload is invalid.');
    }

    return decoded.whereType<Map<String, dynamic>>().toList(growable: false);
  }

  Future<Map<String, dynamic>> createPieceBatch({
    required String customerId,
    required String batchId,
    required String idempotencyKey,
    required DateTime operationDate,
    required List<Map<String, dynamic>> pieces,
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.customerUrl(customerId)}/piece-batches'),
          headers: {..._headers, 'Idempotency-Key': idempotencyKey},
          body: jsonEncode(<String, dynamic>{
            'BatchId': batchId,
            'OperationDate': operationDate.toUtc().toIso8601String(),
            'IdempotencyKey': idempotencyKey,
            'Pieces': pieces
                .map((piece) => <String, dynamic>{
                      'PieceId': piece['pieceId'],
                      'PieceName': piece['pieceName'],
                      'PageNumber': piece['pageNumber'],
                    })
                .toList(growable: false),
          }),
        )
        .timeout(const Duration(seconds: 10));

    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw operationalApiError(response);
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const FormatException('Customer piece-batch response is invalid.');
    }
    return decoded;
  }

  Future<List<Map<String, dynamic>>> fetchPieceBatches({
    required String customerId,
  }) async {
    final response = await client
        .get(Uri.parse('${config.customerUrl(customerId)}/piece-batches'), headers: _headers)
        .timeout(const Duration(seconds: 6));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! List) {
      throw const FormatException('Customer piece-batches payload is invalid.');
    }

    return decoded.whereType<Map<String, dynamic>>().toList(growable: false);
  }

  Future<Map<String, dynamic>> fetchPieceBatch({
    required String customerId,
    required String batchId,
  }) async {
    final response = await client
        .get(Uri.parse('${config.customerUrl(customerId)}/piece-batches/$batchId'), headers: _headers)
        .timeout(const Duration(seconds: 6));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const FormatException('Customer piece-batch payload is invalid.');
    }
    return decoded;
  }

  static String operationDateContract(DateTime operationDate) {
    return '${operationDate.year.toString().padLeft(4, '0')}-${operationDate.month.toString().padLeft(2, '0')}-${operationDate.day.toString().padLeft(2, '0')}';
  }

  Future<Map<String, dynamic>> createPayment({
    required String customerId,
    required DateTime operationDate,
    required double amount,
    String? paymentMethod,
    String? reference,
    String? notes,
    required String idempotencyKey,
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.customerUrl(customerId)}/payments'),
          headers: {..._headers, 'Idempotency-Key': idempotencyKey},
          body: jsonEncode(<String, dynamic>{
            'OperationDate': operationDateContract(operationDate),
            'Amount': amount,
            'PaymentMethod': paymentMethod,
            'Reference': reference,
            'Notes': notes,
            'IdempotencyKey': idempotencyKey,
          }),
        )
        .timeout(const Duration(seconds: 8));

    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw operationalApiError(response);
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const FormatException('Customer payment response is invalid.');
    }
    return decoded;
  }

  Future<Uint8List> fetchStatementPdf({
    required String customerId,
    required int year,
    required int month,
  }) async {
    final uri = Uri.parse('${config.customerUrl(customerId)}/statement/pdf')
        .replace(queryParameters: {'year': '$year', 'month': '$month'});
    final response = await client
        .get(uri, headers: _headers)
        .timeout(const Duration(seconds: 12));
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw operationalApiError(response);
    }
    return response.bodyBytes;
  }

  Future<List<Map<String, dynamic>>> fetchPayments({
    required String customerId,
  }) async {
    final response = await client
        .get(
          Uri.parse('${config.customerUrl(customerId)}/payments'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));

    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! List) {
      throw const FormatException('Customer payments payload is invalid.');
    }
    return decoded.whereType<Map<String, dynamic>>().toList(growable: false);
  }

  Future<List<Map<String, dynamic>>> fetchPieces({
    required String customerId,
  }) async {
    final response = await client
        .get(
          Uri.parse('${config.customerUrl(customerId)}/pieces'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));

    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! List) {
      throw const FormatException('Customer pieces payload is invalid.');
    }
    return decoded.whereType<Map<String, dynamic>>().toList(growable: false);
  }

  Future<Map<String, dynamic>> deliverPieces({
    required String customerId,
    required List<String> pieceIds,
    required String idempotencyKey,
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.customerUrl(customerId)}/pieces/deliver'),
          headers: {..._headers, 'Idempotency-Key': idempotencyKey},
          body: jsonEncode(<String, dynamic>{
            'PieceIds': pieceIds,
            'IdempotencyKey': idempotencyKey,
          }),
        )
        .timeout(const Duration(seconds: 8));

    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const FormatException('Bulk delivery response is invalid.');
    }
    return decoded;
  }

  Future<Map<String, dynamic>> deliverPiece({
    required String customerId,
    required String pieceId,
    required String idempotencyKey,
  }) async {
    final response = await client
        .post(
          Uri.parse('${config.customerUrl(customerId)}/pieces/$pieceId/deliver'),
          headers: {..._headers, 'Idempotency-Key': idempotencyKey},
          body: jsonEncode(<String, dynamic>{
            'IdempotencyKey': idempotencyKey,
          }),
        )
        .timeout(const Duration(seconds: 8));

    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const FormatException('Customer piece delivery response is invalid.');
    }
    return decoded;
  }

  Future<Map<String, dynamic>> fetchRevenueSummary() async {
    final response = await client
        .get(
          Uri.parse('${config.baseUrl}/api/revenue/piece-summary'),
          headers: _headers,
        )
        .timeout(const Duration(seconds: 8));

    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const FormatException('Revenue summary payload is invalid.');
    }
    return decoded;
  }

  Future<Map<String, dynamic>> fetchStatement({
    required String customerId,
    required int year,
    required int month,
  }) async {
    final uri = Uri.parse('${config.customerUrl(customerId)}/statement')
        .replace(queryParameters: {'year': '$year', 'month': '$month'});
    final response = await client
        .get(uri, headers: _headers)
        .timeout(const Duration(seconds: 6));

    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(_errorMessage(response));
    }

    final decoded = jsonDecode(response.body);
    if (decoded is! Map<String, dynamic>) {
      throw const FormatException('Customer statement response is invalid.');
    }
    return decoded;
  }

  String _errorMessage(http.Response response) {
    if (response.statusCode == 401) {
      OperationalApiException.notifyUnauthorized();
    }
    try {
      final decoded = jsonDecode(response.body);
      if (decoded is Map<String, dynamic>) {
        final message = decoded['message'];
        if (message != null && message.toString().isNotEmpty) {
          return arabicContractMessage(message.toString());
        }
      }
    } catch (_) {
      // Ignore decode failures and fall back to status code text.
    }

    return 'تعذر تنفيذ الطلب من الخادم.';
  }
}
