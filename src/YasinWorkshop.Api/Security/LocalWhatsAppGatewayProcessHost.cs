using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;

namespace YasinWorkshop.Api.Security;

public sealed class LocalWhatsAppGatewayProcessHost : IHostedService
{
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<LocalWhatsAppGatewayProcessHost> _logger;
    private readonly SemaphoreSlim _startLock = new(1, 1);
    private readonly Uri _baseUri;
    private readonly LocalWhatsAppGatewayMode _mode;
    private readonly string _gatewayDirectory;
    private readonly string? _nodeExecutable;
    private Process? _process;

    public LocalWhatsAppGatewayProcessHost(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<LocalWhatsAppGatewayProcessHost> logger)
    {
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _logger = logger;

        var options = configuration
            .GetSection(LocalWhatsAppGatewayOptions.SectionName)
            .Get<LocalWhatsAppGatewayOptions>() ?? new LocalWhatsAppGatewayOptions();
        _mode = options.ResolveMode();
        _baseUri = _mode == LocalWhatsAppGatewayMode.Disabled
            ? new Uri("http://127.0.0.1:5201/")
            : options.ResolveBaseUri();
        _gatewayDirectory = ResolveGatewayDirectory(configuration["Messaging:LocalWhatsApp:GatewayDirectory"]);
        _nodeExecutable = ResolveNodeExecutable(configuration["Messaging:LocalWhatsApp:NodeExecutable"]);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_mode != LocalWhatsAppGatewayMode.Embedded
            || !_configuration.GetValue<bool>("Messaging:LocalWhatsApp:Enabled"))
        {
            return;
        }

        try
        {
            await EnsureStartedAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Local WhatsApp Gateway could not start automatically: {ErrorType}", exception.GetType().Name);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        if (_process is null)
        {
            return;
        }

        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync(cancellationToken);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Local WhatsApp Gateway shutdown was not confirmed: {ErrorType}", exception.GetType().Name);
        }
        finally
        {
            _process.Dispose();
            _process = null;
        }
    }

    public async Task EnsureStartedAsync(CancellationToken cancellationToken)
    {
        if (_mode != LocalWhatsAppGatewayMode.Embedded)
        {
            return;
        }

        if (await ProbeHealthAsync(cancellationToken))
        {
            return;
        }

        await _startLock.WaitAsync(cancellationToken);
        try
        {
            if (await ProbeHealthAsync(cancellationToken))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(_nodeExecutable)
                || !Directory.Exists(_gatewayDirectory)
                || !File.Exists(Path.Combine(_gatewayDirectory, "src", "server.mjs")))
            {
                throw new InvalidOperationException("Local WhatsApp Gateway runtime files or Node executable are unavailable.");
            }

            if (await IsLoopbackPortOpenAsync(cancellationToken))
            {
                throw new InvalidOperationException("Port 5201 is occupied by a process that is not the YASIN_WORKSHOP Gateway.");
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = _nodeExecutable,
                WorkingDirectory = _gatewayDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = false,
                RedirectStandardError = false
            };
            startInfo.ArgumentList.Add("src/server.mjs");
            startInfo.Environment["YASIN_WORKSHOP_LOCAL_GATEWAY_PORT"] = _baseUri.Port.ToString();

            _process = Process.Start(startInfo);
            if (_process is null)
            {
                throw new InvalidOperationException("Local WhatsApp Gateway process could not start.");
            }

            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await ProbeHealthAsync(cancellationToken))
                {
                    return;
                }

                if (_process.HasExited)
                {
                    throw new InvalidOperationException($"Local WhatsApp Gateway exited during startup with code {_process.ExitCode}.");
                }

                await Task.Delay(250, cancellationToken);
            }

            throw new TimeoutException("Local WhatsApp Gateway did not become healthy within 15 seconds.");
        }
        finally
        {
            _startLock.Release();
        }
    }

    public string ReadGatewayToken()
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

    private async Task<bool> ProbeHealthAsync(CancellationToken cancellationToken)
    {
        try
        {
            var token = ReadGatewayToken();
            var client = _httpClientFactory.CreateClient("YasinWorkshop.LocalWhatsApp");
            client.Timeout = TimeSpan.FromSeconds(3);
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(_baseUri, "health"));
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            using var document = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: cancellationToken);
            return document?.RootElement.TryGetProperty("healthy", out var healthy) == true
                && healthy.ValueKind == JsonValueKind.True;
        }
        catch
        {
            return false;
        }
    }

    private async Task<bool> IsLoopbackPortOpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var tcpClient = new TcpClient();
            await tcpClient.ConnectAsync("127.0.0.1", _baseUri.Port, cancellationToken);
            return tcpClient.Connected;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveGatewayDirectory(string? configuredDirectory)
    {
        if (!string.IsNullOrWhiteSpace(configuredDirectory))
        {
            if (Path.IsPathRooted(configuredDirectory))
            {
                return Path.GetFullPath(configuredDirectory);
            }

            foreach (var root in ResolveSearchRoots())
            {
                var candidate = Path.GetFullPath(Path.Combine(root, configuredDirectory));
                if (File.Exists(Path.Combine(candidate, "src", "server.mjs")))
                {
                    return candidate;
                }
            }
        }

        foreach (var root in ResolveSearchRoots())
        {
            var candidate = Path.GetFullPath(Path.Combine(root, "Gateway", "LocalWhatsApp"));
            if (File.Exists(Path.Combine(candidate, "src", "server.mjs")))
            {
                return candidate;
            }
        }

        return Path.Combine(Directory.GetCurrentDirectory(), "Gateway", "LocalWhatsApp");
    }

    private static IEnumerable<string> ResolveSearchRoots()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
        foreach (var candidate in candidates)
        {
            var directory = new DirectoryInfo(Path.GetFullPath(candidate));
            for (var index = 0; index < 8 && directory is not null; index++, directory = directory.Parent)
            {
                roots.Add(directory.FullName);
            }
        }

        return roots;
    }

    private static string? ResolveNodeExecutable(string? configuredExecutable)
    {
        if (!string.IsNullOrWhiteSpace(configuredExecutable))
        {
            return File.Exists(configuredExecutable) ? configuredExecutable : null;
        }

        var candidates = new[]
        {
            @"C:\Program Files\nodejs\node.exe",
            @"C:\Program Files (x86)\nodejs\node.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "nodejs", "node.exe")
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var pathValue = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathValue))
        {
            foreach (var path in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(path.Trim(), OperatingSystem.IsWindows() ? "node.exe" : "node");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
