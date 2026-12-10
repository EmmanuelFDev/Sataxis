using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IExternalDirectoryAuthenticator
{
    Task<ExternalDirectoryLoginResult> AuthenticateAsync(
        string login,
        string password,
        CancellationToken cancellationToken = default
    );

}
