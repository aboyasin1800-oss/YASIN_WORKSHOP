class AppConfig {
  static const String defaultBackendUrl = String.fromEnvironment(
    'YASIN_WORKSHOP_API_BASE_URL',
    defaultValue: 'https://workshop.yasin-systems.com',
  );

  const AppConfig({
    this.baseUrl = defaultBackendUrl,
    this.defaultUserName = 'customer-sync-proof-user',
    this.authToken = '',
    this.isOwner = false,
    this.allowedScreenKeys = const [],
  });

  final String baseUrl;
  final String defaultUserName;
  final String authToken;
  final bool isOwner;
  final List<String> allowedScreenKeys;

  Map<String, String> get authHeaders => {
        'Content-Type': 'application/json',
        if (authToken.isNotEmpty) 'Authorization': 'Bearer $authToken',
      };

  String get healthUrl => '$baseUrl/health';
  String get statusUrl => '$baseUrl/api/status';
  String get loginUrl => '$baseUrl/api/auth/login';
  String get customersUrl => '$baseUrl/api/customers';
  String get employeesUrl => '$baseUrl/api/employees';

  String customerUrl(String id) => '$customersUrl/$id';
  String employeeUrl(String id) => '$employeesUrl/$id';
}
