using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class TechnicalRelatedOperationSummaryQuery
{
    private static readonly JsonSerializerOptions ProposalJson = new(JsonSerializerDefaults.Web);
    private sealed record Proposal(long TaskId, long EntityId, string EntityType, string OperationType, string Before, string After);
    private sealed record Contribution<T>(T ContributingTechnicalRoleId);
    private sealed record Composition<T>(bool IsDeleted, string? Status, T[]? TechnicalRoleIds, T[]? TechnicalPermissionIds,
        Contribution<T>[]? RoleRelations, long? BusinessApplicationId, long? ConnectorId, long? TechnicalAccessResourceId, long? TechnicalPlatformId);
    private sealed record PublicScope(Guid? TechnicalConnectionId, Guid? TechnicalPlatformId);
    private sealed record Recipient(long Id, Guid ApplicationId, Guid ConnectorId, string? Status, string? SelectionSource);
    private sealed record AccountReferences(Recipient[]? Recipients, AccountConnection[]? ConnectionTargets, long[]? RecipientIds, long[]? ConnectorIds);
    private sealed record AccountConnection(long ConnectorId);
    private sealed record ApplicationEnvelope(ApplicationBaseline? Baseline, ApplicationDefinition? Definition);
    private sealed record ApplicationBaseline(ApplicationConnector[]? Connectors, PublicDefinitionState[]? Roles, PublicDefinitionState[]? Permissions);
    private sealed record PublicDefinitionState(Guid Id, PublicDefinition? Definition);
    private sealed record ApplicationConnector(Guid ConnectorId, string? ExternalApplicationIdentifier);
    private sealed record ApplicationDefinition(ApplicationProfile? Application, ApplicationConnector[]? ConnectorConfigurations,
        Draft[]? Roles, Draft[]? Permissions);
    private sealed record ApplicationProfile(Guid[]? ConnectorIds);
    private sealed record Draft(Guid? Id, string? Operation, PublicDefinition? Definition);
    private sealed record PublicDefinition(string? Status, Guid? ConnectorId, Guid? TechnicalAccessResourceId,
        Guid[]? TechnicalPermissionIds, Contribution<Guid>[]? RoleRelations);
    private sealed record RootLabel(long Id, Guid PublicId, string Label);

    private static T? Read<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, ProposalJson); }
        catch (JsonException) { return null; }
    }
    private static bool Inactive(bool deleted, string? status) => deleted || status is "Inactive" or "Inactivo" or "Inactiva" or "Retirado";
    private static IEnumerable<T> Changed<T>(IEnumerable<T>? before, IEnumerable<T>? after)
        => (before ?? []).Except(after ?? []).Concat((after ?? []).Except(before ?? [])).Distinct();

    private static async Task AddProposalsAsync(SataxisDbContext db, string type, IReadOnlyDictionary<long, Guid> owners,
        List<RelatedOperationSubject> subjects, CancellationToken ct)
    {
        if (type == nameof(Account)) return;
        var direct = owners.SelectMany(owner => new[] { (Text: owner.Key.ToString(CultureInfo.InvariantCulture), OwnerId: owner.Key), (Text: owner.Value.ToString("D"), OwnerId: owner.Key) })
            .ToDictionary(item => item.Text, item => item.OwnerId, StringComparer.OrdinalIgnoreCase);
        var applicationScopes = type == nameof(BusinessApplication)
            ? await ApplicationScopesAsync(db, owners.Keys.ToArray(), ct) : new ApplicationCompositionScopes([], []);
        var queue = ScopeProposals(db, type, direct.Keys.ToArray(),
            applicationScopes.Roles.Keys.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray(),
            applicationScopes.Permissions.Keys.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray(), out var families);
        var jobs = GovernedExecutionQueueJobTypes.All.ToArray();
        var proposals = await (from task in queue.IgnoreQueryFilters().AsNoTracking()
            join snapshot in db.AccessChangeEntitySnapshots.IgnoreQueryFilters().AsNoTracking() on task.Id equals snapshot.ExecutionQueueItemId
            where !task.IsDeleted && !snapshot.IsDeleted && EF.Constant(jobs).Contains(task.JobType)
                && task.EntityId == snapshot.EntityId && task.EntityType == snapshot.EntityType
                && EF.Constant(families).Contains(snapshot.EntityType)
            select new Proposal(task.Id, snapshot.EntityId, task.EntityType, task.OperationType, snapshot.BeforeJson, snapshot.AfterJson)).ToArrayAsync(ct);
        var links = new List<(long OwnerId, Proposal Proposal, string Label)>();
        var consultOnly = new HashSet<(long OwnerId, long TaskId)>();
        var proposedRoleIds = proposals.Where(item => item.EntityType == nameof(TechnicalRole)).Select(item => item.EntityId).Distinct().ToArray();
        var logicalRoleIds = type == nameof(BusinessApplication)
            ? (await db.TechnicalRoles.IgnoreQueryFilters().AsNoTracking().Where(item => proposedRoleIds.Contains(item.Id)
                && item.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer).Select(item => item.Id).ToArrayAsync(ct)).ToHashSet()
            : [];
        void Link(Proposal proposal, string? reference, string label, IReadOnlyDictionary<string, long>? mapping = null)
        {
            if (reference is not null && (mapping ?? direct).TryGetValue(reference, out var id)
                && !(type == proposal.EntityType && id == proposal.EntityId)) links.Add((id, proposal, label));
        }
        void Number(Proposal proposal, long? id, string label, IReadOnlyDictionary<string, long>? mapping = null)
            => Link(proposal, id?.ToString(CultureInfo.InvariantCulture), label, mapping);
        void Public(Proposal proposal, Guid? id, string label, IReadOnlyDictionary<string, long>? mapping = null)
            => Link(proposal, id?.ToString("D"), label, mapping);
        foreach (var proposal in proposals)
        {
            if (proposal.EntityType is nameof(TechnicalRole) or nameof(TechnicalPermission) or nameof(AgileStructureRoleConfiguration))
            {
                var before = Read<Composition<long>>(proposal.Before);
                var after = Read<Composition<long>>(proposal.After);
                var beforeActive = before is not null && !Inactive(before.IsDeleted, before.Status);
                var afterActive = after is not null && !Inactive(after.IsDeleted, after.Status);
                var label = proposal.EntityType == nameof(AgileStructureRoleConfiguration) ? "Configuración Agile" : proposal.EntityType == nameof(TechnicalRole) ? "Rol técnico" : "Permiso técnico";
                if (type == nameof(BusinessApplication) && proposal.EntityType == nameof(TechnicalRole)
                    && logicalRoleIds.Contains(proposal.EntityId))
                {
                    void Affected(IEnumerable<long> changed, IReadOnlyDictionary<long, long[]> mapping)
                    {
                        foreach (var id in changed)
                            foreach (var owner in mapping.GetValueOrDefault(id) ?? [])
                            {
                                links.Add((owner, proposal, "Composición de Rol técnico"));
                                consultOnly.Add((owner, proposal.TaskId));
                            }
                    }
                    Affected(Changed(beforeActive ? before?.TechnicalPermissionIds : [], afterActive ? after?.TechnicalPermissionIds : []), applicationScopes.Permissions);
                    Affected(Changed(beforeActive ? before?.RoleRelations?.Select(item => item.ContributingTechnicalRoleId) : [],
                        afterActive ? after?.RoleRelations?.Select(item => item.ContributingTechnicalRoleId) : []), applicationScopes.Roles);
                }
                if (proposal.EntityType != nameof(AgileStructureRoleConfiguration))
                    foreach (var scope in new[] { before, after }.Where(scope => scope is not null))
                    {
                        if (type == nameof(BusinessApplication)) Number(proposal, scope!.BusinessApplicationId, label);
                        if (type == nameof(TechnicalAccessResource)) Number(proposal, scope!.TechnicalAccessResourceId, label);
                    }
            }
            if (proposal.EntityType == nameof(BusinessApplication))
            {
                var envelope = Read<ApplicationEnvelope>(proposal.After);
                var definition = envelope?.Definition;
                foreach (var draft in definition?.Roles ?? [])
                {
                    if (type == nameof(TechnicalRole) && draft.Id is { } roleId
                        && RelatedProposalVisibility.OnlyApplicationTechnicalDefinition(proposal.After, type, roleId))
                        Public(proposal, roleId, "Rol técnico");
                    // El ID público identifica el estado anterior; la versión conserva su autoridad en el comando.
                    var before = draft.Id is null ? null : envelope?.Baseline?.Roles?.SingleOrDefault(item => item.Id == draft.Id)?.Definition;
                    var after = draft.Definition;
                    if (type == nameof(TechnicalAccessResource))
                        foreach (var value in new[] { before, after }) Public(proposal, value?.TechnicalAccessResourceId, "Rol técnico");
                }
                foreach (var draft in definition?.Permissions ?? [])
                {
                    if (type == nameof(TechnicalPermission) && draft.Id is { } permissionId
                        && RelatedProposalVisibility.OnlyApplicationTechnicalDefinition(proposal.After, type, permissionId))
                        Public(proposal, permissionId, "Permiso técnico");
                    var before = draft.Id is null ? null : envelope?.Baseline?.Permissions?.SingleOrDefault(item => item.Id == draft.Id)?.Definition;
                    if (type == nameof(TechnicalAccessResource))
                        foreach (var value in new[] { before, draft.Definition }) Public(proposal, value?.TechnicalAccessResourceId, "Permiso técnico");
                }
            }
        }
        foreach (var family in links.DistinctBy(link => (link.OwnerId, link.Proposal.TaskId)).GroupBy(link => link.Proposal.EntityType))
        {
            var ids = family.Select(link => link.Proposal.EntityId).Distinct().ToArray();
            IQueryable<RootLabel> query = family.Key switch
            {
                nameof(TechnicalRole) => db.TechnicalRoles.IgnoreQueryFilters().Where(item => ids.Contains(item.Id)).Select(item => new RootLabel(item.Id, item.PublicId, "Rol técnico " + item.Name)),
                nameof(TechnicalPermission) => db.TechnicalPermissions.IgnoreQueryFilters().Where(item => ids.Contains(item.Id)).Select(item => new RootLabel(item.Id, item.PublicId, "Permiso técnico " + item.Name)),
                nameof(LaborRole) => db.LaborRoles.IgnoreQueryFilters().Where(item => ids.Contains(item.Id)).Select(item => new RootLabel(item.Id, item.PublicId, "Rol laboral " + item.Name)),
                nameof(Account) => db.Accounts.IgnoreQueryFilters().Where(item => ids.Contains(item.Id)).Select(item => new RootLabel(item.Id, item.PublicId, "Cuenta " + item.Username)),
                nameof(BusinessApplication) => db.BusinessApplications.IgnoreQueryFilters().Where(item => ids.Contains(item.Id)).Select(item => new RootLabel(item.Id, item.PublicId, "Aplicación " + item.Name)),
                nameof(Connector) => db.Connectors.IgnoreQueryFilters().Where(item => ids.Contains(item.Id)).Select(item => new RootLabel(item.Id, item.PublicId, "Conector " + item.Name)),
                nameof(TechnicalConnection) => db.TechnicalConnections.IgnoreQueryFilters().Where(item => ids.Contains(item.Id)).Select(item => new RootLabel(item.Id, item.PublicId, "Conexión " + item.Name)),
                nameof(AgileStructureRoleConfiguration) => db.AgileStructureRoleConfigurations.IgnoreQueryFilters().Where(item => ids.Contains(item.Id)).Select(item => new RootLabel(item.Id, item.PublicId, "Configuración de Rol Agile")),
                _ => throw new InvalidOperationException("Productor técnico no reconocido.")
            };
            var roots = await query.AsNoTracking().ToDictionaryAsync(item => item.Id, ct);
            foreach (var link in family)
                if (roots.TryGetValue(link.Proposal.EntityId, out var root))
                    subjects.Add(new(link.OwnerId, family.Key, root.Id, root.PublicId, link.Label, root.Label) {
                        OnlyTaskId = link.Proposal.TaskId,
                        CanManageFromContext = consultOnly.Contains((link.OwnerId, link.Proposal.TaskId)) ? false : null });
        }
    }
}
