using System.Security.Cryptography;
using SATAxis.Application.Abstractions;

namespace SATAxis.Infrastructure.Auth;

/// <summary>
/// PBKDF2-SHA256 con formato versionado y validación defensiva.
/// Los límites evitan que un hash manipulado provoque consumo excesivo de CPU o memoria.
/// </summary>
public sealed class Pbkdf2PasswordHasher : IPasswordHasher
{
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 600_000;
    private const int MinimumAcceptedIterations = 100_000;
    private const int MaximumAcceptedIterations = 2_000_000;
    private const int MaximumPasswordCharacters = 1_024;
    private const int MaximumEncodedHashCharacters = 512;

    public string HashPassword(
        string password
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        if (password.Length > MaximumPasswordCharacters)
        {
            throw new ArgumentException($"La contraseña no puede superar {MaximumPasswordCharacters} caracteres.", nameof(password));
        }

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[]? hash = null;
        try
        {
            hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
            return $"PBKDF2-SHA256.{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
        }
        finally
        {
            CryptographicOperations.ZeroMemory(salt);
            if (hash is not null)
            {
                CryptographicOperations.ZeroMemory(hash);
            }
        }
    }

    public bool VerifyPassword(
        string password,
        string storedHash
    )
    {
        if (string.IsNullOrEmpty(password)
            || password.Length > MaximumPasswordCharacters
            || string.IsNullOrWhiteSpace(storedHash)
            || storedHash.Length > MaximumEncodedHashCharacters)
        {
            return false;
        }

        byte[]? salt = null;
        byte[]? expectedHash = null;
        byte[]? actualHash = null;
        try
        {
            var parts = storedHash.Split('.', StringSplitOptions.None);
            if (parts.Length != 4 || !string.Equals(parts[0], "PBKDF2-SHA256", StringComparison.Ordinal))
            {
                return false;
            }
            if (!int.TryParse(parts[1], out var iterations)
                || iterations < MinimumAcceptedIterations
                || iterations > MaximumAcceptedIterations)
            {
                return false;
            }

            salt = Convert.FromBase64String(parts[2]);
            expectedHash = Convert.FromBase64String(parts[3]);
            if (salt.Length != SaltSize || expectedHash.Length != KeySize)
            {
                return false;
            }

            actualHash = Rfc2898DeriveBytes.Pbkdf2(
                password, salt, iterations, HashAlgorithmName.SHA256, KeySize);
            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        catch (Exception ex) when (ex is FormatException
                                   or ArgumentException
                                   or CryptographicException
                                   or OverflowException)
        {
            return false;
        }
        finally
        {
            if (salt is not null)
            {
                CryptographicOperations.ZeroMemory(salt);
            }
            if (expectedHash is not null)
            {
                CryptographicOperations.ZeroMemory(expectedHash);
            }
            if (actualHash is not null)
            {
                CryptographicOperations.ZeroMemory(actualHash);
            }
        }
    }
}
