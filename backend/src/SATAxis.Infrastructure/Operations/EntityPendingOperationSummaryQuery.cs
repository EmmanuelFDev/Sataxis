using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Visibilidad de solicitudes; los bloqueos siguen perteneciendo a la entidad de la tarea.</summary>
internal static class EntityPendingOperationSummaryQuery
{
    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> VisibleAsync(
        SataxisDbContext db, string type, IReadOnlyDictionary<long, Guid> owners, CancellationToken ct)
        => await VisibleAsync(db, type, owners,
            await GovernedOperationSummaryQuery.LatestByEntityAsync(db, type, owners, ct), ct);

    internal static Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> VisibleAsync(
        IApplicationDataSession session, string type, IReadOnlyDictionary<long, Guid> owners,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> own, CancellationToken ct)
        => session is EfApplicationDataSession ef ? VisibleAsync(ef.Context, type, owners, own, ct)
            : Task.FromResult<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>>(
                owners.Keys.ToDictionary(id => id, id => own.GetValueOrDefault(id) ?? []));

    internal static async Task<IReadOnlyList<GovernedOperationSummaryDto>> ForEntityAsync(SataxisDbContext db,
        string type, long id, Guid publicId, IReadOnlyList<GovernedOperationSummaryDto> own, CancellationToken ct)
        => (await VisibleAsync(db, type, new Dictionary<long, Guid> { [id] = publicId },
            new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> { [id] = own }, ct)).GetValueOrDefault(id) ?? [];

    internal static bool Supports(string type) => type is nameof(Person) or nameof(PersonOrganizationalAssignment) or nameof(OrganizationUnitPosition)
        || OrganizationRelatedOperationSummaryQuery.Supports(type)
        || TechnicalRelatedOperationSummaryQuery.Supports(type) || CertificationRelatedOperationSummaryQuery.Supports(type)
        || SecurityRelatedOperationSummaryQuery.Supports(type) || type == nameof(AccessDeviation);

    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> VisibleAsync(
        SataxisDbContext db, string type, IReadOnlyDictionary<long, Guid> owners,
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> own, CancellationToken ct, bool ownAlreadyProjected = false)
    {
        if (type is nameof(PersonOrganizationalAssignment) or nameof(OrganizationUnitPosition))
        {
            var relationships = await FormalRelationshipPendingOperationQuery.LoadAsync(db, type, owners, ct);
            return owners.Keys.ToDictionary(id => id,
                id => RelatedOperationSummaryQuery.Combine(own.GetValueOrDefault(id) ?? [], relationships.GetValueOrDefault(id)));
        }
        if (OrganizationRelatedOperationSummaryQuery.Supports(type))
            return await OrganizationRelatedOperationSummaryQuery.VisibleAsync(db, type, owners, own, ct);
        var related = type switch
        {
            nameof(Person) => await PersonRelatedOperationSummaryQuery.LoadAsync(db, owners.Keys.ToArray(), ct),
            nameof(AccessDeviation) => await LoadAccessDeviationRelatedAsync(db, owners, ct),
            _ when TechnicalRelatedOperationSummaryQuery.Supports(type)
                => await TechnicalRelatedOperationSummaryQuery.LoadAsync(db, type, owners, ct, ownAlreadyProjected),
            _ when CertificationRelatedOperationSummaryQuery.Supports(type)
                => await CertificationRelatedOperationSummaryQuery.LoadAsync(db, type, owners, ct),
            _ when SecurityRelatedOperationSummaryQuery.Supports(type)
                => await SecurityRelatedOperationSummaryQuery.LoadAsync(db, type, owners, ct),
            _ => new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>()
        };
        var visible = owners.Keys.ToDictionary(id => id,
            id => RelatedOperationSummaryQuery.Combine(own.GetValueOrDefault(id) ?? [], related.GetValueOrDefault(id)));
        if (type == nameof(Person))
            visible = await CollapseAccountPreparationsAsync(db, visible, ct);
        if (!PendingOperationVisibilityPolicy.IncludesIndependentAccess(type)) return visible;
        var access = type == nameof(Person)
            ? await PersonIndependentAccessOperationQuery.LoadAsync(db, visible, ct)
            : await IndependentAccessOperationSummaryQuery.LoadAsync(db, type, visible, ct);
        return owners.Keys.ToDictionary(id => id,
            id => RelatedOperationSummaryQuery.Combine(visible[id], access.GetValueOrDefault(id)));
    }

    private static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LoadAccessDeviationRelatedAsync(
        SataxisDbContext db, IReadOnlyDictionary<long, Guid> owners, CancellationToken ct)
    {
        var certification = await CertificationRelatedOperationSummaryQuery.LoadAsync(
            db, nameof(AccessDeviation), owners, ct);
        var recipientSelection = await AccessDeviationRelatedOperationSummaryQuery.LoadAsync(db, owners, ct);
        return owners.Keys.ToDictionary(id => id,
            id => RelatedOperationSummaryQuery.Combine(
                certification.GetValueOrDefault(id) ?? [],
                recipientSelection.GetValueOrDefault(id)));
    }

    private static async Task<Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> CollapseAccountPreparationsAsync(
        SataxisDbContext db, Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> visible, CancellationToken ct)
    {
        var publicIds = visible.Values.SelectMany(operations => operations).Select(operation => operation.TaskId).Distinct().ToArray();
        if (publicIds.Length == 0) return visible;
        var tasks = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .Where(item => !item.IsDeleted && publicIds.Contains(item.PublicId)
                && item.EntityType == nameof(Person) && item.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && item.ParentExecutionQueueItemId.HasValue).ToArrayAsync(ct);
        var preparations = tasks.Where(item => ApplicationConnectorAccountRecipientAccessService.IsAccountCreationPlan(item.PayloadJson)).ToArray();
        if (preparations.Length == 0) return visible;
        var ancestors = await GovernedOperationSummaryQuery.WithAncestorsAsync(db, preparations, ct);
        return visible.ToDictionary(pair => pair.Key, pair =>
        {
            var displayed = pair.Value.Select(operation => operation.TaskId).ToHashSet();
            var collapsed = new HashSet<Guid>();
            foreach (var preparation in preparations.Where(item => displayed.Contains(item.PublicId)))
            {
                var task = preparation;
                var visited = new HashSet<long> { task.Id };
                while (task.ParentExecutionQueueItemId is long parentId && visited.Add(parentId)
                    && ancestors.TryGetValue(parentId, out var parent) && !parent.IsDeleted)
                {
                    if (displayed.Contains(parent.PublicId)) { collapsed.Add(preparation.PublicId); break; }
                    task = parent;
                }
            }
            return (IReadOnlyList<GovernedOperationSummaryDto>)pair.Value.Where(operation => !collapsed.Contains(operation.TaskId)).ToArray();
        });
    }
}
