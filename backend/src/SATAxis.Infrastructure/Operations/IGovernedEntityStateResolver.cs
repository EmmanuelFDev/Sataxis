using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

public interface IGovernedEntityStateResolver
{
    string ResourceType { get; }
    Task<IReadOnlyDictionary<long, Guid>> ResolvePublicIdsAsync(
        IReadOnlyCollection<long> entityIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GovernedEntityStateDto>> GetManyAsync(IReadOnlyCollection<Guid> entityIds, CancellationToken cancellationToken = default);

    Task<GovernedEntityStateDto> GetAsync(
        Guid entityId,
        CancellationToken cancellationToken = default);
}
