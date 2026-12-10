namespace SATAxis.Application.Operations;

public interface IGovernedEntityStateQueryService
{
    Task<IReadOnlyDictionary<long, Guid>?> ResolvePublicIdsAsync(
        string entityType,
        IReadOnlyCollection<long> entityIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GovernedEntityStateDto>?> GetManyAsync(string entityType,
        IReadOnlyCollection<Guid> entityIds, CancellationToken cancellationToken = default);

    Task<GovernedEntityStateDto?> GetAsync(
        string entityType,
        Guid entityId,
        CancellationToken cancellationToken = default);
}
