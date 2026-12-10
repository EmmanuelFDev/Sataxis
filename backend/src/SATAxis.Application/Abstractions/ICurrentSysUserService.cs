using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface ICurrentSysUserService
{
    long? SysUserId => null;
    // Existe sólo en un envío de escritura de la API. El servidor decide el ejecutor.
    Guid? ModelSubmissionKey => null;
    string? ModelSubmissionProof => null;
    void MarkLocalSubmission(string entityType) { }
    Guid? SysUserPublicId { get; }
    string Username { get; }
    IReadOnlyList<string> Roles { get; }
    IReadOnlyList<string> Groups => Array.Empty<string>();
    IReadOnlyList<string> ExternalGroupAccountNames => Array.Empty<string>();
    Guid? DirectoryAuthorizationSessionId => null;
    string? DirectoryAuthorizationRevision => null;
    string IpAddress { get; }
    string UserAgent { get; }
    string CorrelationId { get; }
    string RequestPath { get; }
    string HttpMethod { get; }
}
