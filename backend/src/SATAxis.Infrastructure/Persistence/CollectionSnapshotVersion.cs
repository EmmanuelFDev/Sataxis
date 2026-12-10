using System.Security.Cryptography;
using SATAxis.Domain.Common;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>Versión opaca de una instantánea: ámbito, propietario y filas persistidas, incluso para colecciones vacías.</summary>
internal static class CollectionSnapshotVersion
{
    public static byte[] Create(string scope, long ownerId, params IEnumerable<BaseEntity>[] collections)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(scope);
        writer.Write(ownerId);
        foreach (var collection in collections)
        {
            var rows = collection.OrderBy(row => row.Id).ToArray();
            writer.Write(rows.Length);
            foreach (var row in rows)
            {
                writer.Write(row.Id);
                writer.Write(row.RowVersion.Length);
                writer.Write(row.RowVersion);
            }
        }
        writer.Flush();
        return SHA256.HashData(stream.ToArray());
    }
}
