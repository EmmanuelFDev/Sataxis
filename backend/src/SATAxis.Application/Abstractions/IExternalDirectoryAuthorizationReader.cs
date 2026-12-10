using SATAxis.Application.Auth;

namespace SATAxis.Application.Abstractions;

public interface IExternalDirectoryAuthorizationReader
{
    Task<ExternalDirectoryLoginResult> ReadAuthorizationAsync(string login, string expectedObjectId,
        string expectedSecurityIdentifier, CancellationToken cancellationToken = default);
}
