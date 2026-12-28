using System.Security.Cryptography.X509Certificates;

namespace YasinWorkshop.Api.Security;

public sealed class DataProtectionCertificateOptions
{
    public const string SectionName = "DataProtectionCertificate";

    public string? CertificatePath { get; set; }
    public string? CertificatePasswordEnvironmentVariable { get; set; }

    public X509Certificate2? ResolveCertificate()
    {
        var path = CertificatePath?.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        if (!Path.IsPathRooted(path))
        {
            throw new InvalidOperationException("DataProtectionCertificate:CertificatePath must be an absolute path.");
        }

        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new InvalidOperationException("Configured Data Protection certificate file is missing.");
        }

        X509Certificate2 certificate;
        if (!string.IsNullOrWhiteSpace(CertificatePasswordEnvironmentVariable))
        {
            var passwordVariable = CertificatePasswordEnvironmentVariable.Trim();
            var password = Environment.GetEnvironmentVariable(passwordVariable);
            if (string.IsNullOrEmpty(password))
            {
                throw new InvalidOperationException("Data Protection certificate password environment variable is missing.");
            }

            certificate = X509CertificateLoader.LoadPkcs12FromFile(
                fullPath,
                password,
                X509KeyStorageFlags.EphemeralKeySet,
                Pkcs12LoaderLimits.DangerousNoLimits);
        }
        else
        {
            certificate = X509CertificateLoader.LoadCertificateFromFile(fullPath);
        }

        if (!certificate.HasPrivateKey)
        {
            certificate.Dispose();
            throw new InvalidOperationException("Data Protection certificate must contain a private key.");
        }

        if (certificate.NotBefore.ToUniversalTime() > DateTime.UtcNow
            || certificate.NotAfter.ToUniversalTime() < DateTime.UtcNow)
        {
            certificate.Dispose();
            throw new InvalidOperationException("Data Protection certificate is not currently valid.");
        }

        var keyUsage = certificate.Extensions
            .OfType<X509KeyUsageExtension>()
            .SingleOrDefault();
        if (keyUsage is null
            || (keyUsage.KeyUsages & X509KeyUsageFlags.KeyEncipherment) == 0)
        {
            certificate.Dispose();
            throw new InvalidOperationException("Data Protection certificate must allow key encipherment.");
        }

        return certificate;
    }
}
