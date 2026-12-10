using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class OrganizationalNoticeService
{
    internal static async Task CaptureProposalAsync(SataxisDbContext db, ExecutionQueueItem task,
        PrepareEntityAccessChangeTaskRequest request, CancellationToken ct)
    {
        if (request.JobType != ExecutionQueueTypes.FormalOrganizationLifecycle) return;
        long personId;
        long assignmentId = 0;
        long? originId = null;
        long? destinationId = null;
        long? movementId = null;
        var action = "Assignment";
        if (request.EntityType == nameof(PersonOrganizationalAssignment))
        {
            var assignment = await db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
                .SingleAsync(row => row.Id == request.EntityId, ct);
            personId = assignment.PersonId; assignmentId = assignment.Id;
            originId = assignment.OrganizationUnitPositionId;
            action = request.OperationVariant switch
            {
                OrganizationalPlanOperations.CompensateMovement => "Return",
                OrganizationalPlanOperations.CancelMovement => "CancelMovement",
                OrganizationalPlanOperations.CancelReturn => "CancelReturn",
                OrganizationalPlanOperations.CancelClosure => "CancelClosure",
                PersonOrganizationalAssignmentDeletionKinds.PhysicalFutureCancellation => "CancelAssignment",
                PersonDefinitionModelCommand.PrimaryAssignment => "Primary",
                _ => request.OperationType == ExecutionOperationTypes.Move ? "Move" : "Close"
            };
            if (action == "Move" && request.ModelDefinitionJson is { } movementJson)
                destinationId = JsonSerializer.Deserialize<OrganizationalMovementProposal>(movementJson)?.TargetOrganizationUnitPositionId;
            if ((action is "Return" or "CancelMovement" or "CancelReturn" or "CancelClosure") && request.ModelDefinitionJson is { } cancellationJson)
            {
                var cancellation = JsonSerializer.Deserialize<OrganizationalPlanCancellation>(cancellationJson);
                movementId = cancellation?.MovementId;
                if (movementId.HasValue)
                {
                    var sourceId = await db.PersonOrganizationalMovements.Where(row => row.Id == movementId).Select(row => row.SourceAssignmentId).SingleAsync(ct);
                    destinationId = await db.PersonOrganizationalAssignments.IgnoreQueryFilters().Where(row => row.Id == sourceId)
                        .Select(row => (long?)row.OrganizationUnitPositionId).SingleAsync(ct);
                }
            }
            if (action == "Primary") destinationId = assignment.OrganizationUnitPositionId;
        }
        else if (request.EntityType == nameof(Person) && request.OperationVariant == PersonDefinitionModelCommand.OrganizationalAssignment)
        {
            var definition = request.AfterJson is { } definitionJson
                ? JsonSerializer.Deserialize<OrganizationalAssignmentCreationDefinition>(definitionJson, PersonDefinitionModelCommand.Json)
                : null;
            if (definition is null)
                throw new InvalidOperationException("La propuesta no conserva su asignación organizativa.");
            personId = request.EntityId;
            destinationId = await db.OrganizationUnitPositions.Where(row => row.PublicId == definition.Assignment.OrganizationUnitPositionId)
                .Select(row => (long?)row.Id).SingleAsync(ct);
        }
        else return;
        var person = await db.Persons.IgnoreQueryFilters().SingleAsync(row => row.Id == personId, ct);
        var context = new OrganizationalNoticeContext(1, action, personId, person.FullName, assignmentId,
            await PositionAsync(db, originId, ct), await PositionAsync(db, destinationId, ct), DateTimeOffset.UtcNow,
            false, task.RequestedBySysUserId, null, task.PublicId, movementId);
        OrganizationalNoticeMetadata.WriteProposal(task, context);
    }

    internal static async Task<bool> PublishUnappliedFailureAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        if (task.Status != ExecutionQueueStatuses.Failed || !task.FinishedAt.HasValue || await OrganizationalNoticeMetadata.OwnsStagesAsync(db, task, ct)) return false;
        var proposal = OrganizationalNoticeMetadata.ReadProposal(task);
        if (proposal is null) return false;
        var scope = await ReadBusinessScopeAsync(db, task, [proposal.PersonId], ct);
        if (scope.Pending || !await OperationFinalNotice.CanPublishAsync(db, task.PublicId, "Failed", false, ct)) return true;
        await PublishAsync(db, task, proposal, "unapplied:1",
            NotificationEventTitles.Suffix("No se pudo aplicar " + proposal.Label.ToLowerInvariant(), ": " + NotificationEventTitles.Text(proposal.PersonName, 120)), "Error", task.FinishedAt.Value, ct);
        return true;
    }

    internal static async Task PublishAppliedRecoveryAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        if (task.Status != ExecutionQueueStatuses.Completed || !task.FinishedAt.HasValue) return;
        var proposal = OrganizationalNoticeMetadata.ReadProposal(task);
        if (proposal is null || !await db.NotificationOccurrences.AnyAsync(row => row.ExecutionId == task.PublicId
            && row.Kind == OrganizationalNoticeContext.Kind && row.Severity == "Error" && row.EventKey.Contains(":unapplied:"), ct)) return;
        // Se recuperó la aplicación de la programación. Sus tramos efectivos
        // conservan finales propios; una fecha futura no bloquea este hecho local.
        if (!await OperationFinalNotice.CanPublishAsync(db, task.PublicId, ExecutionQueueStatuses.Completed, false, ct)) return;
        const string code = "applied:1";
        var feminine = proposal.Action is not ("Move" or "Return" or "Primary");
        await PublishAsync(db, task, proposal, code, NotificationEventTitles.Suffix(proposal.Label + (feminine ? " aplicada" : " aplicado")
            + " tras reintento", ": " + NotificationEventTitles.Text(proposal.PersonName, 120)), "Success", task.FinishedAt.Value, ct);
        var key = $"org:{task.PublicId:D}:{code}";
        var evidence = db.NotificationOccurrences.Local.FirstOrDefault(row => row.EventKey == key)
            ?? await db.NotificationOccurrences.SingleAsync(row => row.EventKey == key, ct);
        await SATAxis.Infrastructure.Persistence.NotificationFollowUpPersistence.GovernedResultAsync(db, evidence, ExecutionQueueStatuses.Completed, ct);
    }

    internal static async Task PublishStageRegistrationFailureAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        if (task.Status != ExecutionQueueStatuses.Failed || !task.FinishedAt.HasValue
            || OrganizationalNoticeMetadata.ReadProposal(task) is not { } proposal
            || !await OrganizationalNoticeMetadata.OwnsStagesAsync(db, task, ct)) return;
        var applied = db.AccessChangeEntitySnapshots.Local.FirstOrDefault(x => x.ExecutionQueueItemId == task.Id)?.AppliedAt
            ?? await db.AccessChangeEntitySnapshots.Where(x => x.ExecutionQueueItemId == task.Id).Select(x => x.AppliedAt).SingleOrDefaultAsync(ct);
        if (!applied.HasValue || !await OperationFinalNotice.CanPublishAsync(db, task.PublicId, "Failed", false, ct)) return;
        await PublishAsync(db, task, proposal, "result:Failed:1",
            NotificationEventTitles.Reference("Cambio organizativo aplicado: cierre finalizado con errores", proposal.PersonName),
            "Error", task.FinishedAt.Value, ct);
    }
}
