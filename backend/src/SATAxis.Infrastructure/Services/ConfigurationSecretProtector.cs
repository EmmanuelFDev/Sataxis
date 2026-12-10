using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Configuration;

namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Protects enterprise configuration secrets before they are persisted.
/// Windows installations use DPAPI with LocalMachine scope so IIS and the
/// SATAxis Worker can decrypt the same value without storing an application key.
/// A keyed AES-GCM fallback is available for non-Windows deployments.
/// </summary>
public sealed class ConfigurationSecretProtector : IConfigurationSecretProtector
{
    private const string DpapiPrefix = "sataxis:dpapi:v1:";
    private const string AesPrefix = "sataxis:aesgcm:v1:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SATAxis.Enterprise.Configuration.v1");
    private readonly IConfiguration _configuration;

    public ConfigurationSecretProtector(
        IConfiguration configuration
    )
    {
        _configuration = configuration;
    }

    public bool IsProtected(
        string? value
    )
    {
        return !string.IsNullOrWhiteSpace(value)
           && (value.StartsWith(DpapiPrefix, StringComparison.Ordinal)
               || value.StartsWith(AesPrefix, StringComparison.Ordinal));
    }

    public string Protect(
        string? plainText
    )
    {
        if (string.IsNullOrEmpty(plainText) || IsProtected(plainText))
        {
            return plainText ?? string.Empty;
        }

        var clearBytes = Encoding.UTF8.GetBytes(plainText);
        if (OperatingSystem.IsWindows())
        {
            var protectedBytes = ProtectedData.Protect(clearBytes, Entropy, DataProtectionScope.LocalMachine);
            CryptographicOperations.ZeroMemory(clearBytes);
            return DpapiPrefix + Convert.ToBase64String(protectedBytes);
        }

        var key = ResolvePortableKey();
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[clearBytes.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, tag.Length))
        {
            aes.Encrypt(nonce, clearBytes, cipher, tag, Entropy);
        }
        CryptographicOperations.ZeroMemory(clearBytes);
        CryptographicOperations.ZeroMemory(key);
        return string.Concat(
            AesPrefix,
            Convert.ToBase64String(nonce), ":",
            Convert.ToBase64String(tag), ":",
            Convert.ToBase64String(cipher));
    }

    public string Unprotect(
        string? protectedOrPlainText
    )
    {
        if (string.IsNullOrEmpty(protectedOrPlainText))
        {
            return string.Empty;
        }

        if (protectedOrPlainText.StartsWith(DpapiPrefix, StringComparison.Ordinal))
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("El secreto fue protegido con DPAPI y solo puede abrirse en el servidor Windows donde fue configurado.");
            }

            var payload = Convert.FromBase64String(protectedOrPlainText[DpapiPrefix.Length..]);
            var clearBytes = ProtectedData.Unprotect(payload, Entropy, DataProtectionScope.LocalMachine);
            try
            {
                return Encoding.UTF8.GetString(clearBytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(clearBytes);
            }
        }

        if (protectedOrPlainText.StartsWith(AesPrefix, StringComparison.Ordinal))
        {
            var parts = protectedOrPlainText[AesPrefix.Length..].Split(':');
            if (parts.Length != 3)
            {
                throw new CryptographicException("El secreto protegido tiene un formato inválido.");
            }
            var nonce = Convert.FromBase64String(parts[0]);
            var tag = Convert.FromBase64String(parts[1]);
            var cipher = Convert.FromBase64String(parts[2]);
            var clearBytes = new byte[cipher.Length];
            var key = ResolvePortableKey();
            try
            {
                using var aes = new AesGcm(key, tag.Length);
                aes.Decrypt(nonce, cipher, tag, clearBytes, Entropy);
                return Encoding.UTF8.GetString(clearBytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(clearBytes);
                CryptographicOperations.ZeroMemory(key);
            }
        }

        // Compatibility path for unprefixed values. The next save migrates them
        // to the protected format without breaking the current configuration.
        return protectedOrPlainText;
    }

    private byte[] ResolvePortableKey()
    {
        var configured = _configuration["SATAxis:ConfigurationSecretKey"]
                         ?? Environment.GetEnvironmentVariable("SATAXIS_CONFIGURATION_SECRET_KEY");
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException(
                "Configure SATAxis:ConfigurationSecretKey o SATAXIS_CONFIGURATION_SECRET_KEY para proteger secretos fuera de Windows.");
        }

        try
        {
            var decoded = Convert.FromBase64String(configured.Trim());
            if (decoded.Length == 32)
            {
                return decoded;
            }
            CryptographicOperations.ZeroMemory(decoded);
        }
        catch (FormatException)
        {
            // A passphrase is accepted and deterministically expanded to 256 bits.
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(configured));
    }
}
