using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Querying;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchOrganizationalPopulationResolver
{
    private readonly IApplicationDataSession _db;

    public CertificationWorkbenchOrganizationalPopulationResolver(
        IApplicationDataSession db
    )
    {
        _db = db;
    }

    public async Task<List<long>> ResolveOrganizationUnitPersonIdsAsync(
        long organizationUnitId,
        bool includeDescendants,
        CancellationToken cancellationToken
    )
    {
        var unitRows = await _db.QueryAll<OrganizationUnit>()
            .Where(x => !x.IsDeleted)
            .Select(x => new
            {
                x.Id,
                x.ParentOrganizationUnitId
            })
            .ToListAsync(cancellationToken);
        var organizationUnitIds = new HashSet<long>
        {
            organizationUnitId
        };

        if (includeDescendants)
        {
            var changed = true;
            while (changed)
            {
                changed = false;
                foreach (var row in unitRows.Where(x =>
                    x.ParentOrganizationUnitId.HasValue
                    && organizationUnitIds.Contains(x.ParentOrganizationUnitId.Value)))
                {
                    changed |= organizationUnitIds.Add(row.Id);
                }
            }
        }

        return await (
            from assignment in _db.QueryAll<PersonOrganizationalAssignment>()
                .OperationallyEffectiveAt(
                    _db,
                    DateTimeOffset.UtcNow
                )
            join pair in _db.QueryAll<OrganizationUnitPosition>()
                on assignment.OrganizationUnitPositionId equals pair.Id
            where !pair.IsDeleted
                && organizationUnitIds.Contains(pair.OrganizationUnitId)
            select assignment.PersonId
        )
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    public async Task<List<long>> ResolvePositionPersonIdsAsync(
        long positionId,
        CancellationToken cancellationToken
    )
    {
        return await (
            from assignment in _db.QueryAll<PersonOrganizationalAssignment>()
                .OperationallyEffectiveAt(
                    _db,
                    DateTimeOffset.UtcNow
                )
            join pair in _db.QueryAll<OrganizationUnitPosition>()
                on assignment.OrganizationUnitPositionId equals pair.Id
            where !pair.IsDeleted
                && pair.PositionId == positionId
            select assignment.PersonId
        )
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    public async Task<List<long>> ResolveLaborRolePersonIdsAsync(
        long laborRoleId,
        CancellationToken cancellationToken
    )
    {
        var directPersonIds = await _db.QueryAll<PersonAdditionalLaborRoleAssignment>()
            .Where(x => !x.IsDeleted
                && x.LaborRoleId == laborRoleId
                && x.Status == "Active"
                && (!x.ValidTo.HasValue || x.ValidTo > DateTimeOffset.UtcNow))
            .Select(x => x.PersonId)
            .ToListAsync(cancellationToken);
        var positionIds = await _db.QueryAll<PositionLaborRole>()
            .Where(x => !x.IsDeleted
                && x.LaborRoleId == laborRoleId
                && x.Status == "Active")
            .Select(x => x.PositionId)
            .ToListAsync(cancellationToken);
        var positionPersonIds = await (
            from assignment in _db.QueryAll<PersonOrganizationalAssignment>()
                .OperationallyEffectiveAt(
                    _db,
                    DateTimeOffset.UtcNow
                )
            join pair in _db.QueryAll<OrganizationUnitPosition>()
                on assignment.OrganizationUnitPositionId equals pair.Id
            where !pair.IsDeleted
                && positionIds.Contains(pair.PositionId)
            select assignment.PersonId
        )
            .Distinct()
            .ToListAsync(cancellationToken);
        var contextualPairs = await _db.QueryAll<OrganizationUnitPositionLaborRole>()
            .Where(x => !x.IsDeleted
                && x.LaborRoleId == laborRoleId)
            .Select(x => x.OrganizationUnitPositionId)
            .ToListAsync(cancellationToken);
        var contextualPersonIds = await _db.QueryAll<PersonOrganizationalAssignment>()
            .OperationallyEffectiveAt(
                _db,
                DateTimeOffset.UtcNow
            )
            .Where(x => contextualPairs.Contains(x.OrganizationUnitPositionId))
            .Select(x => x.PersonId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return directPersonIds
            .Concat(positionPersonIds)
            .Concat(contextualPersonIds)
            .Distinct()
            .ToList();
    }

}
