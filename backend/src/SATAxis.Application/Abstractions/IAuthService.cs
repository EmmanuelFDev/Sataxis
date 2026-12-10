using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IAuthService
{
    Task<LoginResponse> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default
    );

    Task<CurrentSysUserDto> GetCurrentSysUserAsync(
        CancellationToken cancellationToken = default
    );
}
