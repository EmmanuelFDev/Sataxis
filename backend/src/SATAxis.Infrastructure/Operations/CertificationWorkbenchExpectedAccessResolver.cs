using SATAxis.Application.Abstractions;
using SATAxis.Application.Persistence;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Querying;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchExpectedAccessResolver
{
    private readonly IApplicationDataSession _db;
    private readonly IEffectiveAccessCalculationService _effectiveAccess;

    public CertificationWorkbenchExpectedAccessResolver(
        IApplicationDataSession db,
        IEffectiveAccessCalculationService effectiveAccess
    )
    {
        _db = db;
        _effectiveAccess = effectiveAccess;
    }

    public async Task<CertificationWorkbenchExpectedAccessIds> ResolveForPeopleAsync(
        IReadOnlyCollection<long> personIds,
        CancellationToken cancellationToken
    )
    {
        var links = await ResolveLinksForPeopleAsync(
            personIds,
            cancellationToken
        );

        return new CertificationWorkbenchExpectedAccessIds(
            links
                .Where(x => x.TechnicalRoleId.HasValue)
                .Select(x => x.TechnicalRoleId!.Value)
                .ToHashSet(),
            links
                .Where(x => x.TechnicalPermissionId.HasValue)
                .Select(x => x.TechnicalPermissionId!.Value)
                .ToHashSet()
        );
    }

    public async Task<IReadOnlyList<CertificationWorkbenchExpectedAccessLink>> ResolveLinksForPeopleAsync(
        IReadOnlyCollection<long> personIds,
        CancellationToken cancellationToken
    )
    {
        var links = new List<CertificationWorkbenchExpectedAccessLink>();
        if (personIds.Count == 0)
        {
            return links;
        }

        var activeAt = DateTimeOffset.UtcNow;
        var filtered = (await _db.QueryAll<PersonAccessExclusion>().Where(r => !r.IsDeleted && personIds.Contains(r.PersonId))
            .Select(r => r.PersonId).Distinct().ToListAsync(cancellationToken)).ToHashSet();
        var personOrganizationAssignments = await (
            from assignment in _db.QueryAll<PersonOrganizationalAssignment>()
                .OperationallyEffectiveAt(
                    _db,
                    activeAt
                )
            join unitPosition in _db.QueryAll<OrganizationUnitPosition>()
                on assignment.OrganizationUnitPositionId equals unitPosition.Id
            where !unitPosition.IsDeleted
                && personIds.Contains(assignment.PersonId)
            select new
            {
                assignment.PersonId,
                assignment.OrganizationUnitPositionId,
                unitPosition.PositionId
            }
        )
            .ToListAsync(cancellationToken);
        var positionIdsForPeople = personOrganizationAssignments
            .Select(x => x.PositionId)
            .Distinct()
            .ToList();
        var unitPositionIdsForPeople = personOrganizationAssignments
            .Select(x => x.OrganizationUnitPositionId)
            .Distinct()
            .ToList();
        var positionLaborLinks = positionIdsForPeople.Count == 0
            ? new List<PositionLaborRole>()
            : await _db.QueryAll<PositionLaborRole>()
                .Where(x => !x.IsDeleted
                    && positionIdsForPeople.Contains(x.PositionId)
                    && x.Status == "Active")
                .ToListAsync(cancellationToken);
        var contextualLaborLinks = unitPositionIdsForPeople.Count == 0
            ? new List<OrganizationUnitPositionLaborRole>()
            : await _db.QueryAll<OrganizationUnitPositionLaborRole>()
                .Where(x => !x.IsDeleted
                    && unitPositionIdsForPeople.Contains(x.OrganizationUnitPositionId)
                    && x.Status == "Active"
                    && (!x.ValidTo.HasValue || x.ValidTo > activeAt))
                .ToListAsync(cancellationToken);
        var directLaborLinks = await _db.QueryAll<PersonAdditionalLaborRoleAssignment>()
            .Where(x => !x.IsDeleted
                && personIds.Contains(x.PersonId)
                && x.Status == "Active"
                && (!x.ValidTo.HasValue || x.ValidTo > activeAt))
            .ToListAsync(cancellationToken);
        var laborRoleIdsForPeople = directLaborLinks
            .Select(x => x.LaborRoleId)
            .Concat(positionLaborLinks.Select(x => x.LaborRoleId))
            .Concat(contextualLaborLinks.Select(x => x.LaborRoleId))
            .Distinct()
            .ToList();
        var roleRequirements = laborRoleIdsForPeople.Count == 0
            ? new List<LaborRoleTechnicalRoleRequirement>()
            : await _db.QueryAll<LaborRoleTechnicalRoleRequirement>()
                .Where(x =>
                    !x.IsDeleted
                    && laborRoleIdsForPeople.Contains(x.LaborRoleId))
                .ToListAsync(cancellationToken);
        var permissionRequirements = laborRoleIdsForPeople.Count == 0
            ? new List<LaborRoleTechnicalPermissionRequirement>()
            : await _db.QueryAll<LaborRoleTechnicalPermissionRequirement>()
                .Where(x =>
                    !x.IsDeleted
                    && laborRoleIdsForPeople.Contains(x.LaborRoleId))
                .ToListAsync(cancellationToken);
        var laborRoleIdsByPosition = positionLaborLinks
            .GroupBy(x => x.PositionId)
            .ToDictionary(
                x => x.Key,
                x => x.Select(y => y.LaborRoleId)
                    .Distinct()
                    .ToArray()
            );
        var laborRoleIdsByUnitPosition = contextualLaborLinks
            .GroupBy(x => x.OrganizationUnitPositionId)
            .ToDictionary(
                x => x.Key,
                x => x.Select(y => y.LaborRoleId)
                    .Distinct()
                    .ToArray()
            );

        foreach (var personId in personIds)
        {
            if (filtered.Contains(personId)) continue;
            var effectiveLaborRoleIds = directLaborLinks
                .Where(x => x.PersonId == personId)
                .Select(x => x.LaborRoleId)
                .ToHashSet();
            foreach (var assignment in personOrganizationAssignments.Where(x =>
                x.PersonId == personId))
            {
                if (laborRoleIdsByPosition.TryGetValue(
                    assignment.PositionId,
                    out var positionLaborRoleIds
                ))
                {
                    effectiveLaborRoleIds.UnionWith(positionLaborRoleIds);
                }

                if (laborRoleIdsByUnitPosition.TryGetValue(
                    assignment.OrganizationUnitPositionId,
                    out var contextualLaborRoleIds
                ))
                {
                    effectiveLaborRoleIds.UnionWith(contextualLaborRoleIds);
                }
            }

            links.AddRange(roleRequirements
                .Where(x => effectiveLaborRoleIds.Contains(x.LaborRoleId))
                .Select(x => new CertificationWorkbenchExpectedAccessLink(
                    personId,
                    x.TechnicalRoleId,
                    null
                )));
            links.AddRange(permissionRequirements
                .Where(x => effectiveLaborRoleIds.Contains(x.LaborRoleId))
                .Select(x => new CertificationWorkbenchExpectedAccessLink(
                    personId,
                    null,
                    x.TechnicalPermissionId
                )));
        }

        await AddAgileExpectedAccessLinksAsync(
            personIds,
            links,
            filtered,
            cancellationToken
        );

        return links;
    }

    public async Task<HashSet<long>> ResolvePersonIdsForTechnicalAccessAsync(
        long? technicalRoleId,
        long? technicalPermissionId,
        CancellationToken cancellationToken
    )
    {
        var result = new HashSet<long>();
        if (!technicalRoleId.HasValue
            && !technicalPermissionId.HasValue)
        {
            return result;
        }

        var personIds = await _db.QueryAll<Person>()
            .Where(x => !x.IsDeleted
                && (x.EmploymentStatus == ""
                    || x.EmploymentStatus == "Active"
                    || x.EmploymentStatus == "Activo"))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        var effectiveAt = DateTimeOffset.UtcNow;
        foreach (var personId in personIds)
        {
            var calculation = await _effectiveAccess.CalculateAsync(
                personId,
                effectiveAt,
                cancellationToken
            );
            if (calculation is null)
            {
                continue;
            }

            var matchesRole = technicalRoleId.HasValue
                && calculation.Roles.Any(x =>
                    x.Expected
                    && x.AccessId == technicalRoleId.Value);
            var matchesPermission = technicalPermissionId.HasValue
                && calculation.Permissions.Any(x =>
                    x.Expected
                    && x.AccessId == technicalPermissionId.Value);
            if (matchesRole || matchesPermission)
            {
                result.Add(personId);
            }
        }

        return result;
    }

    private async Task AddAgileExpectedAccessLinksAsync(
        IReadOnlyCollection<long> personIds,
        ICollection<CertificationWorkbenchExpectedAccessLink> links,
        IReadOnlySet<long> filtered,
        CancellationToken cancellationToken
    )
    {
        var effectiveAt = DateTimeOffset.UtcNow;
        foreach (var personId in personIds.Distinct())
        {
            var calculation = await _effectiveAccess.CalculateAsync(personId, effectiveAt, cancellationToken);
            if (calculation is null)
            {
                continue;
            }
            bool Include(EffectiveTechnicalAccess access) => IsExpectedFromAgile(access)
                || filtered.Contains(personId) && access.Expected && access.ExpectedOrigins.Any(o =>
                    o.PersonOrganizationalAssignmentId.HasValue || o.PersonAdditionalLaborRoleAssignmentId.HasValue);
            foreach (var access in calculation.Roles.Where(Include))
            {
                links.Add(new CertificationWorkbenchExpectedAccessLink(personId, access.AccessId, null));
            }
            foreach (var access in calculation.Permissions.Where(Include))
            {
                links.Add(new CertificationWorkbenchExpectedAccessLink(personId, null, access.AccessId));
            }
        }
    }

    private static bool IsExpectedFromAgile(
        EffectiveTechnicalAccess access
    )
    {
        return access.Expected
            && access.ExpectedOrigins.Any(origin =>
                origin.PersonAgileRoleAssignmentId.HasValue
                || origin.AgileStructureRoleConfigurationId.HasValue
                || origin.AgileRoleId.HasValue);
    }
}
