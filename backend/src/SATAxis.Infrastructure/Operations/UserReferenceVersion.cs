using System.Security.Cryptography;
using System.Text.Json;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class UserReferenceVersion
{
    private const string Prefix = "user-ref-v1:";

    // Los tiempos de ingreso y sincronización son actividad, no autoridad.
    // La definición del propio Usuario también protege sus credenciales.
    internal static string Capture(SysUser user, bool ownDefinition = false)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            user.PublicId, user.Username, user.DisplayName, user.Email, user.IsActive,
            user.IsDeleted, user.CreationPending, user.PersonId, user.AuthenticationSource,
            user.UserType, user.ExternalObjectId, user.ExternalDistinguishedName,
            user.ExternalSecurityIdentifier, user.AllowLocalPasswordFallback,
            user.MustChangePassword, user.LockedUntil, user.FailedLoginAttempts,
            Password = ownDefinition ? user.PasswordHash : null,
            Metadata = ownDefinition ? user.PasswordMetadata : null
        });
        return Prefix + Convert.ToHexString(SHA256.HashData(bytes));
    }

    internal static byte[] Collection(string scope, long ownerId, IEnumerable<SysUser> users, IEnumerable<BaseEntity> links)
        => SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Links = CollectionSnapshotVersion.Create(scope, ownerId, links),
            Users = users.OrderBy(x => x.Id).Select(x => new { x.Id, Version = Capture(x) })
        }));

    internal static bool IsProjected(string frozen)
        => frozen.Contains(Prefix, StringComparison.Ordinal);
}
