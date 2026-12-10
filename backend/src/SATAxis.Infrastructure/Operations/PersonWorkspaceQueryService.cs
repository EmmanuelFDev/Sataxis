using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonWorkspaceQueryService : IPersonWorkspaceQueryService
{
    private readonly SataxisDbContext _db;
    private readonly IEffectiveAccessCalculationService _effectiveAccess;

    public PersonWorkspaceQueryService(
        SataxisDbContext db,
        IEffectiveAccessCalculationService effectiveAccess
    )
    {
        _db = db;
        _effectiveAccess = effectiveAccess;
    }

    public async Task<object> GetPageMetricsAsync(
        IReadOnlyCollection<Guid> personIds,
        CancellationToken cancellationToken = default
    )
    {
        var requested = personIds.Where(x => x != Guid.Empty).Distinct().ToArray();
        if (requested.Length == 0)
        {
            return new { accountCounts = new Dictionary<string, int>(), laborRoleCounts = new Dictionary<string, int>() };
        }
        var now = DateTimeOffset.UtcNow;

        var people = await _db.Persons.AsNoTracking().Where(x => !x.IsDeleted && requested.Contains(x.PublicId))
            .Select(x => new { x.Id, x.PublicId }).ToListAsync(cancellationToken);
        var internalIds = people.Select(x => x.Id).ToArray();
        var byInternal = people.ToDictionary(x => x.Id, x => x.PublicId.ToString());

        var accountCounts = await _db.Accounts.AsNoTracking()
            .Where(x => !x.IsDeleted && x.PersonId.HasValue && internalIds.Contains(x.PersonId.Value))
            .GroupBy(x => x.PersonId!.Value).Select(group => new { PersonId = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);
        var roleCounts = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
            .Where(x => !x.IsDeleted
                        && internalIds.Contains(x.PersonId)
                        && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                        && (!x.ValidFrom.HasValue || x.ValidFrom <= now)
                        && (!x.ValidTo.HasValue || x.ValidTo >= now))
            .GroupBy(x => x.PersonId).Select(group => new { PersonId = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);

        return new
        {
            accountCounts = accountCounts.Where(x => byInternal.ContainsKey(x.PersonId)).ToDictionary(x => byInternal[x.PersonId], x => x.Count),
            laborRoleCounts = roleCounts.Where(x => byInternal.ContainsKey(x.PersonId)).ToDictionary(x => byInternal[x.PersonId], x => x.Count)
        };
    }

    public async Task<UseCaseResponse> GetAccountsAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    )
    {
        var person = await ResolvePersonAsync(personId, cancellationToken);
        if (person is null)
        {
            return UseCaseResponse.NotFound();
        }
        var accountRows = await (
            from account in _db.Accounts.AsNoTracking()
            join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking() on account.TechnicalPlatformId equals technicalPlatform.Id into systemJoin
            from technicalPlatform in systemJoin.DefaultIfEmpty()
            where !account.IsDeleted && account.PersonId == person.Id
            orderby account.Username
            select new
            {
                InternalId = account.Id,
                Id = account.PublicId,
                account.Username,
                account.Domain,
                account.AccountType,
                account.Status,
                account.IsPrivileged,
                account.IsMainAccount,
                account.IdentityRevision,
                account.Notes,
                account.RowVersion,
                IsTechnical = account.AccountType == "Technical" || account.AccountType == "Service",
                IsOrphan = !account.PersonId.HasValue,
                account.LastLoginAt,
                technicalPlatformId = technicalPlatform == null ? (Guid?)null : technicalPlatform.PublicId,
                technicalPlatform = technicalPlatform == null ? null : technicalPlatform.Name
            }).ToListAsync(cancellationToken);
        var accountIds = accountRows.Select(x => x.InternalId).ToArray();
        var identityCorrections = await AccountIdentityCorrectionPolicy.EligibleAsync(_db, accountIds, cancellationToken);
        var applicationRows = await (
            from relation in _db.ApplicationConnectorAccountRecipients.AsNoTracking()
            join accountTechnicalConnection in _db.AccountTechnicalConnections.AsNoTracking() on relation.AccountTechnicalConnectionId equals accountTechnicalConnection.Id
            join applicationConnector in _db.BusinessApplicationConnectors.AsNoTracking() on relation.BusinessApplicationConnectorId equals applicationConnector.Id
            join application in _db.BusinessApplications.AsNoTracking() on applicationConnector.BusinessApplicationId equals application.Id
            where !relation.IsDeleted && !accountTechnicalConnection.IsDeleted && !applicationConnector.IsDeleted && !application.IsDeleted
                  && accountIds.Contains(accountTechnicalConnection.AccountId)
            select new { accountTechnicalConnection.AccountId, application.Name }).ToListAsync(cancellationToken);
        var applicationsByAccount = applicationRows
            .GroupBy(x => x.AccountId)
            .ToDictionary(x => x.Key, x => string.Join(", ", x.Select(item => item.Name).Distinct().OrderBy(name => name)));
        var accountOwners = accountRows.ToDictionary(account => account.InternalId, account => account.Id);
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.AccountEntityType,
            accountOwners,
            cancellationToken);
        var pendingOperations = await EntityPendingOperationSummaryQuery.VisibleAsync(_db,
            ModelActionExecutionPolicies.AccountEntityType, accountOwners, governedOperations, cancellationToken);
        var accounts = accountRows.Select(x => new
        {
            id = x.Id,
            x.Username,
            x.Domain,
            x.AccountType,
            x.Status,
            x.IsPrivileged,
            x.IsMainAccount,
            x.IdentityRevision,
            canCorrectIdentity = identityCorrections.Contains(x.InternalId),
            x.Notes,
            x.IsTechnical,
            x.IsOrphan,
            x.LastLoginAt,
            x.RowVersion,
            x.technicalPlatformId,
            x.technicalPlatform,
            application = applicationsByAccount.GetValueOrDefault(x.InternalId),
            deletionPending = (governedOperations.GetValueOrDefault(x.InternalId) ?? [])
                .Any(operation => operation.OperationType == ExecutionOperationTypes.Delete && operation.IsPending),
            deletionTaskId = (governedOperations.GetValueOrDefault(x.InternalId) ?? [])
                .FirstOrDefault(operation => operation.OperationType == ExecutionOperationTypes.Delete && operation.IsPending)?.TaskId,
            ownershipChangePending = (governedOperations.GetValueOrDefault(x.InternalId) ?? [])
                .Any(operation => operation.OperationType == ExecutionOperationTypes.UpdateAttributes
                                  && operation.JobType == ExecutionQueueTypes.AccessModelReconciliation
                                  && operation.IsPending),
            ownershipChangeTaskId = (governedOperations.GetValueOrDefault(x.InternalId) ?? [])
                .FirstOrDefault(operation => operation.OperationType == ExecutionOperationTypes.UpdateAttributes
                                             && operation.JobType == ExecutionQueueTypes.AccessModelReconciliation
                                             && operation.IsPending)?.TaskId,
            governedOperations = governedOperations.GetValueOrDefault(x.InternalId) ?? [],
            pendingOperations = pendingOperations.GetValueOrDefault(x.InternalId) ?? []
        }).ToList();
        return UseCaseResponse.Ok(accounts);
    }

    public async Task<UseCaseResponse> GetOrganizationalAssignmentDetailsAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    )
    {
        var person = await ResolvePersonAsync(personId, cancellationToken);
        if (person is null)
        {
            return UseCaseResponse.NotFound();
        }
        return UseCaseResponse.Ok(await LoadOrganizationalAssignmentDetailsAsync(person.Id, cancellationToken));
    }

    public async Task<UseCaseResponse> GetLaborRoleDetailsAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    )
    {
        var person = await ResolvePersonAsync(personId, cancellationToken);
        if (person is null)
        {
            return UseCaseResponse.NotFound();
        }
        return UseCaseResponse.Ok(await LoadLaborRoleDetailsAsync(person.Id, cancellationToken));
    }

    public async Task<UseCaseResponse> GetFormalAssignmentsAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    )
    {
        var person = await ResolvePersonAsync(personId, cancellationToken);
        if (person is null)
        {
            return UseCaseResponse.NotFound();
        }

        var organizationalAssignments = await LoadOrganizationalAssignmentDetailsAsync(
            person.Id,
            cancellationToken);
        var laborRoleAssignments = await LoadLaborRoleDetailsAsync(person.Id, cancellationToken);
        return UseCaseResponse.Ok(new PersonFormalAssignmentsResponse(
            person.PublicId,
            organizationalAssignments,
            laborRoleAssignments));
    }

    private async Task<IReadOnlyList<PersonOrganizationalAssignmentDetailItem>> LoadOrganizationalAssignmentDetailsAsync(
        long personId,
        CancellationToken cancellationToken
    )
    {
        var now = DateTimeOffset.UtcNow;
        var rows = await (
            from assignment in _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            join pair in _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters() on assignment.OrganizationUnitPositionId equals pair.Id
            join unit in _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters() on pair.OrganizationUnitId equals unit.Id
            join unitType in _db.OrganizationUnitTypes.AsNoTracking().IgnoreQueryFilters() on unit.OrganizationUnitTypeId equals unitType.Id
            join position in _db.Positions.AsNoTracking().IgnoreQueryFilters() on pair.PositionId equals position.Id
            where !assignment.IsDeleted && assignment.PersonId == personId
            orderby assignment.IsPrimary descending, unit.Name, position.Name, assignment.Id
            select new
            {
                assignment.RowVersion,
                InternalId = assignment.Id,
                Id = assignment.PublicId,
                PositionId = position.PublicId,
                Name = position.Name,
                Code = position.Code,
                IsPrimary = assignment.IsPrimary,
                OrganizationUnitPositionId = pair.PublicId,
                OrganizationUnitId = unit.PublicId,
                OrganizationUnitCode = unit.Code,
                OrganizationUnitName = unit.Name,
                OrganizationUnitTypeCode = unitType.Code,
                OrganizationUnitTypeName = unitType.Name,
                Status = assignment.ValidFrom > now
                    ? "Programada"
                    : assignment.ValidTo.HasValue && assignment.ValidTo <= now
                        ? string.IsNullOrEmpty(assignment.ClosureReason) ? "Vencida" : "Finalizada"
                        : "Vigente",
                assignment.AssignmentSource,
                assignment.ClosureReason,
                assignment.ValidFrom,
                assignment.ValidTo,
                Criticality = position.Criticality,
                IsHistorical = assignment.ValidTo.HasValue && assignment.ValidTo <= now
                               || pair.IsDeleted
                               || unit.IsDeleted
                               || position.IsDeleted,
                OrganizationUnitPositionDeleted = pair.IsDeleted,
                OrganizationUnitDeleted = unit.IsDeleted,
                OrganizationUnitTypeDeleted = unitType.IsDeleted,
                PositionDeleted = position.IsDeleted
            }).ToListAsync(cancellationToken);
        var entityPublicIds = rows.ToDictionary(row => row.InternalId, row => row.Id);
        var operationHistory = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType,
            entityPublicIds,
            cancellationToken);
        var pendingDeletions = await LoadPendingDeletionTasksAsync(
            ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType,
            entityPublicIds.Keys,
            cancellationToken);

        return rows.Select(row => new PersonOrganizationalAssignmentDetailItem(
            row.Id,
            row.PositionId,
            row.Name,
            row.Code,
            row.IsPrimary,
            row.OrganizationUnitPositionId,
            row.OrganizationUnitId,
            row.OrganizationUnitCode,
            row.OrganizationUnitName,
            row.OrganizationUnitTypeCode,
            row.OrganizationUnitTypeName,
            row.Status,
            row.AssignmentSource,
            row.ClosureReason,
            row.ValidFrom,
            row.ValidTo,
            row.Criticality,
            row.IsHistorical,
            row.OrganizationUnitPositionDeleted,
            row.OrganizationUnitDeleted,
            row.OrganizationUnitTypeDeleted,
            row.PositionDeleted,
            pendingDeletions.GetValueOrDefault(row.InternalId),
            operationHistory.GetValueOrDefault(row.InternalId)?.Where(GovernedOperationSummaryFactory.ShouldExpose).ToArray()
                ?? Array.Empty<GovernedOperationSummaryDto>(), Convert.ToBase64String(row.RowVersion))).ToArray();
    }

    private async Task<IReadOnlyList<PersonAdditionalLaborRoleAssignmentDetailItem>> LoadLaborRoleDetailsAsync(
        long personId,
        CancellationToken cancellationToken
    )
    {
        var now = DateTimeOffset.UtcNow;
        var currentPeriods = await _db.PersonOrganizationalAssignments.AsNoTracking().OperationallyEffectiveAt(_db, now)
            .Where(x => x.PersonId == personId).ToDictionaryAsync(x => x.Id, cancellationToken);
        var continuations = await OrganizationalAssignmentContinuations.ResolveAsync(_db, personId, currentPeriods.Keys.ToArray(), cancellationToken);
        var availableIds = continuations.Keys.ToArray();
        var rows = await (
            from assignment in _db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
            join role in _db.LaborRoles.AsNoTracking().OperationallyEffective() on assignment.LaborRoleId equals role.Id
            where !assignment.IsDeleted && assignment.PersonId == personId
                  && (assignment.Status == "Active" || assignment.Status == "Activo" || assignment.Status == "")
                  && (!assignment.ValidFrom.HasValue || assignment.ValidFrom <= now)
                  && (!assignment.ValidTo.HasValue || assignment.ValidTo > now)
                  && (!assignment.PersonOrganizationalAssignmentId.HasValue || availableIds.Contains(assignment.PersonOrganizationalAssignmentId.Value))
            orderby role.Name
            select new
            {
                InternalId = assignment.Id,
                Id = assignment.PublicId,
                LaborRoleId = role.PublicId,
                Name = role.Name,
                Code = role.Code,
                IsPrimary = false,
                assignment.PersonOrganizationalAssignmentId,
                assignment.Status,
                assignment.AssignmentSource,
                assignment.ValidFrom,
                assignment.ValidTo,
                role.Criticality,
                assignment.Notes
            }).ToListAsync(cancellationToken);
        var entityPublicIds = rows.ToDictionary(row => row.InternalId, row => row.Id);
        var governedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.PersonAdditionalLaborRoleAssignmentEntityType,
            entityPublicIds,
            cancellationToken);
        var pendingDeletions = await LoadPendingDeletionTasksAsync(
            ModelActionExecutionPolicies.PersonAdditionalLaborRoleAssignmentEntityType,
            entityPublicIds.Keys,
            cancellationToken);

        return rows.Select(row => new PersonAdditionalLaborRoleAssignmentDetailItem(
            row.Id,
            row.LaborRoleId,
            row.Name,
            row.Code,
            row.IsPrimary,
            row.PersonOrganizationalAssignmentId.HasValue
                ? currentPeriods[continuations[row.PersonOrganizationalAssignmentId.Value]].PublicId : null,
            row.Status,
            row.AssignmentSource,
            row.ValidFrom,
            row.ValidTo,
            row.Criticality,
            row.Notes,
            pendingDeletions.GetValueOrDefault(row.InternalId),
            governedOperations.GetValueOrDefault(row.InternalId)
                ?? Array.Empty<GovernedOperationSummaryDto>())).ToArray();
    }

    private async Task<IReadOnlyDictionary<long, Guid?>> LoadPendingDeletionTasksAsync(
        string entityType,
        IEnumerable<long> entityIds,
        CancellationToken cancellationToken
    )
    {
        var ids = entityIds.Distinct().ToArray();
        if (ids.Length == 0)
            return new Dictionary<long, Guid?>();

        var rows = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(task => !task.IsDeleted
                           && task.EntityType == entityType
                           && task.EntityId.HasValue
                           && ids.Contains(task.EntityId.Value)
                           && task.OperationType == ExecutionOperationTypes.Delete
                           && (task.Status == ExecutionQueueStatuses.Paused
                               || task.Status == ExecutionQueueStatuses.Scheduled
                               || task.Status == ExecutionQueueStatuses.Queued
                               || task.Status == ExecutionQueueStatuses.Retry
                               || task.Status == ExecutionQueueStatuses.Running))
            .OrderByDescending(task => task.Id)
            .Select(task => new { EntityId = task.EntityId!.Value, task.PublicId })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(row => row.EntityId)
            .ToDictionary(group => group.Key, group => (Guid?)group.First().PublicId);
    }

    public async Task<long?> ResolveInternalPersonIdAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    )
    {
        return await _db.Persons.AsNoTracking().Where(x => x.PublicId == personId && !x.IsDeleted).Select(x => (long?)x.Id).FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<UseCaseResponse> GetAccessSummaryAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    )
    {
        var person = await ResolvePersonAsync(personId, cancellationToken);
        if (person is null)
        {
            return UseCaseResponse.NotFound();
        }
        var effectiveAccess = await _effectiveAccess.CalculateAsync(person.Id, DateTimeOffset.UtcNow, cancellationToken);
        if (effectiveAccess is not null)
        {
            effectiveAccess = await ResolveExpectedPhysicalTargetsAsync(effectiveAccess, cancellationToken);
        }
        var accountIds = await _db.Accounts.AsNoTracking().Where(x => !x.IsDeleted && x.PersonId == person.Id).Select(x => x.Id).ToListAsync(cancellationToken);

        var directRoleRows = await (
            from assignment in _db.AccountTechnicalRoleAssignments.AsNoTracking()
            join role in _db.TechnicalRoles.AsNoTracking() on assignment.TechnicalRoleId equals role.Id
            join account in _db.Accounts.AsNoTracking() on assignment.AccountId equals account.Id
            join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking() on account.TechnicalPlatformId equals technicalPlatform.Id into systemJoin
            from technicalPlatform in systemJoin.DefaultIfEmpty()
            join application in _db.BusinessApplications.AsNoTracking() on role.BusinessApplicationId equals application.Id into applicationJoin
            from application in applicationJoin.DefaultIfEmpty()
            where !assignment.IsDeleted
                  && assignment.ObservedState == TechnicalAccessAssignmentStates.Present
                  && !role.IsDeleted
                  && accountIds.Contains(assignment.AccountId)
            orderby role.Name, account.Username, assignment.Id
            select new
            {
                InternalRoleId = role.Id,
                Id = role.PublicId,
                AssignmentId = assignment.PublicId,
                AccountId = account.PublicId,
                assignment.AssignedAt,
                assignment.LastObservedAt,
                assignment.LastVerifiedAt,
                name = role.Name,
                code = role.Code,
                configuredStatus = role.Status,
                Source = assignment.SourceSummary,
                account = account.Username,
                technicalPlatform = technicalPlatform == null ? null : technicalPlatform.Name,
                application = application == null ? null : application.Name
            })
            .ToListAsync(cancellationToken);
        var directRoles = directRoleRows.Select(x => new
        {
            id = x.AssignmentId,
            technicalRoleId = x.Id,
            accountId = x.AccountId,
            x.AssignedAt,
            x.LastObservedAt,
            x.LastVerifiedAt,
            x.name,
            x.code,
            x.configuredStatus,
            x.Source,
            x.account,
            x.technicalPlatform,
            x.application
        }).ToArray();

        var directPermissions = await (
            from assignment in _db.AccountTechnicalPermissionAssignments.AsNoTracking()
            join permission in _db.TechnicalPermissions.AsNoTracking() on assignment.TechnicalPermissionId equals permission.Id
            join account in _db.Accounts.AsNoTracking() on assignment.AccountId equals account.Id
            join technicalPlatform in _db.TechnicalPlatforms.AsNoTracking() on account.TechnicalPlatformId equals technicalPlatform.Id into systemJoin
            from technicalPlatform in systemJoin.DefaultIfEmpty()
            join application in _db.BusinessApplications.AsNoTracking() on permission.BusinessApplicationId equals application.Id into applicationJoin
            from application in applicationJoin.DefaultIfEmpty()
            where !assignment.IsDeleted
                  && assignment.ObservedState == TechnicalAccessAssignmentStates.Present
                  && !permission.IsDeleted
                  && accountIds.Contains(assignment.AccountId)
            orderby permission.Name, account.Username, assignment.Id
            select new
            {
                id = assignment.PublicId,
                technicalPermissionId = permission.PublicId,
                accountId = account.PublicId,
                assignment.GrantedAt,
                assignment.LastObservedAt,
                assignment.LastVerifiedAt,
                name = permission.Name,
                code = permission.Code,
                permission.Criticality,
                IsCritical = permission.Criticality == "Critical" || permission.Criticality == "Crítico" || permission.Criticality == "Critico",
                configuredStatus = permission.Status,
                Source = assignment.SourceSummary,
                account = account.Username,
                technicalPlatform = technicalPlatform == null ? null : technicalPlatform.Name,
                application = application == null ? null : application.Name
            })
            .ToListAsync(cancellationToken);

        var roleIds = directRoleRows.Select(x => x.InternalRoleId).Distinct().ToArray();
        var inheritedPermissions = await (
            from technicalRolePermission in _db.TechnicalRolePermissions.AsNoTracking()
            join permission in _db.TechnicalPermissions.AsNoTracking() on technicalRolePermission.TechnicalPermissionId equals permission.Id
            where !permission.IsDeleted && roleIds.Contains(technicalRolePermission.TechnicalRoleId)
            orderby permission.Name, technicalRolePermission.Id
            select new { technicalPermissionId = permission.PublicId, name = permission.Name, code = permission.Code, permission.Criticality, IsCritical = permission.Criticality == "Critical" || permission.Criticality == "Crítico" || permission.Criticality == "Critico", configuredStatus = permission.Status, source = "Heredado por rol" })
            .ToListAsync(cancellationToken);

        var latestCertifiedRun = await _db.CertificationCampaignRuns.AsNoTracking()
            .Where(run => (run.Status == CertificationCampaignRunStatuses.PendingVerification
                           || run.Status == CertificationCampaignRunStatuses.Verified)
                          && run.FinishedAt.HasValue
                          && _db.CertificationItems.Any(item => item.PersonId == person.Id
                              && item.CertificationCampaignRunId == run.Id))
            .OrderByDescending(run => run.FinishedAt)
            .ThenByDescending(run => run.Id)
            .Select(run => new { run.Id, run.RunNumber, run.Status })
            .FirstOrDefaultAsync(cancellationToken);
        var latestCertifiedAccess = new List<PersonCertifiedAccessResult>();
        if (latestCertifiedRun is not null)
        {
            var certifiedRows = await (
                from item in _db.CertificationItems.AsNoTracking()
                join role in _db.TechnicalRoles.AsNoTracking() on item.TechnicalRoleId equals role.Id into roleJoin
                from role in roleJoin.DefaultIfEmpty()
                join permission in _db.TechnicalPermissions.AsNoTracking() on item.TechnicalPermissionId equals permission.Id into permissionJoin
                from permission in permissionJoin.DefaultIfEmpty()
                join account in _db.Accounts.AsNoTracking() on item.AccountId equals account.Id into accountJoin
                from account in accountJoin.DefaultIfEmpty()
                where item.PersonId == person.Id && item.CertificationCampaignRunId == latestCertifiedRun.Id
                select new
                {
                    TechnicalRoleId = role == null ? (Guid?)null : role.PublicId,
                    TechnicalPermissionId = permission == null ? (Guid?)null : permission.PublicId,
                    AccountId = account == null ? (Guid?)null : account.PublicId,
                    AccountName = account == null ? null : account.Username,
                    item.AccessKind,
                    item.AccessComparisonResult,
                    item.EvaluatedAt
                }).ToListAsync(cancellationToken);
            latestCertifiedAccess = certifiedRows
                .Where(row => row.TechnicalRoleId.HasValue || row.TechnicalPermissionId.HasValue)
                .Select(row => new PersonCertifiedAccessResult(
                    row.TechnicalRoleId, row.TechnicalPermissionId, row.AccountId, row.AccountName,
                    row.AccessKind, row.AccessComparisonResult, row.EvaluatedAt,
                    latestCertifiedRun.RunNumber, latestCertifiedRun.Status))
                .ToList();
        }

        return UseCaseResponse.Ok(new
        {
            totals = new
            {
                accounts = accountIds.Count,
                roles = directRoles.Length,
                directPermissions = directPermissions.Count,
                inheritedPermissions = inheritedPermissions.Count,
                effectivePermissions = directPermissions.Count + inheritedPermissions.Count,
                expected = effectiveAccess?.ExpectedCount ?? 0,
                observed = effectiveAccess?.ObservedCount ?? 0,
                ok = effectiveAccess?.OkCount ?? 0,
                missing = effectiveAccess?.MissingCount ?? 0,
                excess = effectiveAccess?.ExcessCount ?? 0
            },
            roles = directRoles,
            directPermissions,
            inheritedPermissions,
            latestCertifiedAccess,
            effectiveAccess
        });
    }

    private async Task<EffectiveAccessCalculation> ResolveExpectedPhysicalTargetsAsync(
        EffectiveAccessCalculation calculation,
        CancellationToken cancellationToken)
    {
        var expectedRoles = calculation.Roles.Where(x => x.Expected).ToArray();
        if (expectedRoles.Length == 0)
            return calculation with { Permissions = MarkPhysicalPermissions(calculation.Permissions, new HashSet<long>()) };

        var expectedRoleIds = expectedRoles.Select(x => x.AccessId).ToHashSet();
        var targetsByRole = new Dictionary<long, HashSet<(string Kind, long Id)>>();
        var roots = expectedRoles
            .Select(role => (role.AccessId, Origins: role.ExpectedOrigins.Where(origin => !origin.ParentTechnicalRoleId.HasValue).ToArray()))
            .Where(role => role.Origins.Length > 0)
            .ToDictionary(role => role.AccessId, role => role.Origins);
        var resolution = await new TechnicalRoleGraphResolutionService(_db).ResolveAsync(roots.Keys,
            TechnicalPermissionOperationTypes.Grant, cancellationToken);
        foreach (var target in resolution.Targets)
        foreach (var path in target.Paths)
        {
            if (path.Count == 0 || !roots.TryGetValue(path[0].TechnicalRoleId, out var origins)
                || !origins.Any(origin => AccessExclusionRules.AllowsTargetPath(origin, target, path)))
                continue;

            foreach (var step in path)
            {
                if (!expectedRoleIds.Contains(step.TechnicalRoleId))
                    continue;
                if (!targetsByRole.TryGetValue(step.TechnicalRoleId, out var targets))
                    targetsByRole[step.TechnicalRoleId] = targets = [];
                targets.Add((target.TargetKind, target.TargetId));
            }
        }
        var roleIds = targetsByRole.Values.SelectMany(x => x)
            .Where(x => x.Kind == TechnicalRoleResolvedKinds.TechnicalRole)
            .Select(x => x.Id).Distinct().ToArray();
        var permissionIds = targetsByRole.Values.SelectMany(x => x)
            .Where(x => x.Kind == TechnicalRoleResolvedKinds.TechnicalPermission)
            .Select(x => x.Id).Distinct().ToArray();
        var physicalRoles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && roleIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.Code, x.Name })
            .ToDictionaryAsync(x => x.Id, x => new EffectivePhysicalTarget(
                TechnicalRoleResolvedKinds.TechnicalRole, x.PublicId, x.Code, x.Name), cancellationToken);
        var physicalPermissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && permissionIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId, x.Code, x.Name })
            .ToDictionaryAsync(x => x.Id, x => new EffectivePhysicalTarget(
                TechnicalRoleResolvedKinds.TechnicalPermission, x.PublicId, x.Code, x.Name), cancellationToken);

        var physicalPermissionIds = targetsByRole.Values.SelectMany(x => x)
            .Where(target => target.Kind == TechnicalRoleResolvedKinds.TechnicalPermission)
            .Select(target => target.Id).ToHashSet();
        return calculation with
        {
            Roles = calculation.Roles.Select(role => role with
            {
                PhysicalTargets = targetsByRole.GetValueOrDefault(role.AccessId, [])
                    .Select(target => target.Kind == TechnicalRoleResolvedKinds.TechnicalRole
                        ? physicalRoles.GetValueOrDefault(target.Id)
                        : physicalPermissions.GetValueOrDefault(target.Id))
                    .Where(target => target is not null)
                    .Select(target => target!)
                    .OrderBy(target => target.AccessType).ThenBy(target => target.Name)
                    .ToArray()
            }).ToArray(),
            Permissions = MarkPhysicalPermissions(calculation.Permissions, physicalPermissionIds)
        };
    }

    private static IReadOnlyList<EffectiveTechnicalAccess> MarkPhysicalPermissions(
        IReadOnlyList<EffectiveTechnicalAccess> permissions, IReadOnlySet<long> roleTargetIds)
    {
        return permissions.Select(permission => permission with
        {
            PhysicalTargets = permission.Expected && (roleTargetIds.Contains(permission.AccessId)
                || permission.ExpectedOrigins.Any(origin => !origin.ParentTechnicalRoleId.HasValue))
                ? [new EffectivePhysicalTarget(TechnicalRoleResolvedKinds.TechnicalPermission,
                    permission.Id, permission.Code, permission.Name)]
                : []
        }).ToArray();
    }

    public async Task<UseCaseResponse> GetSummaryAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    )
    {
        var person = await ResolvePersonAsync(personId, cancellationToken);
        if (person is null)
        {
            return UseCaseResponse.NotFound();
        }
        var accounts = await _db.Accounts.AsNoTracking().CountAsync(x => x.PersonId == person.Id && !x.IsDeleted, cancellationToken);
        return UseCaseResponse.Ok(new { id = person.PublicId, person.FullName, accounts });
    }

    private Task<SATAxis.Domain.Entities.Person?> ResolvePersonAsync(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return _db.Persons.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, cancellationToken);
    }
}
