using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

// La baja definitiva retira las fuentes; una suspensión conserva su definición.
internal static class PersonEmploymentTermination
{
    private const string Contract = "person-employment-termination-v1";
    private static readonly string[] ClosedAgileStatuses =
        ["Removido", "Removed", "Retirado", "Revoked", "Revocado", "Cancelled", "Cancelado", "Expired", "Vencido"];

    internal static bool IsRequested(PersonUpdateSnapshot before, PersonUpdateSnapshot after) =>
        !PersonEmploymentStatuses.IsTerminated(before.EmploymentStatus)
        && PersonEmploymentStatuses.IsTerminated(after.EmploymentStatus);

    internal static async Task<string> CaptureAsync(SataxisDbContext db, long personId, CancellationToken ct)
        => JsonSerializer.Serialize(await ReadAsync(db, personId, DateTimeOffset.UtcNow, ct));

    internal static async Task RequireCanAssignAsync(SataxisDbContext db, long personId, CancellationToken ct)
    {
        var status = await db.Persons.AsNoTracking().Where(x => x.Id == personId && !x.IsDeleted)
            .Select(x => x.EmploymentStatus).SingleOrDefaultAsync(ct);
        if (PersonEmploymentStatuses.IsTerminated(status))
            throw new ResourceVersionConflictException("La Identidad está en Baja y no puede recibir nuevas asignaciones. Revise su estado antes de asignar un puesto o un Rol.");
    }

    private sealed record AssignmentVersion(long Id, string RowVersion);
    private sealed record Definition(string Contract, long PersonId, DateTimeOffset CapturedAt,
        AssignmentVersion[] Organizational, AssignmentVersion[] Additional, AssignmentVersion[] Agile);

