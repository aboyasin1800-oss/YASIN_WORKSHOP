using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

public sealed class DataProtectionCertificateTests
{
    [Fact]
    public void CertificateOptions_MissingPathUsesUnencryptedFallback()
    {
        var options = new DataProtectionCertificateOptions();

        Assert.Null(options.ResolveCertificate());
    }

    [Fact]
    public void CertificateOptions_MissingCertificateFileFailsClearly()
    {
        var options = new DataProtectionCertificateOptions
        {
            CertificatePath = Path.Combine(Path.GetTempPath(), "missing-yasin-workshop-data-protection.pfx")
        };

        var exception = Assert.Throws<InvalidOperationException>(() => options.ResolveCertificate());

        Assert.Contains("missing", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LegacyKeyDataRemainsReadableAndNewKeyIsEncryptedAfterRestart()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"yasin-workshop-dp-certificate-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        var keysDirectory = Path.Combine(root, "DataProtection-Keys");
        var secretDirectory = Path.Combine(root, "Gemini");
        Directory.CreateDirectory(keysDirectory);
        Directory.CreateDirectory(secretDirectory);

        try
        {
            var legacyProvider = DataProtectionProvider.Create(
                new DirectoryInfo(keysDirectory),
                builder => builder.SetApplicationName("YasinWorkshop")
                    .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory)));
            var legacyStore = new GeminiApiKeyStore(legacyProvider, secretDirectory);

            await legacyStore.SaveAsync("AIza-test-legacy-owner-key");
            Assert.Equal("AIza-test-legacy-owner-key", await legacyStore.GetAsync());

            var certificatePassword = "test-certificate-password";
            var passwordVariable = "YASIN_WORKSHOP_TEST_DP_CERT_PASSWORD";
            var previousPassword = Environment.GetEnvironmentVariable(passwordVariable);
            Environment.SetEnvironmentVariable(passwordVariable, certificatePassword);

            var (certificatePath, thumbprint) = CreateTestCertificate(root, certificatePassword);

            try
            {
                var certificateOptions = new DataProtectionCertificateOptions
                {
                    CertificatePath = certificatePath,
                    CertificatePasswordEnvironmentVariable = passwordVariable
                };

                using var certificate = certificateOptions.ResolveCertificate();
                Assert.NotNull(certificate);
                Assert.True(certificate!.HasPrivateKey);
                Assert.Equal(thumbprint, certificate.Thumbprint);

                var legacyKeyFile = Directory.GetFiles(keysDirectory, "key-*.xml").Single();
                var legacyKeyId = XDocument.Load(legacyKeyFile).Root?.Attribute("id")?.Value;

                var migration = DataProtectionKeyRingEncryption.EncryptLegacyKeys(
                    keysDirectory,
                    certificate!);
                Assert.Equal(1, migration.KeyFilesScanned);
                Assert.True(migration.KeysEncrypted == 1 || migration.KeysAlreadyEncrypted == 1);

                var migratedKeyFile = Directory.GetFiles(keysDirectory, "key-*.xml").Single();
                var migratedKeyId = XDocument.Load(migratedKeyFile).Root?.Attribute("id")?.Value;
                Assert.False(string.IsNullOrWhiteSpace(legacyKeyId));
                Assert.Equal(legacyKeyId, migratedKeyId);

                var protectedProvider = DataProtectionProvider.Create(
                    new DirectoryInfo(keysDirectory),
                    builder => builder.SetApplicationName("YasinWorkshop")
                        .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory))
                        .ProtectKeysWithCertificate(certificate!));

                var protectedStore = new GeminiApiKeyStore(protectedProvider, secretDirectory);

                Assert.Equal("AIza-test-legacy-owner-key", await protectedStore.GetAsync());
                await protectedStore.SaveAsync("AIza-test-new-owner-key");

                var keyXmlFiles = Directory.GetFiles(keysDirectory, "key-*.xml");
                Assert.NotEmpty(keyXmlFiles);

