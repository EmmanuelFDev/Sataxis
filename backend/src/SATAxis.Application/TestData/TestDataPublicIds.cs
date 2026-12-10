using System.Security.Cryptography;
using System.Text;
using SATAxis.Domain.Common;

namespace SATAxis.Application.TestData;

/// <summary>
/// Genera identificadores UUID v5 estables para datos controlados por SATAxis.
/// </summary>
public static class TestDataPublicIds
{
    public static readonly Guid NamespaceId = new("940256a4-5b75-5550-b1a9-c3137d644769");

    public static Guid For<TEntity>(
        params string[] keyParts
    )
        where TEntity : PublicEntity
    {
        return For(typeof(TEntity).Name, keyParts);
    }

    public static Guid For(
        string entityName,
        params string[] keyParts
    )
    {
        var canonicalName = CanonicalName(entityName, keyParts);
        return CreateGuid(NamespaceId, canonicalName);
    }

    public static Guid ForSet<TEntity>(string? setIdentifier, params string[] keyParts)
        where TEntity : PublicEntity
    {
        var identifier = TestDataSetIdentifier.Normalize(setIdentifier);
        if (TestDataSetIdentifier.Equals(identifier, TestDataSetIdentifier.Default)) return For<TEntity>(keyParts);
        // Hexadecimal conserva también los espacios interiores del identificador;
        // la normalización histórica de claves no puede hacer colisionar dos sets.
        var setKey = Convert.ToHexString(Encoding.UTF8.GetBytes(identifier.ToLowerInvariant()));
        return CreateGuid(For("TestDataSet", setKey), CanonicalName(typeof(TEntity).Name, keyParts));
    }

    private static Guid CreateGuid(Guid namespaceId, string canonicalName)
    {
        var namespaceBytes = namespaceId.ToByteArray();
        SwapGuidByteOrder(namespaceBytes);

        var nameBytes = Encoding.UTF8.GetBytes(canonicalName);
        var hashInput = new byte[namespaceBytes.Length + nameBytes.Length];
        Buffer.BlockCopy(namespaceBytes, 0, hashInput, 0, namespaceBytes.Length);
        Buffer.BlockCopy(nameBytes, 0, hashInput, namespaceBytes.Length, nameBytes.Length);

        var hash = SHA1.HashData(hashInput);
        var guidBytes = new byte[16];
        Buffer.BlockCopy(hash, 0, guidBytes, 0, guidBytes.Length);
        guidBytes[6] = (byte)((guidBytes[6] & 0x0f) | 0x50);
        guidBytes[8] = (byte)((guidBytes[8] & 0x3f) | 0x80);
        SwapGuidByteOrder(guidBytes);
        return new Guid(guidBytes);
    }

    public static string CanonicalName(
        string entityName,
        params string[] keyParts
    )
    {
        var normalizedEntityName = NormalizeComponent(entityName, nameof(entityName));
        if (normalizedEntityName.Contains(':', StringComparison.Ordinal))
        {
            throw new ArgumentException("El nombre de entidad no puede contener dos puntos.", nameof(entityName));
        }
        if (keyParts is null || keyParts.Length == 0)
        {
            throw new ArgumentException("Debe informarse al menos una parte de la clave funcional.", nameof(keyParts));
        }

        var builder = new StringBuilder("sataxis:test-data:")
            .Append(normalizedEntityName);
        foreach (var keyPart in keyParts)
        {
            var normalizedPart = NormalizeComponent(keyPart, nameof(keyParts));
            builder.Append(':')
                .Append(Encoding.UTF8.GetByteCount(normalizedPart))
                .Append(':')
                .Append(normalizedPart);
        }

        return builder.ToString();
    }

    private static string NormalizeComponent(
        string value,
        string parameterName
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("La clave funcional no puede estar vacía.", parameterName);
        }

        var normalized = value.Normalize(NormalizationForm.FormC).Trim().ToLowerInvariant();
        var builder = new StringBuilder(normalized.Length);
        var pendingSpace = false;
        foreach (var character in normalized)
        {
            if (char.IsWhiteSpace(character))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
            }
            builder.Append(character);
            pendingSpace = false;
        }

        return builder.ToString();
    }

    private static void SwapGuidByteOrder(
        byte[] bytes
    )
    {
        Swap(bytes, 0, 3);
        Swap(bytes, 1, 2);
        Swap(bytes, 4, 5);
        Swap(bytes, 6, 7);
    }

    private static void Swap(
        byte[] bytes,
        int left,
        int right
    )
    {
        (bytes[left], bytes[right]) = (bytes[right], bytes[left]);
    }
}
