using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface ISysUserIdentityResolver
{
    Task<SysUserSessionState?> ReadActiveSessionAsync(
        Guid publicId,
        CancellationToken cancellationToken = default
    );

    Task<long?> ResolveActiveInternalIdAsync(
        Guid publicId,
        CancellationToken cancellationToken = default
    );
}

/// <summary>Estado vigente necesario para validar una sesión; no carga la ficha administrativa.</summary>
public sealed record SysUserSessionState(
    long InternalId, Guid PublicId, string AuthenticationSource, string UserType, Guid? AdministrativeRecoveryRevision = null);
