using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text.Json;
using SATAxis.Application.Access;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using static SATAxis.Application.Operations.LogicalAccountRequirementStatus;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Evalúa los destinos nuevos de una causa propuesta usando únicamente el catálogo local.</summary>
internal sealed class LogicalAccountRequirementPlanner(SataxisDbContext db)
{
    internal async Task<PolicyAccessReconciliationScope> ReadCurrentAssignmentGrantTargetsAsync(
        long personId, string assignmentType, long assignmentId, DateTimeOffset effectiveAt, CancellationToken ct)
    {
        var calculation = await new EffectiveAccessCalculationService(db)
            .CalculateExpectedForFormalProposalAsync(personId, effectiveAt, null, ct);
        if (calculation is not { PersonIsActive: true } || assignmentType == nameof(Person) && assignmentId != personId)
            return PolicyAccessReconciliationScope.Empty;
        if (assignmentType is nameof(TechnicalRole) or nameof(TechnicalPermission))
            return await ReadTechnicalCompositionTargetsAsync(calculation, assignmentType, assignmentId, ct);
        var squads = assignmentType == nameof(AgileTribe)
            ? (await db.AgileSquads.AsNoTracking().Where(squad => squad.TribeId == assignmentId)
                .Select(squad => squad.Id).ToArrayAsync(ct)).ToHashSet()
            : [];
        return await ReadUnboundGrantTargetsAsync(calculation, ct, origin => MatchesSource(origin, assignmentType, assignmentId, squads));
    }

    public async Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>> ForFormalAssignmentAsync(
        long personId, DateTimeOffset effectiveAt, EffectiveAccessCalculationService.ProposedFormalAssignment proposal,
        DateTimeOffset? requestedAt, CancellationToken ct, bool isReturn = false,
        EffectiveAccessCalculationService.ProposedFormalAssignment? previous = null, AccessExclusionSelection? exclusions = null)
    {
        var calculator = await CalculatorAsync(personId, effectiveAt, proposal, null, exclusions, ct);
        var proposed = await calculator.CalculateExpectedForFormalProposalAsync(personId, effectiveAt, proposal, ct);
        var current = await new EffectiveAccessCalculationService(db).CalculateExpectedForFormalProposalAsync(personId, effectiveAt, previous, ct);
        return await ForProposedAccessAsync(personId, effectiveAt, proposed, current,
            origin => origin.PersonOrganizationalAssignmentId == (proposal.ContinuingAssignmentId ?? 0L),
            proposal, isReturn, requestedAt, ct);
    }

    internal async Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>> ForRoleAssignmentAsync(
        long personId, DateTimeOffset effectiveAt, long? additionalLaborRoleId, PersonAgileRoleAssignment? agileAssignment,
        object intent, DateTimeOffset? requestedAt, CancellationToken ct, long? replacedAgileAssignmentId = null,
        AccessExclusionSelection? exclusions = null)
    {
        var calculator = replacedAgileAssignmentId is long replaced
            ? new EffectiveAccessCalculationService(db)
            {
                ProposedExclusions = await AccessExclusionRules.AtAsync(db, personId, effectiveAt, ct, replaced)
            }
            : await CalculatorAsync(personId, effectiveAt, null, agileAssignment, exclusions, ct);
        var proposed = await calculator.CalculateExpectedForRoleProposalAsync(personId, effectiveAt, additionalLaborRoleId, agileAssignment, ct, replacedAgileAssignmentId);
        var current = await new EffectiveAccessCalculationService(db).CalculateExpectedForRoleProposalAsync(personId, effectiveAt, null, null, ct, replacedAgileAssignmentId);
        return await ForProposedAccessAsync(personId, effectiveAt, proposed, current,
            origin => agileAssignment is null ? origin.PersonAdditionalLaborRoleAssignmentId == 0 : origin.PersonAgileRoleAssignmentId == 0,
            intent, false, requestedAt, ct);
    }

