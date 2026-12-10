using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

public sealed class GovernedEntityStateQueryService : IGovernedEntityStateQueryService
{
    private readonly IReadOnlyDictionary<string, IGovernedEntityStateResolver> _resolvers;

    public GovernedEntityStateQueryService(IEnumerable<IGovernedEntityStateResolver> resolvers)
    {
        _resolvers = resolvers.ToDictionary(
            resolver => resolver.ResourceType,
            StringComparer.OrdinalIgnoreCase);
    }

    public Task<IReadOnlyDictionary<long, Guid>?> ResolvePublicIdsAsync(
        string entityType,
        IReadOnlyCollection<long> entityIds,
        CancellationToken cancellationToken = default)
        => _resolvers.TryGetValue(entityType.Trim(), out var resolver)
            ? ResolveAsync(resolver, entityIds, cancellationToken)
            : Task.FromResult<IReadOnlyDictionary<long, Guid>?>(null);

    private static async Task<IReadOnlyDictionary<long, Guid>?> ResolveAsync(
        IGovernedEntityStateResolver resolver,
        IReadOnlyCollection<long> entityIds,
        CancellationToken cancellationToken)
        => await resolver.ResolvePublicIdsAsync(entityIds, cancellationToken);

    public async Task<GovernedEntityStateDto?> GetAsync(
        string entityType,
        Guid entityId,
        CancellationToken cancellationToken = default)
    {
        return _resolvers.TryGetValue(entityType.Trim(), out var resolver)
            ? await resolver.GetAsync(entityId, cancellationToken)
            : null;
    }

    public async Task<IReadOnlyList<GovernedEntityStateDto>?> GetManyAsync(string entityType,
        IReadOnlyCollection<Guid> entityIds, CancellationToken cancellationToken = default)
        => _resolvers.TryGetValue(entityType.Trim(), out var resolver)
            ? await resolver.GetManyAsync(entityIds.Where(id => id != Guid.Empty).Distinct().ToArray(), cancellationToken) : null;
}
