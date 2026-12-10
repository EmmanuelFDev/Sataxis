using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileEnterpriseService
{
    public async Task<UseCaseResponse> PreviewAssignmentValidityAccountsAsync(Guid id, AgileAssignmentPlanRequest request,
        CancellationToken cancellationToken = default)
    {
        var assignment = await _db.PersonAgileRoleAssignments.AsNoTracking()
            .SingleOrDefaultAsync(row => row.PublicId == id, cancellationToken);
        if (assignment is null) return UseCaseResponse.NotFound("No se encontró la asignación Agile.");
        UpdateVersion.RequireMatch(request.RowVersion, assignment.RowVersion);
        var before = AssignmentPlanSnapshot(assignment);
        var after = before.DeepClone().AsObject();
        var validation = await BuildAssignmentPlanAsync(assignment, AgileAssignmentPlanOperations.EditValidity, null,
            request.Validity, after, cancellationToken);
        if (validation is not null) return validation;
        await RequireAssignmentPlanAsync(AgileAssignmentPlanOperations.EditValidity, before, after, request, cancellationToken);
        var (_, requirements) = await ReadValidityEditAccountRequirementsAsync(assignment, request.Validity!, cancellationToken);
        return UseCaseResponse.Ok(requirements);
    }

    private async Task<(DateTimeOffset? FutureStart, IReadOnlyList<LogicalAccountRequirementPreviewDto> Requirements)>
        ReadValidityEditAccountRequirementsAsync(PersonAgileRoleAssignment assignment, AgileAssignmentValidityChange change, CancellationToken ct)
    {
        var context = await ReadAssignmentContextAsync(_db, assignment.StructureType,
            (assignment.TribeId ?? assignment.SquadId ?? assignment.ChapterId ?? assignment.GuildId)!.Value, assignment.AgileRoleId, ct);
        if (context?.EffectiveValidity is not { } configuration) return (null, []);
        var oldPeriod = configuration.Intersect(new(assignment.StartDate, assignment.EndDate));
        var proposedPeriod = configuration.Intersect(new(change.ValidFrom, change.ValidTo));
        var now = DateTimeOffset.UtcNow;
        var futureStart = proposedPeriod.ValidFrom is { } start && start > now ? start : (DateTimeOffset?)null;
        var at = futureStart ?? now;
        if (!proposedPeriod.HasOverlap || !proposedPeriod.Contains(at)
            || futureStart is null && oldPeriod.Contains(now)
            || futureStart.HasValue && oldPeriod.ValidFrom == futureStart && oldPeriod.Contains(at))
            return (null, []);

        var proposed = new PersonAgileRoleAssignment
        {
            PersonId = assignment.PersonId, AgileRoleId = assignment.AgileRoleId,
            StructureType = assignment.StructureType, TribeId = assignment.TribeId, SquadId = assignment.SquadId,
            ChapterId = assignment.ChapterId, GuildId = assignment.GuildId, StartDate = proposedPeriod.ValidFrom,
            EndDate = proposedPeriod.ValidTo
        };
        var requirements = await new LogicalAccountRequirementPlanner(_db).ForRoleAssignmentAsync(assignment.PersonId, at, null, proposed,
            new { assignment.PublicId, assignment.RowVersion, change.AssignmentMode, proposed.EndDate },
            change.ValidFrom, ct, replacedAgileAssignmentId: assignment.Id);
        return (futureStart, requirements);
    }

    private async Task<UseCaseResponse?> BuildAssignmentValidityEditAsync(PersonAgileRoleAssignment assignment,
        AgileAssignmentValidityChange? change, JsonObject after, CancellationToken ct)
    {
        if (change is null || !change.ValidFrom.HasValue)
            return UseCaseResponse.BadRequest("Indique la fecha y hora de inicio de la asignación Agile.");
        if (change.AssignmentMode is not ("Permanente" or "Temporal" or "Suplencia" or "Excepción"))
            return UseCaseResponse.BadRequest("Seleccione una modalidad de asignación Agile válida.");
        if (change.AssignmentMode == "Permanente" ? change.ValidTo.HasValue : !change.ValidTo.HasValue)
            return UseCaseResponse.BadRequest("Permanente requiere un fin abierto. Las demás modalidades requieren fecha y hora de fin.");
        var period = new AgileValidityPeriod(change.ValidFrom?.ToUniversalTime(), change.ValidTo?.ToUniversalTime());
        if (!period.HasOverlap)
            return UseCaseResponse.BadRequest("La fecha y hora de fin deben ser posteriores al inicio.");
        if (period == new AgileValidityPeriod(assignment.StartDate, assignment.EndDate) && change.AssignmentMode == assignment.AssignmentMode)
            return UseCaseResponse.BadRequest("Cambie la modalidad o las fechas de la asignación antes de guardar.");
        var validation = await ValidateAssignmentPlanPeriodAsync(assignment, period, ct);
        if (validation is not null) return validation;
        after["ValidFrom"] = SnapshotDate(period.ValidFrom);
        after["ValidTo"] = SnapshotDate(period.ValidTo);
        after["AssignmentMode"] = change.AssignmentMode;
        return null;
    }

    private async Task CaptureAssignmentValidityEditScopeAsync(PersonAgileRoleAssignment assignment, long queueId, CancellationToken ct)
    {
        var queue = _db.ExecutionQueueItems.Local.SingleOrDefault(x => x.Id == queueId)
            ?? await _db.ExecutionQueueItems.SingleAsync(x => x.Id == queueId, ct);
        var scope = (await ReadAssignmentValidityEditTargetsAsync(assignment, ct)) with
        {
            GrantTechnicalRoleIds = [], GrantTechnicalPermissionIds = []
        };
        queue.ResultJson = new PolicyAccessReconciliationCheckpoint(queue.EntityType, assignment.Id,
            new Dictionary<long, PolicyAccessReconciliationScope> { [assignment.PersonId] = scope }).Write(queue.ResultJson);
        await TemporalAccessDestinationBinding.CaptureAsync(_db, queue, ct);
    }

    private async Task<PolicyAccessReconciliationScope> ReadAssignmentValidityEditTargetsAsync(PersonAgileRoleAssignment assignment, CancellationToken ct)
    {
        var scope = await new PolicyAccessReconciliationScopeService(_db)
            .ForAgileAssignmentsAsync(assignment.PersonId, [assignment.Id], ct, includeSourceHistory: false);
        return await new PolicyAccessReconciliationScopeMaterializer(_db).MaterializeAsync(scope, ct);
    }

    private async Task<UseCaseResponse> ApplyAssignmentValidityEditAsync(PersonAgileRoleAssignment assignment,
        AgileAssignmentValidityChange change, ExecutionQueueItem queue, AccessChangeEntitySnapshot snapshot, CancellationToken ct)
    {
        var authority = PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson);
        if (authority is null || authority.EntityType != queue.EntityType || authority.EntityId != assignment.Id
            || authority.PersonScopes.Count != 1 || !authority.PersonScopes.TryGetValue(assignment.PersonId, out var frozen))
            throw new InvalidOperationException("La corrección de vigencia no conserva sus destinos autorizados.");

        var now = DateTimeOffset.UtcNow;
        var before = (await ReadAssignmentValidityAsync(_db, assignment, ct)).EffectiveValidity;
        await AccessExclusionRules.ConsolidateAsync(_db, assignment.PersonId, now, ct);
        assignment.StartDate = change.ValidFrom;
        assignment.EndDate = change.ValidTo;
        assignment.AssignmentMode = change.AssignmentMode;
        await _db.SaveChangesAsync(ct);
        var after = (await ReadAssignmentValidityAsync(_db, assignment, ct)).EffectiveValidity;
        var wasEffective = before?.Contains(now) == true;
        var isEffective = after?.Contains(now) == true;
        if (wasEffective != isEffective || isEffective && before?.ValidTo != after?.ValidTo)
        {
            var current = await ReadAssignmentValidityEditTargetsAsync(assignment, ct);
            var roles = frozen.TechnicalRoleIds.Intersect(current.TechnicalRoleIds).Order().ToArray();
            var permissions = frozen.TechnicalPermissionIds.Intersect(current.TechnicalPermissionIds).Order().ToArray();
            if (roles.Length > 0 || permissions.Length > 0)
            {
                var scope = new PolicyAccessReconciliationScope([], roles, permissions, AccountIds: frozen.AccountIds,
                    ReconcileAccountSelection: !wasEffective && isEffective,
                    RemovedTechnicalRoleIds: wasEffective && !isEffective ? roles : [],
                    RemovedTechnicalPermissionIds: wasEffective && !isEffective ? permissions : [],
                    GrantTechnicalRoleIds: !wasEffective && isEffective ? roles : [],
                    GrantTechnicalPermissionIds: !wasEffective && isEffective ? permissions : []);
                await PersonDefinitionContinuation.EnqueueAgileValidityEditAsync(_db, queue, assignment.Id, assignment.PersonId, now, scope, ct,
                    !wasEffective && isEffective ? AgileAssignmentAccountChoices.Read(queue)?.Decisions : null);
            }
        }
        await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, snapshot, ct);
        await AgileCatalogNotice.CaptureAssignmentAsync(_db, assignment, queue.Id, false, ct, validity: true,
            planOperation: SATAxis.Application.Agile.AgileAssignmentPlanOperations.EditValidity);
        await new AgileExpirationService(_db).RefreshSourceScheduleAsync(nameof(PersonAgileRoleAssignment), assignment.Id, ct, queue.Id);
        return UseCaseResponse.Ok(new { applied = true, id = assignment.PublicId, message = "Se actualizó la vigencia de la asignación Agile." });
    }
}