    internal async Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>> ForNewIdentitySourceAsync(Person identity,
        DateTimeOffset effectiveAt, EffectiveAccessCalculationService.ProposedFormalAssignment? formal,
        long? laborRoleId, PersonAgileRoleAssignment? agile, object intent, DateTimeOffset? requestedAt, CancellationToken ct,
        AccessExclusionSelection? exclusions = null)
    {
        var calculator = await CalculatorAsync(0, effectiveAt, formal, agile, exclusions, ct);
        var calculation = await calculator
            .CalculateExpectedForNewIdentityAsync(identity, effectiveAt, formal, laborRoleId, agile, ct);
        return await ForProposedAccessAsync(0, effectiveAt, calculation, null, _ => true, intent, false, requestedAt, ct, identity);
    }

    private async Task<EffectiveAccessCalculationService> CalculatorAsync(long person, DateTimeOffset at,
        EffectiveAccessCalculationService.ProposedFormalAssignment? formal, PersonAgileRoleAssignment? agile,
        AccessExclusionSelection? exclusions, CancellationToken ct)
    {
        if (exclusions is null) return new(db);
        var context = formal is not null
            ? await ExclusionContext.FormalAsync(db, person, formal.OrganizationUnitPositionId, at, null, ct)
            : await ExclusionContext.AgileAsync(db, agile!, ct);
        return new(db) { ProposedExclusions = await PersonAccessExclusionService.ProjectAsync(db, context, exclusions, ct) };
    }

