using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Infrastructure.Services;

internal static class Sha256Hasher
{
    public static string ComputeUpperHex(
        string value
    )
    {
        return Convert.ToHexString(
            SHA256.HashData(
                Encoding.UTF8.GetBytes(value ?? string.Empty)
            )
        );
    }

    public static string ComputeLowerHex(
        string value
    )
    {
        return Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(value ?? string.Empty)))
            .ToLowerInvariant();
    }

    public static string ComputeLowerHex(
        byte[] value
    )
    {
        return Convert.ToHexString(
                SHA256.HashData(value))
            .ToLowerInvariant();
    }
}