    internal static IReadOnlySet<(string EntityType, long Id)>? ReadTerminalReferences(string? variant, string? modelDefinition,
        string? beforeJson, string? afterJson, long personId)
    {
        string? definitionJson = null;
        if (variant == PersonDeletionDefinition.Variant)
        {
            var deletion = JsonSerializer.Deserialize<PersonDeletionDefinition>(modelDefinition ?? "{}", new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (deletion?.PersonId != personId) throw new ResourceVersionConflictException("La eliminación no conserva su Identidad original.");
            definitionJson = deletion.AssignmentsJson;
        }
        else if (variant == "PersonAgileLifecycle" && modelDefinition is not null)
        {
            var before = JsonSerializer.Deserialize<PersonUpdateSnapshot>(beforeJson ?? "{}");
            var after = JsonSerializer.Deserialize<PersonUpdateSnapshot>(afterJson ?? "{}");
            if (before is null || after is null || !IsRequested(before, after)) return null;
            definitionJson = modelDefinition;
        }
        if (definitionJson is null) return null;
        var definition = JsonSerializer.Deserialize<Definition>(definitionJson);
        if (definition?.Contract != Contract || definition.PersonId != personId || definition.Organizational is null
            || definition.Additional is null || definition.Agile is null)
            throw new ResourceVersionConflictException("El cierre definitivo no conserva las asignaciones que debe retirar.");
        return definition.Organizational.Select(x => (nameof(PersonOrganizationalAssignment), x.Id))
            .Concat(definition.Additional.Select(x => (nameof(PersonAdditionalLaborRoleAssignment), x.Id)))
            .Concat(definition.Agile.Select(x => (nameof(PersonAgileRoleAssignment), x.Id))).ToHashSet();
    }

    internal static bool IsUnstartedContinuation(ExecutionQueueItem task, long personId, IReadOnlySet<(string EntityType, long Id)> references)
    {
        if (task.JobType != ExecutionQueueTypes.AccessModelReconciliation || task.Attempts != 0 || task.StartedAt.HasValue
            || task.Status is not (ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Paused)
            || task.RequestSource is not (PersonDefinitionContinuation.Source or PersonDefinitionContinuation.AgileValidityEditSource or "SATAxis.FormalOrganizationLifecycle")
            || task.EntityId is not long id || !references.Contains((task.EntityType, id))) return false;
        var payload = JsonSerializer.Deserialize<ContinuationIdentity>(task.PayloadJson, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return payload is not null && payload.EntityType == task.EntityType && payload.EntityId == id
            && payload.PersonIds is [var owner] && owner == personId;
    }

    private sealed record ContinuationIdentity(string EntityType, long EntityId, long[] PersonIds);

    internal static async Task<HashSet<long>> ResolveOrderingBypassAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        if (task.EntityType != nameof(Person) || task.EntityId is not long personId
            || task.OperationType is not (ExecutionOperationTypes.Delete or ExecutionOperationTypes.Deactivate)) return [];
        using var document = JsonDocument.Parse(task.PayloadJson);
        var root = document.RootElement;
        var variant = root.TryGetProperty("operationVariant", out var value) ? value.GetString() : null;
        var definition = root.TryGetProperty("modelDefinitionJson", out value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var before = root.TryGetProperty("beforeJson", out value) ? value.GetString() : null;
        var after = root.TryGetProperty("afterJson", out value) ? value.GetString() : null;
        var references = ReadTerminalReferences(variant, definition, before, after, personId);
        if (references is null) return [];
        var ids = references.Select(x => x.Id).Distinct().ToArray();
        var tasks = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().Where(x => !x.IsDeleted
            && x.Id != task.Id && x.EntityId.HasValue && ids.Contains(x.EntityId.Value)
            && x.JobType == ExecutionQueueTypes.AccessModelReconciliation && x.Attempts == 0).ToArrayAsync(ct);
        return tasks.Where(x => IsUnstartedContinuation(x, personId, references)).Select(x => x.Id).ToHashSet();
    }

    private static async Task<Definition> ReadAsync(SataxisDbContext db, long personId, DateTimeOffset at, CancellationToken ct)
    {
        var organizational = await db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && x.PersonId == personId && (!x.ValidTo.HasValue || x.ValidTo > at))
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.RowVersion }).ToArrayAsync(ct);
        var additional = await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && x.PersonId == personId && (!x.ValidTo.HasValue || x.ValidTo > at))
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.RowVersion }).ToArrayAsync(ct);
        var today = new DateTimeOffset(at.UtcDateTime.Date, TimeSpan.Zero);
        var agile = await db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && x.PersonId == personId && !x.RemovalCompletedAt.HasValue
                && !ClosedAgileStatuses.Contains(x.Status) && (!x.EndDate.HasValue || x.EndDate >= today))
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.RowVersion }).ToArrayAsync(ct);
        return new(Contract, personId, at,
            organizational.Select(x => new AssignmentVersion(x.Id, Convert.ToBase64String(x.RowVersion))).ToArray(),
            additional.Select(x => new AssignmentVersion(x.Id, Convert.ToBase64String(x.RowVersion))).ToArray(),
            agile.Select(x => new AssignmentVersion(x.Id, Convert.ToBase64String(x.RowVersion))).ToArray());
    }

    internal static async Task ApplyAsync(SataxisDbContext db, IAuditWriter audit, Person person,
        PersonUpdateSnapshot before, PersonUpdateSnapshot after, long taskId, CancellationToken ct)
    {
        if (!IsRequested(before, after)) return;
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        if (!payload.RootElement.TryGetProperty("modelDefinitionJson", out var stored)
            || stored.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException("La baja no conserva las asignaciones que debe finalizar. Cancele la propuesta y solicite nuevamente la baja.");
        await ApplyCapturedAsync(db, audit, person, taskId, stored.GetString()!, ct);
    }

    internal static async Task ApplyCapturedAsync(SataxisDbContext db, IAuditWriter audit, Person person,
        long taskId, string definitionJson, CancellationToken ct)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        var definition = JsonSerializer.Deserialize<Definition>(definitionJson)
            ?? throw new InvalidOperationException("La definición de la baja de Identidad no es válida.");
        if (definition.Contract != Contract || definition.PersonId != person.Id)
            throw new InvalidOperationException("La definición de la baja no corresponde a esta Identidad.");
        var current = await ReadAsync(db, person.Id, definition.CapturedAt, ct);
        if (!definition.Organizational.SequenceEqual(current.Organizational)
            || !definition.Additional.SequenceEqual(current.Additional) || !definition.Agile.SequenceEqual(current.Agile))
            throw new ResourceVersionConflictException("Las asignaciones de la Identidad cambiaron después de solicitar la baja. Revise y solicite nuevamente el cambio.");
        var reason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
            ?? throw new InvalidOperationException("La baja no conserva la procedencia del Motivo.");
        var now = DateTimeOffset.UtcNow;
        var organizationalIds = definition.Organizational.Select(x => x.Id).ToArray();
        var additionalIds = definition.Additional.Select(x => x.Id).ToArray();
        var agileIds = definition.Agile.Select(x => x.Id).ToArray();
        var transitions = await ReadTransitionsAsync(db, organizationalIds, additionalIds, agileIds)
            .Where(x => x.Id != taskId).ToArrayAsync(ct);
        if (transitions.Any(x => x.Attempts > 0 || x.Status == ExecutionQueueStatuses.Running))
            throw new InvalidOperationException("Una transición de estas asignaciones ya comenzó o requiere recuperación. Resuelva su ejecución antes de finalizar la Identidad; no se cancelarán efectos externos sin verificar.");
        await AssignmentPlanTaskCancellation.CancelAsync(db, transitions, now, ct,
            "Se canceló la programación de la asignación por el cierre definitivo de su Identidad.");
        var organizational = await db.PersonOrganizationalAssignments.IgnoreQueryFilters()
            .Where(x => organizationalIds.Contains(x.Id)).ToArrayAsync(ct);
        foreach (var row in organizational.Where(x => !x.ValidTo.HasValue || x.ValidTo > now))
        {
            var previous = new { row.ValidFrom, row.ValidTo, row.ClosureReason, row.IsDeleted };
            // Un período futuro se cancela; no inventar un intervalo con fin anterior al inicio.
            if (row.ValidFrom >= now) { row.IsDeleted = true; row.DeletedAt = now; }
            else
            {
                row.ValidTo = now;
                row.ClosureReason = PersonOrganizationalAssignmentClosureReasons.ManualClosure;
            }
            row.UpdatedAt = now;
            await audit.WriteOperationReasonAsync("EmploymentTermination", nameof(PersonOrganizationalAssignment), row.PublicId,
                previous, new { row.ValidFrom, row.ValidTo, row.ClosureReason, row.IsDeleted, ExecutionQueueItemId = taskId },
                reason.Reason, reason.Context, ct, module: "IAM", category: "Identidades",
                message: "Se finalizó el puesto por la baja definitiva de la Identidad.");
        }
        var additional = await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters()
            .Where(x => additionalIds.Contains(x.Id)).ToArrayAsync(ct);
        foreach (var row in additional.Where(x => !x.ValidTo.HasValue || x.ValidTo > now))
        {
            var previous = new { row.ValidFrom, row.ValidTo, row.Status, row.IsDeleted };
            if (row.ValidFrom >= now) { row.IsDeleted = true; row.DeletedAt = now; }
            else row.ValidTo = now;
            row.Status = "Inactive";
            row.UpdatedAt = now;
            await audit.WriteOperationReasonAsync("EmploymentTermination", nameof(PersonAdditionalLaborRoleAssignment), row.PublicId,
                previous, new { row.ValidFrom, row.ValidTo, row.Status, row.IsDeleted, ExecutionQueueItemId = taskId },
                reason.Reason, reason.Context, ct, module: "IAM", category: "Identidades",
                message: "Se finalizó el Rol Laboral adicional por la baja definitiva de la Identidad.");
        }
        var agile = await db.PersonAgileRoleAssignments.IgnoreQueryFilters().Where(x => agileIds.Contains(x.Id)).ToArrayAsync(ct);
        foreach (var row in agile)
        {
            var previous = new { row.StartDate, row.EndDate, row.Status, row.IsDeleted, row.RemovalCompletedAt };
            if (row.StartDate is null || row.StartDate < now) row.EndDate = now;
            row.Status = "Removido";
            row.IsDeleted = true;
            row.DeletedAt = now;
            row.UpdatedAt = now;
            row.RemovalRequestedAt = now;
            row.RemovalCompletedAt = now;
            row.RemovalReason = reason.Reason;
            row.RemovalFailedAt = null;
            row.RemovalFailure = null;
            row.ExecutionQueueItemId = taskId;
            await audit.WriteOperationReasonAsync("EmploymentTermination", nameof(PersonAgileRoleAssignment), row.PublicId,
                previous, new { row.StartDate, row.EndDate, row.Status, row.IsDeleted, row.RemovalCompletedAt, ExecutionQueueItemId = taskId },
                reason.Reason, reason.Context, ct, module: "IAM", category: "Identidades",
                message: "Se retiró la asignación Agile por la baja definitiva de la Identidad; la evidencia de acceso externo continúa en su reconciliación.");
        }
    }

    private static IQueryable<ExecutionQueueItem> ReadTransitionsAsync(SataxisDbContext db, long[] organizationalIds,
        long[] additionalIds, long[] agileIds) => ExecutionQueueDependencyQuery.ReadCommitted(db).AsTracking().IgnoreQueryFilters()
        .Where(x => !x.IsDeleted && x.EntityId.HasValue
            && x.Status != ExecutionQueueStatuses.Completed && x.Status != ExecutionQueueStatuses.Cancelled && x.Status != ExecutionQueueStatuses.Rejected && (
            (x.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && (x.RequestSource == PersonDefinitionContinuation.Source || x.RequestSource == PersonDefinitionContinuation.AgileValidityEditSource
                    || x.RequestSource == "SATAxis.FormalOrganizationLifecycle")
                || x.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement && x.RequestSource == ScheduledLogicalAccountPreparation.Source)
                && (x.EntityType == nameof(PersonOrganizationalAssignment) && organizationalIds.Contains(x.EntityId.Value)
                    || x.EntityType == nameof(PersonAdditionalLaborRoleAssignment) && additionalIds.Contains(x.EntityId.Value)
                    || x.EntityType == nameof(PersonAgileRoleAssignment) && agileIds.Contains(x.EntityId.Value))
            || agileIds.Contains(x.EntityId.Value)
                && (x.RequestSource == "SATAxis.AgileValidity" && x.EntityType.StartsWith("AgileActivation:PersonAgileRoleAssignment:")
                    || x.RequestSource == "SATAxis.AgileExpiration" && x.EntityType.StartsWith("AgileExpiration:PersonAgileRoleAssignment:"))));
}
