using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IJwtTokenFactory
{
    LoginResponse CreateToken(
        SysUser user,
        IReadOnlyList<string> roles,
        int? expirationMinutes = null,
        string? externalDirectoryRevision = null,
        IReadOnlyList<string>? groups = null,
        IReadOnlyList<string>? externalGroupAccountNames = null,
        Guid? directoryAuthorizationSessionId = null,
        Guid? administrativeRecoveryRevision = null
    );

}
