using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Application.Lookups;

namespace SATAxis.Application.Certification;

public interface ICertificationScopeResolver
{
    Task<PagedResult<EnterpriseLookupItem>> SearchOptionsAsync(
        CertificationScopeOptionsRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<EnterpriseLookupItem>> GetOptionsByIdsAsync(
        string type,
        IReadOnlyList<Guid>? ids,
        CancellationToken cancellationToken = default
    );

    Task<CertificationResolvedScope> ResolveAsync(
        IReadOnlyList<CertificationScopeDimension>? dimensions,
        CancellationToken cancellationToken = default
    );

    Task<CertificationResolvedDefinitionScope> ResolveDefinitionAsync(
        CertificationScopeDefinition definition,
        CancellationToken cancellationToken = default
    );
}