    private async Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>> ForProposedAccessAsync(
        long personId, DateTimeOffset effectiveAt, EffectiveAccessCalculation? proposed, EffectiveAccessCalculation? current,
        Func<EffectiveAccessOrigin, bool> source, object proposal, bool isReturn, DateTimeOffset? requestedAt, CancellationToken ct,
        Person? proposedPerson = null)
    {
        if (proposed is not { PersonIsActive: true } || current is null && proposedPerson is null) return [];
        var after = await ReadUnboundGrantTargetsAsync(proposed, ct, source);
        var before = current is null ? PolicyAccessReconciliationScope.Empty : await ReadUnboundGrantTargetsAsync(current, ct);
        var roleIds = after.TechnicalRoleIds.Except(before.TechnicalRoleIds).ToArray();
        var permissionIds = after.TechnicalPermissionIds.Except(before.TechnicalPermissionIds).ToArray();
        if (roleIds.Length == 0 && permissionIds.Length == 0) return [];

        var destinations = await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(role => roleIds.Contains(role.Id) && role.BusinessApplicationId.HasValue && role.ConnectorId.HasValue)
            .Select(role => new ApplicationConnectorKey(role.BusinessApplicationId!.Value, role.ConnectorId!.Value)).ToArrayAsync(ct);
        var permissionDestinations = await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(permission => permissionIds.Contains(permission.Id))
            .Select(permission => new ApplicationConnectorKey(permission.BusinessApplicationId, permission.ConnectorId)).ToArrayAsync(ct);
        var keys = destinations.Concat(permissionDestinations).ToHashSet();
        if (keys.Count == 0) return [];

        var appIds = keys.Select(key => key.ApplicationId).Distinct().ToArray();
        var connectorIds = keys.Select(key => key.ConnectorId).Distinct().ToArray();
        var applications = await db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(app => appIds.Contains(app.Id) && !app.IsDeleted).ToDictionaryAsync(app => app.Id, ct);
        var connectors = await db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Include(connector => connector.TechnicalConnection).ThenInclude(connection => connection.TechnicalPlatform)
            .Where(connector => connectorIds.Contains(connector.Id) && !connector.IsDeleted).ToDictionaryAsync(connector => connector.Id, ct);
        var relations = await db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .Where(relation => !relation.IsDeleted && appIds.Contains(relation.BusinessApplicationId)
                && connectorIds.Contains(relation.ConnectorId))
            .ToDictionaryAsync(relation => new ApplicationConnectorKey(relation.BusinessApplicationId, relation.ConnectorId), ct);
        var relationIds = relations.Values.Select(relation => relation.Id).ToArray();
        var receivers = await db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Include(link => link.AccountTechnicalConnection).ThenInclude(identity => identity.Account)
            .Where(link => link.PersonId == personId && relationIds.Contains(link.BusinessApplicationConnectorId)).ToArrayAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(account => account.PersonId == personId && !account.IsDeleted).ToArrayAsync(ct);
        var accountIds = accounts.Select(account => account.Id).ToArray();
        var identities = await db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .Where(identity => !identity.IsDeleted && connectorIds.Contains(identity.ConnectorId)
                && accountIds.Contains(identity.AccountId)).ToArrayAsync(ct);
        var person = proposedPerson ?? await db.Persons.AsNoTracking().SingleAsync(person => person.Id == personId, ct);
        var automaticExistingLink = await LogicalAccountCandidates.AutomaticLinkEnabledAsync(db, ct);

        var result = new List<LogicalAccountRequirementPreviewDto>();
        foreach (var key in keys.OrderBy(key => key.ApplicationId).ThenBy(key => key.ConnectorId))
        {
            if (!applications.TryGetValue(key.ApplicationId, out var app) || !connectors.TryGetValue(key.ConnectorId, out var connector))
                continue;
            var relation = relations.GetValueOrDefault(key);
            var status = Classify(personId, app, connector, relation, receivers, accounts, identities);
            if (!status.HasValue) continue;
            var (name, reusable, nameIssue, namePolicyRevision) = status is MissingAccount or UnlinkedAccount
                ? await ApplicationConnectorAccountRecipientAccessService.FindAutomaticAccountCandidateAsync(db, person, connector, ct)
                : (null, null, null, null);
            if (reusable is not null) status = ReusableAccount;
            var candidates = status is UnlinkedAccount or ReusableAccount or AmbiguousAccount
                ? (await LogicalAccountCandidates.ReadAsync(db, personId, connector.Id, connector.TechnicalConnectionId, ct))
                    .Select(account => new LogicalAccountCandidateDto(account.PublicId, account.Username, account.Domain,
                        LogicalAccountCandidates.CanLinkAutomatically(account, personId), account.IdentityRevision, account.RowVersion)).ToArray()
                : [];
            var version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                PersonId = proposedPerson is null ? person.PublicId : (Guid?)null, ApplicationId = app.PublicId, ConnectorId = connector.PublicId, proposal, isReturn, At = requestedAt?.UtcDateTime, Status = status.Value, name, namePolicyRevision,
                Person = person.RowVersion, Application = app.RowVersion, Connector = connector.RowVersion,
                Roles = roleIds.Order().ToArray(), Permissions = permissionIds.Order().ToArray(),
                Connection = connector.TechnicalConnection?.RowVersion, Relation = relation?.RowVersion,
                ReusableAccountId = reusable?.PublicId, ReusableVersion = reusable?.RowVersion,
                Candidates = candidates.Select(candidate => new { candidate.AccountId, candidate.IdentityRevision, candidate.RowVersion }).ToArray(),
                AutomaticExistingLink = automaticExistingLink
            })));
            var assignee = await new LogicalAccountIncidentAssignment(db).ReadApplicationTechnicalOwnerAsync(app, ct);
            result.Add(new(app.PublicId, app.Name, connector.PublicId, connector.Name, effectiveAt,
                isReturn, status.Value, name, nameIssue, version, namePolicyRevision, assignee,
                reusable?.PublicId, connector.TechnicalConnection?.TechnicalPlatform?.Name, reusable?.IdentityRevision,
                connector.TechnicalConnection?.PublicId, connector.TechnicalConnection?.Name, candidates,
                automaticExistingLink && candidates is [{ CanLinkAutomatically: true }]));
        }
        return result;
    }

    private async Task<PolicyAccessReconciliationScope> ReadUnboundGrantTargetsAsync(
        EffectiveAccessCalculation calculation, CancellationToken ct, Func<EffectiveAccessOrigin, bool>? matchesSource = null)
    {
        if (calculation.Roles.Any(x => x.ExpectedOrigins.Any(o => o.ExcludedRoles != null || o.ExcludedPermissions != null)))
            return (await ExclusionImpact.ResolveAsync(db, calculation, ct, matchesSource)).Scope;
        bool IsUnboundRoot(EffectiveTechnicalAccess access)
            => access.ExpectedOrigins.Any(origin => !origin.ParentTechnicalRoleId.HasValue && !origin.AccountId.HasValue
                && (matchesSource is null || matchesSource(origin))
                && ApplicationConnectorAccountRecipientAccessService.IsPolicyOrigin(origin));

        return await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(new(
            calculation.Roles.Where(IsUnboundRoot).Select(access => access.AccessId).ToArray(), [],
            calculation.Permissions.Where(IsUnboundRoot).Select(access => access.AccessId).ToArray()), ct);
    }

    private async Task<PolicyAccessReconciliationScope> ReadTechnicalCompositionTargetsAsync(
        EffectiveAccessCalculation calculation, string type, long id, CancellationToken ct)
    {
        bool HasPolicyRoot(EffectiveTechnicalAccess access) => access.ExpectedOrigins.Any(origin =>
            !origin.ParentTechnicalRoleId.HasValue && !origin.AccountId.HasValue
            && ApplicationConnectorAccountRecipientAccessService.IsPolicyOrigin(origin));

        var roots = calculation.Roles.Where(HasPolicyRoot).Select(access => access.AccessId);
        var resolution = await new TechnicalRoleGraphResolutionService(db)
            .ResolveAsync(roots, TechnicalPermissionOperationTypes.Grant, ct);
        if (type == nameof(TechnicalPermission))
            return calculation.Permissions.Any(access => access.AccessId == id && HasPolicyRoot(access))
                || resolution.Targets.Any(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission && target.TargetId == id)
                ? new([], [], [id]) : PolicyAccessReconciliationScope.Empty;

        var affected = resolution.Targets.Where(target => target.Paths.Any(path => path.Any(step => step.TechnicalRoleId == id))).ToArray();
        return new([], affected.Where(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole).Select(target => target.TargetId).ToArray(),
            affected.Where(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission).Select(target => target.TargetId).ToArray());
    }

    private static bool MatchesSource(EffectiveAccessOrigin origin, string type, long id, HashSet<long> squads) => type switch
    {
        nameof(Person) => true,
        nameof(LaborRole) => origin.LaborRoleId == id,
        nameof(Position) => origin.PositionId == id,
        nameof(OrganizationUnitPosition) => origin.OrganizationUnitPositionId == id,
        nameof(OrganizationUnit) => origin.OrganizationUnitId == id,
        nameof(PositionLaborRole) => origin.SourceType == "FormalPositionRole" && origin.SourceId == id,
        nameof(PersonOrganizationalAssignment) => origin.PersonOrganizationalAssignmentId == id,
        nameof(PersonAdditionalLaborRoleAssignment) => origin.PersonAdditionalLaborRoleAssignmentId == id,
        nameof(PersonAgileRoleAssignment) => origin.PersonAgileRoleAssignmentId == id,
        nameof(AgileRole) => origin.AgileRoleId == id,
        nameof(AgileStructureRoleConfiguration) => origin.AgileStructureRoleConfigurationId == id,
        nameof(AgileTribe) => origin.StructureType == "Tribe" && origin.StructureId == id
            || origin.StructureType == "Squad" && origin.StructureId is long squad && squads.Contains(squad),
        nameof(AgileSquad) => origin.StructureType == "Squad" && origin.StructureId == id,
        nameof(AgileChapter) => origin.StructureType == "Chapter" && origin.StructureId == id,
        nameof(AgileGuild) => origin.StructureType == "Guild" && origin.StructureId == id,
        _ => false
    };

    private static LogicalAccountRequirementStatus? Classify(long personId, BusinessApplication app, Connector connector,
        BusinessApplicationConnector? relation, IReadOnlyList<ApplicationConnectorAccountRecipient> receivers,
        IReadOnlyList<Account> accounts, IReadOnlyList<AccountTechnicalConnection> identities)
    {
        var connection = connector.TechnicalConnection;
        var platform = connection?.TechnicalPlatform;
        if (relation is null || app.Status != "Active" || !IsActive(connector.Status)
            || connection is null || connection.IsDeleted || !IsActive(connection.Status)
            || platform is null || platform.IsDeleted || !IsActive(platform.Status))
            return UnavailableDestination;

        var links = receivers.Where(link => link.BusinessApplicationConnectorId == relation.Id).ToArray();
        var receiver = links.SingleOrDefault(link => !link.IsDeleted);
        if (receiver is not null)
        {
            var identity = receiver.AccountTechnicalConnection;
            var account = identity?.Account;
            return IsActive(receiver.Status) && identity is not null && !identity.IsDeleted
                && identity.TechnicalConnectionId == connection.Id && identity.ConnectorId == connector.Id
                && identity.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.Conflict
                && account is not null && !account.IsDeleted && account.PersonId == personId && IsActive(account.Status)
                && account.TechnicalPlatformId == platform.Id
                ? null : UnavailableRecipient;
        }
        if (links.Any(link => link.RetirementSnapshotJson != "{}"))
            return UnavailableRecipient;

        var candidates = accounts.Where(account => IsActive(account.Status) && account.AccountType == "Named").ToArray();
        var candidateIds = candidates.Select(account => account.Id).ToHashSet();
        var linked = identities.Where(identity => identity.ConnectorId == connector.Id && identity.TechnicalConnectionId == connection.Id
            && candidateIds.Contains(identity.AccountId)).ToArray();
        var hasConflict = linked.Any(identity => identity.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Conflict);
        linked = linked.Where(identity => identity.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.Conflict).ToArray();
        return linked.Length switch
        {
            1 when candidates.Single(account => account.Id == linked[0].AccountId).TechnicalPlatformId != platform.Id => UnavailableRecipient,
            1 => UnlinkedAccount,
            > 1 => AmbiguousAccount,
            _ when hasConflict => UnavailableRecipient,
            _ => MissingAccount
        };
    }

    internal async Task<(string? Name, string? Issue, string? PolicyRevision)> ReadProposedNameAsync(
        Person person, Connector connector, CancellationToken ct)
    {
        try
        {
            var policy = await AccountPolicyService.ReadPolicyAsync(db, connector.PublicId, ct);
            if (policy.Policy is null) return (null, "El Conector no tiene una regla de nombres habilitada.", policy.Revision);
            var template = AccountNamePolicyTemplate.Parse(policy.Policy);
            string? mainName = null;
            if (template.RequiredVariables.Contains("MainAccountName"))
            {
                var main = (await MainAccountService.ReadSourcesAsync(db, [person], ct))[person.PublicId];
                if (!main.CanUse) return (null, main.Error ?? "La Cuenta principal no está disponible para evaluar la regla.", policy.Revision);
                mainName = main.Username;
            }
            var name = template.BindLogicalAccountName(new Dictionary<string, string?>
            {
                ["EmployeeNumber"] = person.EmployeeNumber,
                ["FirstName"] = person.FirstName,
                ["LastName"] = person.LastName,
                ["Email"] = person.Email,
                ["MainAccountName"] = mainName
            });
            return (name, null, policy.Revision);
        }
        catch (AccountNamePolicyException error)
        {
            return (null, error.Message, null);
        }
    }

    private static bool IsActive(string status) => ApplicationConnectorAccountRecipientAccessService.IsActiveEntityStatus(status);

    private sealed record ApplicationConnectorKey(long ApplicationId, long ConnectorId);
}
