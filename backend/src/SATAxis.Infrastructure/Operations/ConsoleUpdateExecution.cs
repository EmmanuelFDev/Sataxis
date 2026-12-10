using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Transacción y traducción de errores compartidas, sin contratos de negocio compartidos.</summary>
internal static class ConsoleUpdateExecution
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<UseCaseResponse> ExecuteAsync(SataxisDbContext db, Func<CancellationToken, Task<UseCaseResponse>> operation, CancellationToken token)
    {
        try { return await SataxisEfTransaction.ExecuteAsync(db, operation, token, IsolationLevel.Serializable); }
        catch (ResourceVersionConflictException error) { return UseCaseResponse.Conflict(error.Message); }
        catch (DbUpdateConcurrencyException) { return UseCaseResponse.Conflict("El registro cambió. Recargue los datos antes de guardar."); }
        catch (ValidationException) { return UseCaseResponse.BadRequest("La edición contiene valores no válidos o una versión ausente."); }
        catch (JsonException) { return UseCaseResponse.BadRequest("La edición contiene propiedades o valores no admitidos."); }
    }

    public static void Validate(PutRequest request, byte[] current)
    {
        Validator.ValidateObject(request, new ValidationContext(request), true);
        UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), current);
    }

    // La consulta de una entidad puede devolver una instancia ya seguida y desactualizada.
    // Comprobarla dentro de la transacción antes de proyectar el PATCH o aceptar un no-op;
    // no recargarla silenciosamente ni aplicar la edición sobre otra versión.
    public static async Task RequireCurrentVersionAsync(EntityEntry entry, CancellationToken token)
    {
        var persisted = await entry.GetDatabaseValuesAsync(token);
        var trackedVersion = entry.CurrentValues.GetValue<byte[]>(nameof(PutRequest.RowVersion));
        var persistedVersion = persisted?.GetValue<byte[]>(nameof(PutRequest.RowVersion));
        if (persistedVersion is null || !trackedVersion.AsSpan().SequenceEqual(persistedVersion))
            throw new ResourceVersionConflictException("El registro cambió. Recargue los datos antes de guardar.");
    }

    public static Task<bool> HasPendingDeletionAsync(SataxisDbContext db, string entityType, long id, CancellationToken token)
        => ExecutionQueueDependencyQuery.ReadCommitted(db).AnyAsync(value => !value.IsDeleted && value.EntityType == entityType
            && value.EntityId == id && value.OperationType == ExecutionOperationTypes.Delete
            && (value.Status == ExecutionQueueStatuses.Paused || value.Status == ExecutionQueueStatuses.Scheduled
                || value.Status == ExecutionQueueStatuses.Queued || value.Status == ExecutionQueueStatuses.Retry
                || value.Status == ExecutionQueueStatuses.Running), token);
}
