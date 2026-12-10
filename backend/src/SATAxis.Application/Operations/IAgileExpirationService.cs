using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IAgileExpirationService
{
    Task<IReadOnlyList<AgileExpirationPolicyDto>> GetPoliciesAsync(
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> UpdatePolicyAsync(
        string sourceType,
        Guid? sourceId,
        PutAgileExpirationPolicyRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> PatchPolicyAsync(string sourceType, Guid? sourceId,
        System.Text.Json.JsonElement payload, CancellationToken cancellationToken = default);

    Task<UseCaseResponse> RemoveOverrideAsync(
        string sourceType,
        Guid sourceId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ExtendAsync(
        Guid taskId,
        ExtendAgileExpirationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> AcknowledgeAsync(
        Guid taskId,
        CancellationToken cancellationToken = default
    );

    Task<int> DiscoverDueAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken = default
    );
}
