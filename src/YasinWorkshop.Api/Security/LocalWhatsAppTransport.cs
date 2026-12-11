using System.Buffers.Binary;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace YasinWorkshop.Api.Security;

public sealed record LocalWhatsAppGatewayStatus
{
    public string State { get; init; } = "Unavailable";
    public string? CurrentNumber { get; init; }
    public string? LastError { get; init; }
    public bool Linked { get; init; }
    public bool ReadyToSend { get; init; }
    public bool GatewayAvailable { get; init; }
    public bool OwnerActionRequired { get; init; }
    public string? Warning { get; init; }
}

public sealed record LocalWhatsAppLinkMaterial
{
    public string? Kind { get; init; }
    public string? Value { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
}

public sealed class LocalWhatsAppGatewayClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly LocalWhatsAppGatewayProcessHost? _processHost;
    private readonly Uri _baseUri;
    private readonly bool _enabled;
    private readonly string _activeProvider;
    private readonly SemaphoreSlim _statusSnapshotLock = new(1, 1);
    private readonly SemaphoreSlim _healthSnapshotLock = new(1, 1);
    private LocalWhatsAppGatewayStatus? _statusSnapshot;
    private DateTimeOffset _statusSnapshotExpiresAt;
    private bool? _healthSnapshot;
    private DateTimeOffset _healthSnapshotExpiresAt;
    private static readonly TimeSpan SnapshotLifetime = TimeSpan.FromSeconds(2);

    public LocalWhatsAppGatewayClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        LocalWhatsAppGatewayProcessHost? processHost = null)
    {
        _httpClientFactory = httpClientFactory;
        _processHost = processHost;
        var baseUrl = configuration["Messaging:LocalWhatsApp:BaseUrl"]?.Trim()
            ?? "http://127.0.0.1:5201";

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
            || baseUri.Scheme != Uri.UriSchemeHttp
            || baseUri.Host != "127.0.0.1")
        {
            throw new InvalidOperationException("Local WhatsApp Gateway must use loopback HTTP only.");
        }

        _baseUri = new Uri(baseUri.ToString().TrimEnd('/') + '/');
        _enabled = configuration.GetValue<bool>("Messaging:LocalWhatsApp:Enabled");
        _activeProvider = configuration["Messaging:ActiveWhatsAppProvider"]?.Trim() ?? "Local";
    }

    public async Task<bool> HealthAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        if (_healthSnapshot.HasValue && now < _healthSnapshotExpiresAt)
        {
            return _healthSnapshot.Value;
        }

        await _healthSnapshotLock.WaitAsync(cancellationToken);
        try
        {
            now = DateTimeOffset.UtcNow;
            if (_healthSnapshot.HasValue && now < _healthSnapshotExpiresAt)
            {
                return _healthSnapshot.Value;
            }

            var result = false;
            try
            {
                using var response = await SendAsync(HttpMethod.Get, "health", null, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    using var document = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: cancellationToken);
                    result = document?.RootElement.TryGetProperty("healthy", out var healthy) == true
                        && healthy.ValueKind == JsonValueKind.True;
                }
            }
            catch
            {
                result = false;
            }

            _healthSnapshot = result;
            _healthSnapshotExpiresAt = DateTimeOffset.UtcNow.Add(SnapshotLifetime);
            return result;
        }
        finally
        {
            _healthSnapshotLock.Release();
        }
    }

    public async Task<LocalWhatsAppGatewayStatus> StatusAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        if (_statusSnapshot is not null && now < _statusSnapshotExpiresAt)
        {
            return _statusSnapshot;
        }

        await _statusSnapshotLock.WaitAsync(cancellationToken);
        try
        {
            now = DateTimeOffset.UtcNow;
            if (_statusSnapshot is not null && now < _statusSnapshotExpiresAt)
            {
                return _statusSnapshot;
            }

            _statusSnapshot = await ReadStatusAsync("session/status", cancellationToken);
            _statusSnapshotExpiresAt = DateTimeOffset.UtcNow.Add(SnapshotLifetime);
            return _statusSnapshot;
        }
        finally
        {
            _statusSnapshotLock.Release();
        }
    }

    public async Task<LocalWhatsAppGatewayStatus> RefreshStatusAsync(CancellationToken cancellationToken = default)
    {
        await _statusSnapshotLock.WaitAsync(cancellationToken);
        try
        {
            _statusSnapshot = await ReadStatusAsync("session/status", cancellationToken);
            _statusSnapshotExpiresAt = DateTimeOffset.UtcNow.Add(SnapshotLifetime);
            return _statusSnapshot;
        }
        finally
        {
            _statusSnapshotLock.Release();
        }
    }

    public async Task<LocalWhatsAppLinkMaterial> LinkMaterialAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(HttpMethod.Get, "session/link-material", null, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException("Local WhatsApp Gateway link material is unavailable.");
        }

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
        var kind = payload.TryGetProperty("kind", out var kindElement) && kindElement.ValueKind == JsonValueKind.String
            ? kindElement.GetString()
            : null;
        var value = payload.TryGetProperty("value", out var valueElement) && valueElement.ValueKind == JsonValueKind.String
            ? valueElement.GetString()
            : null;
        DateTimeOffset? expiresAt = null;
        if (payload.TryGetProperty("expiresAt", out var expiresElement)
            && expiresElement.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(expiresElement.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
        {
            expiresAt = parsed;
        }

        return new LocalWhatsAppLinkMaterial { Kind = kind, Value = value, ExpiresAt = expiresAt };
    }

    public async Task<LocalWhatsAppGatewayStatus> SessionActionAsync(string action, CancellationToken cancellationToken = default)
    {
        if (action is not ("link" or "disconnect" or "reconnect" or "logout" or "replace"))
        {
            throw new ArgumentException("Unsupported local WhatsApp session action.", nameof(action));
        }

        if (action == "link")
        {
            var currentStatus = await StatusAsync(cancellationToken);
            if (currentStatus.State is "Linking" or "Connected")
            {
                return currentStatus;
            }
        }

        using var response = await SendAsync(HttpMethod.Post, $"session/{action}", new { }, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException("Local WhatsApp Gateway session action failed.");
        }

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
        return ParseStatus(payload);
    }

    public async Task<MessageTransportPreflightResult> PreflightAsync(MessageTransportRequest request, CancellationToken cancellationToken = default)
    {
        if (!_enabled)
        {
            return new MessageTransportPreflightResult
            {
                Outcome = MessageTransportPreflightOutcome.PermanentFailure,
                ErrorMessage = "LOCAL_WHATSAPP_DISABLED"
            };
        }

        if (!string.Equals(_activeProvider, "Local", StringComparison.OrdinalIgnoreCase))
        {
            return new MessageTransportPreflightResult
            {
                Outcome = MessageTransportPreflightOutcome.PermanentFailure,
                ErrorMessage = "LOCAL_WHATSAPP_NOT_ACTIVE"
            };
        }

        if (!string.IsNullOrWhiteSpace(request.AttachmentReference)
            || !string.IsNullOrWhiteSpace(request.AttachmentFileName)
            || !string.IsNullOrWhiteSpace(request.AttachmentMimeType))
        {
            if (!ValidatePdfAttachment(request.AttachmentReference, request.AttachmentFileName, request.AttachmentMimeType))
            {
                return new MessageTransportPreflightResult
                {
                    Outcome = MessageTransportPreflightOutcome.PermanentFailure,
                    ErrorMessage = "Local Gateway PDF attachment is invalid."
                };
            }
        }

        var session = await RefreshStatusAsync(cancellationToken);
        if (!session.ReadyToSend
            || session.State != "Connected"
            || !session.Linked
            || !session.GatewayAvailable)
        {
            return new MessageTransportPreflightResult
            {
                Outcome = MessageTransportPreflightOutcome.Waiting,
                ErrorMessage = "LOCAL_GATEWAY_NOT_READY"
            };
        }

        return new MessageTransportPreflightResult
        {
            Outcome = MessageTransportPreflightOutcome.Ready
        };
    }

    public async Task<MessageTransportResult> SendAsync(MessageTransportRequest request, CancellationToken cancellationToken = default)
    {
        if (!_enabled)
        {
            return new MessageTransportResult
            {
                Outcome = MessageTransportOutcome.PermanentFailure,
                IsRetryable = false,
                ErrorMessage = "LOCAL_WHATSAPP_DISABLED"
            };
        }

        if (!string.Equals(_activeProvider, "Local", StringComparison.OrdinalIgnoreCase))
        {
            return new MessageTransportResult
            {
                Outcome = MessageTransportOutcome.PermanentFailure,
                IsRetryable = false,
                ErrorMessage = "LOCAL_WHATSAPP_NOT_ACTIVE"
            };
        }

        var session = await StatusAsync(cancellationToken);
        if (!session.ReadyToSend
            || session.State != "Connected"
            || !session.Linked
            || !session.GatewayAvailable)
        {
            return new MessageTransportResult
            {
                Outcome = MessageTransportOutcome.WaitingForConnectivity,
                IsWaitingForConnectivity = true,
                IsRetryable = false,
                ErrorMessage = "LOCAL_GATEWAY_NOT_READY"
            };
        }

        object? media = null;
        if (!string.IsNullOrWhiteSpace(request.AttachmentReference)
            || !string.IsNullOrWhiteSpace(request.AttachmentFileName)
            || !string.IsNullOrWhiteSpace(request.AttachmentMimeType))
        {
            var attachment = ReadPdfAttachment(request.AttachmentReference, request.AttachmentFileName, request.AttachmentMimeType);
            if (!attachment.IsValid)
            {
                return new MessageTransportResult
                {
                    Outcome = MessageTransportOutcome.PermanentFailure,
                    IsRetryable = false,
                    ErrorMessage = "Local Gateway PDF attachment is invalid."
                };
            }

            media = new
            {
                mimeType = attachment.MimeType,
                base64 = attachment.Base64,
                filename = attachment.FileName
            };
        }

        var body = new
        {
            recipient = request.Destination,
            text = request.RenderedContent,
            customerMessageId = ResolveGatewayCustomerMessageId(request),
            media
        };

        HttpResponseMessage response;
        try
        {
            response = await SendAsync(HttpMethod.Post, "messages/send", body, cancellationToken);
        }
        catch
        {
            return new MessageTransportResult
            {
                Outcome = MessageTransportOutcome.Unconfirmed,
                IsUnconfirmed = true,
                IsRetryable = false,
                ErrorMessage = "Local Gateway transport result could not be confirmed."
            };
        }

        using (response)
        {
            JsonElement payload;
            try
            {
                payload = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
            }
            catch
            {
                return new MessageTransportResult
                {
                    Outcome = MessageTransportOutcome.Unconfirmed,
                    IsUnconfirmed = true,
                    IsRetryable = false,
                    ErrorMessage = "Local Gateway returned an unconfirmed response."
                };
            }

            var code = payload.TryGetProperty("code", out var codeElement) && codeElement.ValueKind == JsonValueKind.String
                ? codeElement.GetString()
                : null;
            var outcome = payload.TryGetProperty("outcome", out var outcomeElement) && outcomeElement.ValueKind == JsonValueKind.String
                ? outcomeElement.GetString()
                : null;
            var providerMessageId = payload.TryGetProperty("providerMessageId", out var providerElement)
                && providerElement.ValueKind == JsonValueKind.String
                    ? providerElement.GetString()
                    : null;

            if (response.StatusCode == System.Net.HttpStatusCode.OK
                && string.Equals(outcome, "Sent", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(providerMessageId))
            {
                return new MessageTransportResult
                {
                    IsSuccess = true,
                    ProviderReference = providerMessageId,
                    Outcome = MessageTransportOutcome.Sent
                };
            }

            if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable
                && string.Equals(code, "NOT_CONNECTED", StringComparison.OrdinalIgnoreCase))
            {
                return new MessageTransportResult
                {
                    Outcome = MessageTransportOutcome.RetryableFailure,
                    IsRetryable = true,
                    ErrorMessage = "NOT_CONNECTED"
                };
            }

            if (response.StatusCode == System.Net.HttpStatusCode.Conflict
                && string.Equals(code, "BUSY", StringComparison.OrdinalIgnoreCase))
            {
                return new MessageTransportResult
                {
                    Outcome = MessageTransportOutcome.RetryableFailure,
                    IsRetryable = true,
                    ErrorMessage = "BUSY"
                };
            }

            if (response.StatusCode == System.Net.HttpStatusCode.BadGateway
                && string.Equals(code, "SEND_UNCONFIRMED", StringComparison.OrdinalIgnoreCase))
            {
                return new MessageTransportResult
                {
                    Outcome = MessageTransportOutcome.Unconfirmed,
                    IsUnconfirmed = true,
                    IsRetryable = false,
                    ErrorMessage = "SEND_UNCONFIRMED"
                };
            }

            if (response.StatusCode is System.Net.HttpStatusCode.BadRequest
                or System.Net.HttpStatusCode.Unauthorized
                or System.Net.HttpStatusCode.NotFound
                or System.Net.HttpStatusCode.RequestEntityTooLarge)
            {
                return new MessageTransportResult
                {
                    Outcome = MessageTransportOutcome.PermanentFailure,
                    ErrorMessage = string.IsNullOrWhiteSpace(code) ? "LOCAL_GATEWAY_PERMANENT_FAILURE" : code
                };
            }

            return new MessageTransportResult
            {
                Outcome = MessageTransportOutcome.Unconfirmed,
                IsUnconfirmed = true,
                IsRetryable = false,
                ErrorMessage = "Local Gateway delivery is unconfirmed."
            };
        }
    }

    private async Task<LocalWhatsAppGatewayStatus> ReadStatusAsync(string path, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await SendAsync(HttpMethod.Get, path, null, cancellationToken);
        }
        catch
        {
            return new LocalWhatsAppGatewayStatus
            {
                State = "Unavailable",
                GatewayAvailable = false,
                OwnerActionRequired = true,
                Warning = "قناة واتساب المحلية غير متاحة حاليًا."
            };
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return new LocalWhatsAppGatewayStatus
                {
                    State = "Unavailable",
                    GatewayAvailable = false,
                    OwnerActionRequired = true,
                    Warning = "قناة واتساب المحلية غير متاحة حاليًا."
                };
            }

            var payload = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cancellationToken);
            return ParseStatus(payload);
        }
    }

    private static LocalWhatsAppGatewayStatus ParseStatus(JsonElement payload)
    {
        var state = payload.TryGetProperty("state", out var stateElement) && stateElement.ValueKind == JsonValueKind.String
            ? stateElement.GetString() ?? "Unavailable"
            : "Unavailable";
        var currentNumber = payload.TryGetProperty("currentNumber", out var numberElement)
            && numberElement.ValueKind == JsonValueKind.String
                ? numberElement.GetString()
                : null;
        var lastError = payload.TryGetProperty("lastError", out var lastErrorElement)
            && lastErrorElement.ValueKind == JsonValueKind.String
                ? lastErrorElement.GetString()
                : null;
        var readyReported = payload.TryGetProperty("readyToSend", out var readyElement)
            && readyElement.ValueKind == JsonValueKind.True;
        var realConnectionError = lastError is
            "NOT_CONNECTED" or
            "CURRENT_NUMBER_UNCONFIRMED" or
            "SESSION_CONNECTION_FAILED" or
            "CONNECTION_LOST" or
            "SESSION_LOGGED_OUT" or
            "SESSION_STORAGE_ERROR";
        var readyToSend = readyReported
            && !realConnectionError;

        return new LocalWhatsAppGatewayStatus
        {
            State = state,
            CurrentNumber = currentNumber,
            LastError = lastError,
            Linked = payload.TryGetProperty("linked", out var linkedElement) && linkedElement.ValueKind == JsonValueKind.True,
            ReadyToSend = readyToSend,
            GatewayAvailable = payload.TryGetProperty("gatewayAvailable", out var gatewayElement)
                ? gatewayElement.ValueKind == JsonValueKind.True
                : state is not ("Unavailable" or "Error"),
            OwnerActionRequired = payload.TryGetProperty("ownerActionRequired", out var ownerElement)
                && ownerElement.ValueKind == JsonValueKind.True,
            Warning = payload.TryGetProperty("warning", out var warningElement)
                && warningElement.ValueKind == JsonValueKind.String
                    ? warningElement.GetString()
                    : null
        };
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string relativePath, object? body, CancellationToken cancellationToken)
    {
        if (_processHost is not null)
        {
            var snapshotReady = _statusSnapshot is not null
                && DateTimeOffset.UtcNow < _statusSnapshotExpiresAt
                && _statusSnapshot.State == "Connected"
                && _statusSnapshot.Linked
                && _statusSnapshot.GatewayAvailable
                && _statusSnapshot.ReadyToSend;

            if (relativePath != "messages/send" || !snapshotReady)
            {
                await _processHost.EnsureStartedAsync(cancellationToken);
            }
        }

        var token = _processHost?.ReadGatewayToken() ?? ReadGatewayToken();
        using var request = new HttpRequestMessage(method, new Uri(_baseUri, relativePath));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        var client = _httpClientFactory.CreateClient("YasinWorkshop.LocalWhatsApp");
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }

    private static bool ValidatePdfAttachment(string? attachmentReference, string? attachmentFileName, string? attachmentMimeType)
    {
        return ReadPdfAttachment(attachmentReference, attachmentFileName, attachmentMimeType).IsValid;
    }

    private static (bool IsValid, string? MimeType, string? Base64, string? FileName) ReadPdfAttachment(
        string? attachmentReference,
        string? attachmentFileName,
        string? attachmentMimeType)
    {
        if (!string.Equals(attachmentMimeType?.Trim(), "application/pdf", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(attachmentReference)
            || string.IsNullOrWhiteSpace(attachmentFileName))
        {
            return (false, null, null, null);
        }

        var fileName = Path.GetFileName(attachmentFileName.Trim());
        if (string.IsNullOrWhiteSpace(fileName)
            || !fileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
            || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return (false, null, null, null);
        }

        try
        {
            var fullPath = Path.GetFullPath(attachmentReference);
            if (!File.Exists(fullPath)
                || new FileInfo(fullPath).Length is <= 0 or > (5 * 1024 * 1024))
            {
                return (false, null, null, null);
            }

            var bytes = File.ReadAllBytes(fullPath);
            if (bytes.Length < 5
                || bytes[0] != (byte)'%'
                || bytes[1] != (byte)'P'
                || bytes[2] != (byte)'D'
                || bytes[3] != (byte)'F'
                || bytes[4] != (byte)'-')
            {
                return (false, null, null, null);
            }

            return (true, "application/pdf", Convert.ToBase64String(bytes), fileName);
        }
        catch
        {
            return (false, null, null, null);
        }
    }

    private static long ResolveGatewayCustomerMessageId(MessageTransportRequest request)
    {
        var explicitValue = request.CustomerMessageId?.Trim();
        if (!string.IsNullOrWhiteSpace(explicitValue)
            && long.TryParse(explicitValue, NumberStyles.None, CultureInfo.InvariantCulture, out var numericId)
            && numericId is >= 100000000000000 and <= 999999999999999)
        {
            return numericId;
        }

        var source = explicitValue;
        if (string.IsNullOrWhiteSpace(source))
        {
            source = request.CorrelationId?.Trim();
        }
        if (string.IsNullOrWhiteSpace(source))
        {
            source = $"{request.TemplateCode}|{request.RecipientReference}|{request.RenderedContent}";
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(source));
        var value = BinaryPrimitives.ReadUInt64BigEndian(hash);
        const ulong minimum = 100000000000000UL;
        const ulong range = 900000000000000UL;
        return (long)(minimum + (value % range));
    }

    private static string ReadGatewayToken()
    {
        string? token;
        if (OperatingSystem.IsLinux())
        {
            token = Environment.GetEnvironmentVariable("YASIN_WORKSHOP_LOCAL_WHATSAPP_GATEWAY_TOKEN")?.Trim();
        }
        else
        {
            var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA")?.Trim();
            if (string.IsNullOrWhiteSpace(localAppData))
            {
                throw new InvalidOperationException("Local WhatsApp Gateway token is unavailable.");
            }

            var tokenPath = Path.Combine(localAppData, "YASIN_WORKSHOP", "LocalWhatsAppGateway", "gateway-token");
            if (!File.Exists(tokenPath))
            {
                throw new InvalidOperationException("Local WhatsApp Gateway token is unavailable.");
            }

            token = File.ReadAllText(tokenPath).Trim();
        }

        if (token is null
            || token.Length != 64
            || token.Any(character => character is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
        {
            throw new InvalidOperationException("Local WhatsApp Gateway token is invalid.");
        }

        return token;
    }

}

public sealed class LocalWhatsAppTransport : IMessageTransport
{
    private readonly LocalWhatsAppGatewayClient _gatewayClient;

    public LocalWhatsAppTransport(LocalWhatsAppGatewayClient gatewayClient)
    {
        _gatewayClient = gatewayClient;
    }

    public Task<MessageTransportPreflightResult> PreflightAsync(MessageTransportRequest request, CancellationToken cancellationToken = default)
    {
        return _gatewayClient.PreflightAsync(request, cancellationToken);
    }

    public Task<MessageTransportResult> SendAsync(MessageTransportRequest request, CancellationToken cancellationToken = default)
    {
        return _gatewayClient.SendAsync(request, cancellationToken);
    }
}
