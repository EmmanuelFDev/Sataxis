using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed partial class EffectiveAccessCalculationService
{
    internal sealed record ReportRootKey(long PersonId, bool IsRole, long AccessId, long? AccountId, bool ExpandRole);
    private sealed record PersonLaborRole(long PersonId, long LaborRoleId);

    // Sólo claves del modelo vigente. El reporte resuelve destinos y presentación
    // por conjunto; no necesita reconstruir todos los DTOs de cada Persona.
    internal async Task<IReadOnlySet<ReportRootKey>> CalculateRootKeysForReportAsync(
        IEnumerable<long> personIds, DateTimeOffset effectiveAt, CancellationToken ct)
    {
        var result = new HashSet<ReportRootKey>();
        foreach (var window in personIds.Distinct().Order().Chunk(128))
        {
            var people = await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                .Where(x => window.Contains(x.Id) && !x.IsDeleted && !x.CreationPending)
                .Select(x => new { x.Id, x.EmploymentStatus }).ToListAsync(ct);
            var activeIds = people.Where(x => IsActive(x.EmploymentStatus)).Select(x => x.Id).ToArray();
            if (activeIds.Length == 0) continue;
            var candidates = new HashSet<ReportRootKey>();
            var affected = await _db.PersonAccessExclusions.AsNoTracking()
                .Where(r => !r.IsDeleted && activeIds.Contains(r.PersonId)).Select(r => r.PersonId).Distinct().ToArrayAsync(ct);
            var ordinary = activeIds.Except(affected).ToArray();
            if (ordinary.Length > 0)
            {
                await AddFormalReportRootKeysAsync(ordinary, effectiveAt, candidates, ct);
                await AddAgileReportRootKeysAsync(ordinary, effectiveAt, candidates, ct);
            }
            foreach (var id in affected)
            {
                var calculation = await CalculateAsync(id, effectiveAt, ct);
                var resolved = await Operations.ExclusionImpact.ResolveAsync(_db, calculation, ct);
                foreach (var role in resolved.Scope.TechnicalRoleIds) candidates.Add(new(id, true, role, null, false));
                foreach (var permission in resolved.Scope.TechnicalPermissionIds) candidates.Add(new(id, false, permission, null, false));
            }
            await AddExceptionReportRootKeysAsync(activeIds, effectiveAt, candidates, ct);
            await AddJustificationReportRootKeysAsync(activeIds, effectiveAt, candidates, ct);
            var roleIds = candidates.Where(x => x.IsRole).Select(x => x.AccessId).Distinct().ToArray();
            var permissionIds = candidates.Where(x => !x.IsRole).Select(x => x.AccessId).Distinct().ToArray();
            var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && roleIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Status, x.BusinessApplicationId }).ToDictionaryAsync(x => x.Id, ct);
            var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && permissionIds.Contains(x.Id))
                .Select(x => new { x.Id, x.Status, x.BusinessApplicationId }).ToDictionaryAsync(x => x.Id, ct);
            var applicationIds = roles.Values.Select(x => x.BusinessApplicationId).OfType<long>()
                .Concat(permissions.Values.Select(x => x.BusinessApplicationId)).Where(x => x > 0).Distinct().ToArray();
            var activeApplications = (await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                .Where(x => applicationIds.Contains(x.Id) && !x.IsDeleted && x.Status == "Active")
                .Select(x => x.Id).ToArrayAsync(ct)).ToHashSet();
            foreach (var candidate in candidates)
            {
                if (candidate.IsRole)
                {
                    if (!roles.TryGetValue(candidate.AccessId, out var role) || !IsActive(role.Status)) continue;
                    if (applicationIds.Length > 0 && role.BusinessApplicationId is long app && !activeApplications.Contains(app)) continue;
                }
                else
                {
                    if (!permissions.TryGetValue(candidate.AccessId, out var permission) || !IsActive(permission.Status)) continue;
                    if (applicationIds.Length > 0 && permission.BusinessApplicationId > 0
                        && !activeApplications.Contains(permission.BusinessApplicationId)) continue;
                }
                result.Add(candidate);
            }
        }
        return result;
    }

    private async Task AddFormalReportRootKeysAsync(long[] personIds, DateTimeOffset effectiveAt,
        HashSet<ReportRootKey> roots, CancellationToken ct)
    {
        var assignments = await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters().OperationallyEffectiveAt(_db, effectiveAt)
            join pair in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals pair.Id
            join unit in _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters() on pair.OrganizationUnitId equals unit.Id
            join position in _db.Positions.AsNoTracking().IgnoreQueryFilters() on pair.PositionId equals position.Id
            where personIds.Contains(assignment.PersonId) && !pair.IsDeleted && !unit.IsDeleted && !position.IsDeleted
                && (unit.Status == "" || unit.Status == "Active" || unit.Status == "Activo")
                && (position.Status == "" || position.Status == "Active" || position.Status == "Activo")
            select new { assignment.PersonId, assignment.Id, PairId = pair.Id, PositionId = position.Id }).ToListAsync(ct);
        var positionIds = assignments.Select(x => x.PositionId).Distinct().ToArray();
        var pairIds = assignments.Select(x => x.PairId).Distinct().ToArray();
        var general = await _db.PositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && positionIds.Contains(x.PositionId)
                && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
            .Select(x => new { x.PositionId, x.LaborRoleId }).ToListAsync(ct);
        var contextual = await _db.OrganizationUnitPositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && pairIds.Contains(x.OrganizationUnitPositionId)
                && (x.Status == "" || x.Status == "Active" || x.Status == "Activo")
                && (!x.ValidFrom.HasValue || x.ValidFrom <= effectiveAt) && (!x.ValidTo.HasValue || x.ValidTo > effectiveAt))
            .Select(x => new { x.OrganizationUnitPositionId, x.LaborRoleId }).ToListAsync(ct);
        var direct = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && personIds.Contains(x.PersonId)
                && (x.Status == "" || x.Status == "Active" || x.Status == "Activo")
                && (!x.ValidFrom.HasValue || x.ValidFrom <= effectiveAt) && (!x.ValidTo.HasValue || x.ValidTo > effectiveAt))
            .Select(x => new { x.PersonId, x.LaborRoleId, x.PersonOrganizationalAssignmentId }).ToListAsync(ct);
        var history = await _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => personIds.Contains(x.PersonId) && !x.IsDeleted)
            .Select(x => new { x.PersonId, x.Id, x.OrganizationUnitPositionId, x.ContinuationOfAssignmentId }).ToListAsync(ct);
        var historyByPerson = history.ToLookup(x => x.PersonId);
        var assignmentsByPerson = assignments.ToLookup(x => x.PersonId);
        var continuations = personIds.ToDictionary(id => id, id => OrganizationalAssignmentContinuations.Resolve(
            assignmentsByPerson[id].Select(x => x.Id).ToArray(), historyByPerson[id].ToDictionary(x => x.Id,
                x => new OrganizationalAssignmentContinuations.Reference(x.Id, x.OrganizationUnitPositionId, x.ContinuationOfAssignmentId))));
        var generalByPosition = general.ToLookup(x => x.PositionId);
        var contextualByPair = contextual.ToLookup(x => x.OrganizationUnitPositionId);
        var laborRoots = new HashSet<PersonLaborRole>();
        foreach (var assignment in assignments)
        {
            foreach (var relation in generalByPosition[assignment.PositionId]) laborRoots.Add(new(assignment.PersonId, relation.LaborRoleId));
            foreach (var relation in contextualByPair[assignment.PairId]) laborRoots.Add(new(assignment.PersonId, relation.LaborRoleId));
        }
        foreach (var assignment in direct)
            if (!assignment.PersonOrganizationalAssignmentId.HasValue
                || continuations[assignment.PersonId].ContainsKey(assignment.PersonOrganizationalAssignmentId.Value))
                laborRoots.Add(new(assignment.PersonId, assignment.LaborRoleId));
        var laborIds = laborRoots.Select(x => x.LaborRoleId).Distinct().ToArray();
        var activeLaborIds = (await _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().OperationallyEffective()
            .Where(x => laborIds.Contains(x.Id)).Select(x => x.Id).ToArrayAsync(ct)).ToHashSet();
        var roleRequirements = await _db.LaborRoleTechnicalRoleRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && laborIds.Contains(x.LaborRoleId))
            .Select(x => new { x.LaborRoleId, x.TechnicalRoleId }).ToListAsync(ct);
        var permissionRequirements = await _db.LaborRoleTechnicalPermissionRequirements.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && laborIds.Contains(x.LaborRoleId))
            .Select(x => new { x.LaborRoleId, x.TechnicalPermissionId }).ToListAsync(ct);
        var rolesByLabor = roleRequirements.ToLookup(x => x.LaborRoleId);
        var permissionsByLabor = permissionRequirements.ToLookup(x => x.LaborRoleId);
        foreach (var laborRoot in laborRoots.Where(x => activeLaborIds.Contains(x.LaborRoleId)))
        {
            foreach (var role in rolesByLabor[laborRoot.LaborRoleId]) roots.Add(new(laborRoot.PersonId, true, role.TechnicalRoleId, null, true));
            foreach (var permission in permissionsByLabor[laborRoot.LaborRoleId]) roots.Add(new(laborRoot.PersonId, false, permission.TechnicalPermissionId, null, true));
        }
    }

    private async Task AddAgileReportRootKeysAsync(long[] personIds, DateTimeOffset effectiveAt,
        HashSet<ReportRootKey> roots, CancellationToken ct)
    {
        var assignments = await AgileEffectiveAssignmentQuery.DeclaredAt(_db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => personIds.Contains(x.PersonId)), effectiveAt)
            .Select(x => new PersonAgileRoleAssignment { Id = x.Id, PersonId = x.PersonId, AgileRoleId = x.AgileRoleId,
                StructureType = x.StructureType, TribeId = x.TribeId, SquadId = x.SquadId, ChapterId = x.ChapterId,
                GuildId = x.GuildId, StartDate = x.StartDate, EndDate = x.EndDate }).ToListAsync(ct);
        if (assignments.Count == 0) return;
        var roleIds = assignments.Select(x => x.AgileRoleId).Distinct().ToArray();
        var structureIds = assignments.SelectMany(x => new long?[] { x.TribeId, x.SquadId, x.ChapterId, x.GuildId }).OfType<long>().Distinct().ToArray();
        var agileRoles = await _db.AgileRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && roleIds.Contains(x.Id))
            .Select(x => new AgileRole { Id = x.Id, Name = x.Name, Status = x.Status, ValidFrom = x.ValidFrom, ValidTo = x.ValidTo })
            .ToDictionaryAsync(x => x.Id, ct);
        var containers = await _db.AgileStructureRoleConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && roleIds.Contains(x.AgileRoleId) && structureIds.Contains(x.StructureId))
            .Select(x => new AgileContainerDefinition(x.Id, x.AgileRoleId, x.StructureType, x.StructureId, x.Status, x.ValidFrom, x.ValidTo))
            .ToListAsync(ct);
        var squadIds = assignments.Select(x => x.SquadId).OfType<long>().Distinct().ToArray();
        var squads = await _db.AgileSquads.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && squadIds.Contains(x.Id))
            .Select(x => new AgileSquad { Id = x.Id, Name = x.Name, Status = x.Status, TribeId = x.TribeId,
                StartDate = x.StartDate, EndDate = x.EndDate }).ToDictionaryAsync(x => x.Id, ct);
        var tribeIds = assignments.Select(x => x.TribeId).OfType<long>().Concat(squads.Values.Select(x => x.TribeId)).Distinct().ToArray();
        var tribes = await _db.AgileTribes.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && tribeIds.Contains(x.Id))
            .Select(x => new AgileTribe { Id = x.Id, Name = x.Name, Status = x.Status,
                StartDate = x.StartDate, EndDate = x.EndDate }).ToDictionaryAsync(x => x.Id, ct);
        var chapterIds = assignments.Select(x => x.ChapterId).OfType<long>().Distinct().ToArray();
        var chapters = await _db.AgileChapters.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && chapterIds.Contains(x.Id))
            .Select(x => new AgileChapter { Id = x.Id, Name = x.Name, Status = x.Status }).ToDictionaryAsync(x => x.Id, ct);
        var guildIds = assignments.Select(x => x.GuildId).OfType<long>().Distinct().ToArray();
        var guilds = await _db.AgileGuilds.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && guildIds.Contains(x.Id))
            .Select(x => new AgileGuild { Id = x.Id, Name = x.Name, Status = x.Status }).ToDictionaryAsync(x => x.Id, ct);
        var peopleByContainer = new List<(long PersonId, long ContainerId)>();
        foreach (var personAssignments in assignments.GroupBy(x => x.PersonId))
        foreach (var container in ResolveAgileContainers(personAssignments, agileRoles, containers, tribes, squads, chapters, guilds, effectiveAt))
            peopleByContainer.Add((personAssignments.Key, container.Key));
        var containerIds = peopleByContainer.Select(x => x.ContainerId).Distinct().ToArray();
        var roleLinks = await _db.AgileStructureRoleTechnicalRoles.AsNoTracking()
            .Where(x => containerIds.Contains(x.AgileStructureRoleConfigurationId))
            .Select(x => new { ContainerId = x.AgileStructureRoleConfigurationId, x.TechnicalRoleId }).ToListAsync(ct);
        var permissionLinks = await _db.AgileStructureRoleTechnicalPermissions.AsNoTracking()
            .Where(x => containerIds.Contains(x.AgileStructureRoleConfigurationId))
            .Select(x => new { ContainerId = x.AgileStructureRoleConfigurationId, x.TechnicalPermissionId }).ToListAsync(ct);
        var rolesByContainer = roleLinks.ToLookup(x => x.ContainerId);
        var permissionsByContainer = permissionLinks.ToLookup(x => x.ContainerId);
        foreach (var person in peopleByContainer)
        {
            foreach (var role in rolesByContainer[person.ContainerId]) roots.Add(new(person.PersonId, true, role.TechnicalRoleId, null, true));
            foreach (var permission in permissionsByContainer[person.ContainerId]) roots.Add(new(person.PersonId, false, permission.TechnicalPermissionId, null, true));
        }
    }

    private async Task AddExceptionReportRootKeysAsync(long[] personIds, DateTimeOffset effectiveAt,
        HashSet<ReportRootKey> roots, CancellationToken ct)
    {
        var exceptions = _db.AccessPolicyExceptions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ApprovedBySysUserId.HasValue && x.ExpiresAt >= effectiveAt
                && (x.Status == "" || x.Status == "Active" || x.Status == "Activo" || x.Status == "Approved"));
        var items = _db.CertificationItems.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted);
        var itemRoots = await (from exception in exceptions
            join item in items on exception.CertificationItemId equals item.Id
            where item.PersonId.HasValue && personIds.Contains(item.PersonId.Value)
            select new { item.PersonId, item.TechnicalRoleId, item.TechnicalPermissionId, item.AccountId }).ToListAsync(ct);
        foreach (var item in itemRoots)
        {
            if ((item.TechnicalRoleId.HasValue || item.TechnicalPermissionId.HasValue) && item.AccountId is not > 0)
                throw new InvalidOperationException("La excepción de acceso no identifica la Cuenta del ítem; no puede extender su autoridad a otra Cuenta ni inferirse ausencia.");
            if (item.TechnicalRoleId is long role) roots.Add(new(item.PersonId!.Value, true, role, item.AccountId, true));
            if (item.TechnicalPermissionId is long permission) roots.Add(new(item.PersonId!.Value, false, permission, item.AccountId, true));
        }
        var deviationRoots = await (from exception in exceptions
            join deviation in _db.AccessDeviations.AsNoTracking().IgnoreQueryFilters() on exception.AccessDeviationId equals deviation.Id
            where !deviation.IsDeleted && deviation.PersonId.HasValue && personIds.Contains(deviation.PersonId.Value)
                && (deviation.TechnicalRoleId.HasValue || deviation.TechnicalPermissionId.HasValue)
                && !items.Any(item => item.Id == exception.CertificationItemId && item.PersonId == deviation.PersonId)
            select new { deviation.PersonId, deviation.TechnicalRoleId, deviation.TechnicalPermissionId, deviation.AccountId }).ToListAsync(ct);
        foreach (var deviation in deviationRoots)
        {
            if (deviation.AccountId is not > 0)
                throw new InvalidOperationException("La excepción de acceso no identifica la Cuenta del desvío; no puede extender su autoridad a otra Cuenta ni inferirse ausencia.");
            if (deviation.TechnicalRoleId is long role) roots.Add(new(deviation.PersonId!.Value, true, role, deviation.AccountId, true));
            if (deviation.TechnicalPermissionId is long permission) roots.Add(new(deviation.PersonId!.Value, false, permission, deviation.AccountId, true));
        }
    }

    private async Task AddJustificationReportRootKeysAsync(long[] personIds, DateTimeOffset effectiveAt,
        HashSet<ReportRootKey> roots, CancellationToken ct)
    {
        var accounts = _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId.HasValue && personIds.Contains(x.PersonId.Value));
        var roleSources = await (from account in accounts
            join assignment in _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters() on account.Id equals assignment.AccountId
            join source in _db.AccountTechnicalRoleAssignmentSources.AsNoTracking().IgnoreQueryFilters() on assignment.Id equals source.AccountTechnicalRoleAssignmentId
            where !assignment.IsDeleted && !source.IsDeleted && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                && source.Status == TechnicalAccessAssignmentSourceStatuses.Active && source.ClosedAt == null
                && source.ValidFrom <= effectiveAt && (!source.ValidUntil.HasValue || source.ValidUntil > effectiveAt)
            select new { account.PersonId, AccountId = account.Id, assignment.TechnicalRoleId, source.SourceType }).ToListAsync(ct);
        foreach (var source in roleSources.Where(x => !IsModelManagedAssignmentSource(x.SourceType)))
            roots.Add(new(source.PersonId!.Value, true, source.TechnicalRoleId, source.AccountId, false));
        var permissionSources = await (from account in accounts
            join assignment in _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters() on account.Id equals assignment.AccountId
            join source in _db.AccountTechnicalPermissionAssignmentSources.AsNoTracking().IgnoreQueryFilters() on assignment.Id equals source.AccountTechnicalPermissionAssignmentId
            where !assignment.IsDeleted && !source.IsDeleted && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                && source.Status == TechnicalAccessAssignmentSourceStatuses.Active && source.ClosedAt == null
                && source.ValidFrom <= effectiveAt && (!source.ValidUntil.HasValue || source.ValidUntil > effectiveAt)
            select new { account.PersonId, AccountId = account.Id, assignment.TechnicalPermissionId, source.SourceType }).ToListAsync(ct);
        foreach (var source in permissionSources.Where(x => !IsModelManagedAssignmentSource(x.SourceType)))
            roots.Add(new(source.PersonId!.Value, false, source.TechnicalPermissionId, source.AccountId, false));
    }
}
