using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;

namespace YasinWorkshop.Api.Security;

public sealed record DataProtectionKeyRingMigrationResult(
    int KeyFilesScanned,
    int KeysEncrypted,
    int KeysAlreadyEncrypted);

public static class DataProtectionKeyRingEncryption
{
    public static DataProtectionKeyRingMigrationResult EncryptLegacyKeys(
        string keysDirectory,
        X509Certificate2 certificate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keysDirectory);
        ArgumentNullException.ThrowIfNull(certificate);

        Directory.CreateDirectory(keysDirectory);

        var keyFiles = Directory.GetFiles(keysDirectory, "key-*.xml", SearchOption.TopDirectoryOnly);
        var encrypted = 0;
        var alreadyEncrypted = 0;

        foreach (var keyFile in keyFiles)
        {
            var document = XDocument.Load(keyFile, LoadOptions.PreserveWhitespace);
            var root = document.Root;
            if (root is null)
            {
                continue;
            }

            var masterKey = root.Descendants()
                .FirstOrDefault(element => element.Name.LocalName == "masterKey");
            if (masterKey is null)
            {
                continue;
            }

            var innerDescriptor = masterKey.Parent;
            if (innerDescriptor is null)
            {
                continue;
            }

            var encryptedChild = innerDescriptor.Elements()
                .FirstOrDefault(element => element.Name.LocalName == "encryptedSecret");
            if (encryptedChild is not null)
            {
                alreadyEncrypted++;
                continue;
            }

            var value = masterKey.Elements()
                .FirstOrDefault(element => element.Name.LocalName == "value");
            if (value is null || string.IsNullOrWhiteSpace(value.Value))
            {
                continue;
            }

            var plaintextMasterKey = new XElement(masterKey);
            var encryptor = new CertificateXmlEncryptor(certificate, NullLoggerFactory.Instance);
            var encryptedXml = encryptor.Encrypt(plaintextMasterKey);
            XNamespace protectionNamespace = "http://schemas.asp.net/2015/03/dataProtection";
            var decryptorTypeName = encryptedXml.DecryptorType?.AssemblyQualifiedName
                ?? typeof(Microsoft.AspNetCore.DataProtection.XmlEncryption.EncryptedXmlDecryptor)
                    .AssemblyQualifiedName;
            if (string.IsNullOrWhiteSpace(decryptorTypeName))
            {
                throw new InvalidOperationException("Unable to resolve the Data Protection XML decryptor type.");
            }

            var encryptedSecret = new XElement(
                protectionNamespace + "encryptedSecret",
                new XAttribute(
                    "decryptorType",
                    decryptorTypeName),
                new XElement(encryptedXml.EncryptedElement));

            masterKey.Remove();
            innerDescriptor.Add(encryptedSecret);

            var temporaryPath = keyFile + ".migration-" + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                document.Save(temporaryPath, SaveOptions.DisableFormatting);
                File.Move(temporaryPath, keyFile, true);
                encrypted++;
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }

        return new DataProtectionKeyRingMigrationResult(
            keyFiles.Length,
            encrypted,
            alreadyEncrypted);
    }
}