                var keyXml = string.Join("\n", await Task.WhenAll(
                    keyXmlFiles.Select(path => File.ReadAllTextAsync(path))));
                Assert.Contains("encryptedKey", keyXml, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("decryptorType", keyXml, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Warning: the key below is in an unencrypted form", keyXml, StringComparison.OrdinalIgnoreCase);

                using var restartCertificate = certificateOptions.ResolveCertificate();
                var restartProvider = DataProtectionProvider.Create(
                    new DirectoryInfo(keysDirectory),
                    builder => builder.SetApplicationName("YasinWorkshop")
                        .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory))
                        .ProtectKeysWithCertificate(restartCertificate!));
                var restartStore = new GeminiApiKeyStore(restartProvider, secretDirectory);

                Assert.Equal("AIza-test-new-owner-key", await restartStore.GetAsync());
            }
            finally
            {
                Environment.SetEnvironmentVariable(
                    passwordVariable,
                    string.IsNullOrEmpty(previousPassword) ? null : previousPassword);
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public void CertificateProvider_WritesCertificateEncryptedKeyXml()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"yasin-workshop-dp-format-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        try
        {
            var passwordVariable = "YASIN_WORKSHOP_TEST_DP_FORMAT_PASSWORD";
            var previousPassword = Environment.GetEnvironmentVariable(passwordVariable);
            Environment.SetEnvironmentVariable(passwordVariable, "test-certificate-password");
            var (certificatePath, _) = CreateTestCertificate(root, "test-certificate-password");

            try
            {
                var options = new DataProtectionCertificateOptions
                {
                    CertificatePath = certificatePath,
                    CertificatePasswordEnvironmentVariable = passwordVariable
                };
                using var certificate = options.ResolveCertificate();

                var keysDirectory = Path.Combine(root, "DataProtection-Keys");
                var provider = DataProtectionProvider.Create(
                    new DirectoryInfo(keysDirectory),
                    builder => builder.SetApplicationName("YasinWorkshop")
                        .PersistKeysToFileSystem(new DirectoryInfo(keysDirectory))
                        .ProtectKeysWithCertificate(certificate!));

                var payload = provider.CreateProtector("YasinWorkshop.Gemini.ApiKey.v1")
                    .Protect(System.Text.Encoding.UTF8.GetBytes("test-format-key"));

                var keyFile = Directory.GetFiles(keysDirectory, "key-*.xml").Single();
                var keyXml = File.ReadAllText(keyFile);

                Assert.Contains("encryptedKey", keyXml, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("decryptorType", keyXml, StringComparison.OrdinalIgnoreCase);

                var unprotected = provider.CreateProtector("YasinWorkshop.Gemini.ApiKey.v1")
                    .Unprotect(payload);
                Assert.Equal("test-format-key", System.Text.Encoding.UTF8.GetString(unprotected));

                Assert.DoesNotContain("unencrypted form", keyXml, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("test-format-key", keyXml);
            }
            finally
            {
                Environment.SetEnvironmentVariable(
                    passwordVariable,
                    string.IsNullOrEmpty(previousPassword) ? null : previousPassword);
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public void CertificateOptions_PasswordEnvironmentVariableIsRequiredForPfx()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"yasin-workshop-dp-password-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        try
        {
            var passwordVariable = "YASIN_WORKSHOP_TEST_DP_MISSING_PASSWORD";
            var previousPassword = Environment.GetEnvironmentVariable(passwordVariable);
            Environment.SetEnvironmentVariable(passwordVariable, null);

            var (certificatePath, _) = CreateTestCertificate(root, "test-certificate-password");
            var options = new DataProtectionCertificateOptions
            {
                CertificatePath = certificatePath,
                CertificatePasswordEnvironmentVariable = passwordVariable
            };

            var exception = Assert.Throws<InvalidOperationException>(() => options.ResolveCertificate());

            Assert.Contains("environment variable", exception.Message, StringComparison.OrdinalIgnoreCase);

            Environment.SetEnvironmentVariable(
                passwordVariable,
                string.IsNullOrEmpty(previousPassword) ? null : previousPassword);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    private static (string CertificatePath, string Thumbprint) CreateTestCertificate(
        string root,
        string password)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=YasinWorkshop Test Data Protection",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyEncipherment,
            true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddDays(1));

        var certificatePath = Path.Combine(root, "test-dp-certificate.pfx");
        File.WriteAllBytes(
            certificatePath,
            certificate.Export(X509ContentType.Pfx, password));

        return (certificatePath, certificate.Thumbprint);
    }
}
