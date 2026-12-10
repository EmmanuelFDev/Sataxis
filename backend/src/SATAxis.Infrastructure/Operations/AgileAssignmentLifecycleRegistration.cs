using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class AgileAssignmentLifecycleRegistration
{
    internal static object Snapshot(PersonAgileRoleAssignment row, string? status = null) => new
    {
        row.Id, row.PersonId, row.StructureType, row.TribeId, row.SquadId, row.ChapterId, row.GuildId,
        row.AgileRoleId, row.AssignmentMode,
        ValidFrom = row.StartDate?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        ValidTo = row.EndDate?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        Status = status ?? row.Status,
        IsDeleted = status == "Removido" || row.IsDeleted
    };

    internal static async Task<AccessChangeTaskDto> PrepareAsync(SataxisDbContext db,
        IAccessChangeTaskApplicationService tasks, PersonAgileRoleAssignment row, bool removal,
        string? reason, CancellationToken ct, IReadOnlyList<AccessChangeExecutionResource>? resources = null,
        DateTimeOffset? availableAt = null)
    {
        await PersonFunctionPolicyPersistence.AcquirePersonAsync(db, row.PersonId, ct);
        await PersonDefinitionModelCommand.RequireNoPendingAsync(db, row.PersonId, ct);
        var job = removal ? ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval : ExecutionQueueTypes.PersonAgileRoleAssignmentApplication;
        var existing = row.ExecutionQueueItemId is { } id
            ? await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct) : null;
        if (existing is not null && existing.Status is not (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Cancelled))
        {
            if (existing.EntityType != nameof(PersonAgileRoleAssignment) || existing.EntityId != row.Id || existing.JobType != job)
                throw new InvalidOperationException("La asignación Agile ya tiene otra operación pendiente; conserve y resuelva su solicitud original.");
            return await tasks.GetByIdAsync(existing.PublicId, ct)
                ?? throw new InvalidOperationException("No se encontró la solicitud de la asignación Agile.");
        }
        if (row.IsDeleted || row.Status is "Removido" or "Removed" or "Cancelado" or "Cancelled")
            throw new InvalidOperationException("La asignación Agile fue retirada o cancelada; no puede volver a aplicarse desde Impacto.");
        var response = await tasks.PrepareEntityAsync(new(nameof(PersonAgileRoleAssignment), row.Id, job,
            removal ? ExecutionOperationTypes.RemoveRelation : ExecutionOperationTypes.AssignRelation,
            removal ? "Retirar asignación Agile" : "Aplicar asignación Agile", reason,
            JsonSerializer.Serialize(Snapshot(row)), JsonSerializer.Serialize(Snapshot(row, removal ? "Removido" : "Activo")),
            [row.PersonId], Resources: resources, BaseRowVersion: Convert.ToBase64String(row.RowVersion), AvailableAt: availableAt), ct);
        if ((int)response.Status >= 400 || response.Value is not AccessChangeTaskDto task)
            throw new InvalidOperationException("No se pudo registrar la solicitud Agile; la asignación se conservó.");
        row.ExecutionQueueItemId = task.InternalId;
        await db.SaveChangesAsync(ct);
        await GovernedCommandApplicationCheckpoint.CaptureAsync<PersonAgileRoleAssignment>(db, task.InternalId, row.Id, ct);
        return task;
    }
}
