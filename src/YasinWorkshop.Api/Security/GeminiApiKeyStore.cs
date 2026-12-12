using Microsoft.AspNetCore.DataProtection;

namespace YasinWorkshop.Api.Security;

public sealed record GeminiApiKeyStatus(bool IsConfigured);

public interface IGeminiApiKeyStore
{
    Task<GeminiApiKeyStatus> GetStatusAsync(CancellationToken cancellationToken = default);
    Task<string?> GetAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(string apiKey, CancellationToken cancellationToken = default);
    Task DeleteAsync(CancellationToken cancellationToken = default);
}

public sealed class GeminiApiKeyStore : IGeminiApiKeyStore
{
    private readonly IDataProtector _protector;
    private readonly string _secretFilePath;

    public GeminiApiKeyStore(
        IDataProtectionProvider dataProtectionProvider,
        string secretDirectory)
    {
        Directory.CreateDirectory(secretDirectory);
        _protector = dataProtectionProvider.CreateProtector("YasinWorkshop.Gemini.ApiKey.v1");
        _secretFilePath = Path.Combine(secretDirectory, "gemini-api-key.protected");
    }

    public async Task<GeminiApiKeyStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(_secretFilePath))
        {
            return new GeminiApiKeyStatus(false);
        }

        var protectedValue = await File.ReadAllTextAsync(_secretFilePath, cancellationToken);
        return new GeminiApiKeyStatus(!string.IsNullOrWhiteSpace(protectedValue));
    }

    public async Task<string?> GetAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(_secretFilePath))
        {
            return null;
        }

        try
        {
            var protectedValue = await File.ReadAllTextAsync(_secretFilePath, cancellationToken);
            if (string.IsNullOrWhiteSpace(protectedValue))
            {
                return null;
            }

            var protectedBytes = Convert.FromBase64String(protectedValue.Trim());
            var plainBytes = _protector.Unprotect(protectedBytes);
            var apiKey = System.Text.Encoding.UTF8.GetString(plainBytes).Trim();
            return string.IsNullOrWhiteSpace(apiKey) ? null : apiKey;
        }
        catch (FormatException)
        {
            return null;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    public async Task SaveAsync(string apiKey, CancellationToken cancellationToken = default)
    {
        var normalized = apiKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new ArgumentException("Gemini API key is required.", nameof(apiKey));
        }

        if (normalized.Length > 512)
        {
            throw new ArgumentException("Gemini API key is too long.", nameof(apiKey));
        }

        var plainBytes = System.Text.Encoding.UTF8.GetBytes(normalized);
        var protectedBytes = _protector.Protect(plainBytes);
        var protectedValue = Convert.ToBase64String(protectedBytes);

        var temporaryPath = $"{_secretFilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temporaryPath, protectedValue, cancellationToken);
            File.Move(temporaryPath, _secretFilePath, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch
                {
                }
            }
        }
    }

    public Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (File.Exists(_secretFilePath))
        {
            File.Delete(_secretFilePath);
        }

        return Task.CompletedTask;
    }
}
