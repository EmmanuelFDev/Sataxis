using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Data;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed record AgileAssignmentAccountChoices(DateTimeOffset? EffectiveStart, IReadOnlyList<AcceptedLogicalAccountDecision> Decisions,
    AccessExclusionSelection? Exclusions = null)
{
    internal static async Task<PersonAgileRoleAssignment?> ReadAppliedAssignmentAsync(SataxisDbContext db,
        ExecutionQueueItem approval, CancellationToken ct)
    {
        if (approval.IsDeleted || approval.EntityId is not long assignmentId
            || approval.Status is not (ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Completed)
            || Read(approval) is null)
            return null;
        var assignment = await db.PersonAgileRoleAssignments.AsNoTracking().SingleOrDefaultAsync(row => row.Id == assignmentId, ct);
        if (assignment is null) return null;
        if (approval.JobType == ExecutionQueueTypes.PersonAgileRoleAssignmentApplication && assignment.ExecutionQueueItemId != approval.Id)
            return null;
        var proposal = await db.AccessChangeEntitySnapshots.AsNoTracking()
            .Where(snapshot => !snapshot.IsDeleted && snapshot.ExecutionQueueItemId == approval.Id
                && snapshot.EntityType == nameof(PersonAgileRoleAssignment) && snapshot.EntityId == assignmentId
                && snapshot.AppliedAt != null && snapshot.RevertedAt == null)
            .Select(snapshot => snapshot.AfterJson).SingleOrDefaultAsync(ct);
        return proposal is not null && TemporalValidityAuthorization.TryStart(proposal, out var start)
            && assignment.StartDate == start ? assignment : null;
    }

    internal static AgileAssignmentAccountChoices? Read(ExecutionQueueItem origin)
    {
        if (origin.RequestSource != "SATAxis.AccessChange" || origin.EntityType != nameof(PersonAgileRoleAssignment))
            return null;
        using var payload = JsonDocument.Parse(origin.PayloadJson);
        var creation = origin.JobType == ExecutionQueueTypes.PersonAgileRoleAssignmentApplication
            && origin.OperationType == ExecutionOperationTypes.AssignRelation;
        var validityEdit = origin.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            && origin.OperationType == ExecutionOperationTypes.UpdateAttributes
            && payload.RootElement.TryGetProperty("operationVariant", out var variant)
            && variant.GetString() == AgileAssignmentPlanOperations.EditValidity;
        if (!creation && !validityEdit) return null;
        return payload.RootElement.TryGetProperty("modelDefinitionJson", out var definition)
            && definition.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(definition.GetString())
            ? JsonSerializer.Deserialize<AgileAssignmentAccountChoices>(definition.GetString()!) : null;
    }
}
