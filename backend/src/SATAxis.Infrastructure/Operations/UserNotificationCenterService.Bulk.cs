using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class UserNotificationCenterService
{
    public async Task<NotificationBulkResultDto> ApplyBulkAsync(NotificationBulkRequest request, CancellationToken ct)
    {
        if (request.OperationId == Guid.Empty || request.Action is not ("Read" or "Unread" or "Archive" or "Restore"))
            throw new InvalidOperationException("La operación de organización no es válida.");
        var userId = await UserIdAsync(ct);
        var operation = await db.NotificationBulkOperations.SingleOrDefaultAsync(x => x.SysUserId == userId && x.OperationId == request.OperationId, ct);
        if (operation is null)
        {
            if (request.Ids is null && request.Selection is null)
                throw new InvalidOperationException("Debe indicar los avisos o la consulta que se desea organizar.");
            if (request.Ids is not null && request.Selection is not null)
                throw new InvalidOperationException("Debe usar una selección explícita o una consulta, no ambas.");
            if (request.Selection is null && request.ExcludedIds is { Count: > 0 })
                throw new InvalidOperationException("Las exclusiones sólo pueden aplicarse a una selección por consulta.");
            var excludedIds = request.ExcludedIds?.Distinct().ToArray() ?? [];
            if (excludedIds.Any(x => x == Guid.Empty))
                throw new InvalidOperationException("La selección contiene una exclusión no válida.");
            var ids = request.Ids?.Distinct().ToArray();
            if (ids is null)
            {
                var selection = await FilterAsync(await AuthorizedAsync(userId, ct), request.Selection!, userId, ct);
                if (excludedIds.Length > 0) selection = selection.Where(x => !excludedIds.Contains(x.PublicId));
                ids = await selection.Select(x => x.PublicId).ToArrayAsync(ct);
            }
            if (ids.Any(x => x == Guid.Empty)) throw new InvalidOperationException("La selección contiene un identificador no válido.");
            operation = new NotificationBulkOperation
            {
                SysUserId = userId, OperationId = request.OperationId, Action = request.Action,
                SelectedIdsJson = JsonSerializer.Serialize(ids), IsCompleted = ids.Length == 0
            };
            db.NotificationBulkOperations.Add(operation);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                operation = await db.NotificationBulkOperations.SingleOrDefaultAsync(x => x.SysUserId == userId && x.OperationId == request.OperationId, ct);
                if (operation is null) throw;
            }
        }
        if (operation.Action != request.Action) throw new InvalidOperationException("El comprobante pertenece a otra acción.");
        if (operation.CreatedAt < DateTimeOffset.UtcNow.AddDays(-1))
            throw new InvalidOperationException("El comprobante de organización venció. Consulte el estado actual antes de iniciar otra operación.");
        if (operation.IsCompleted) return BulkResult(operation);
        var selected = JsonSerializer.Deserialize<Guid[]>(operation.SelectedIdsJson) ?? [];
        for (var retries = 0; !operation.IsCompleted;)
        {
            var completed = (JsonSerializer.Deserialize<Guid[]>(operation.CompletedIdsJson) ?? []).ToHashSet();
            var batch = selected.Where(id => !completed.Contains(id)).Take(50).ToArray();
            if (batch.Length == 0) break;
            try
            {
                await SataxisEfTransaction.ExecuteAsync(db, async token =>
                {
                    // Revalidar los permisos para cada bloque. El comprobante y los estados
                    // personales se confirman juntos; otra entrega no amplía esta selección.
                    var rows = await (await AuthorizedAsync(userId, token)).Where(x => batch.Contains(x.PublicId)).ToListAsync(token);
                    foreach (var row in rows)
                    {
                        var changed = operation.Action switch
                        {
                            "Read" => SetState(row, true, false),
                            "Unread" => SetState(row, false, false),
                            "Archive" => SetState(row, true, true),
                            "Restore" => SetState(row, false, true),
                            _ => false
                        };
                        if (changed) operation.Modified++;
                    }
                    operation.Omitted += batch.Length - rows.Count;
                    completed.UnionWith(batch);
                    operation.CompletedIdsJson = JsonSerializer.Serialize(completed);
                    operation.IsCompleted = completed.Count == selected.Length;
                    await db.SaveChangesAsync(token);
                    return true;
                }, ct);
                retries = 0;
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                operation = await db.NotificationBulkOperations.SingleAsync(x => x.SysUserId == userId && x.OperationId == request.OperationId, ct);
                if (++retries >= 3) break;
            }
        }
        return BulkResult(operation);
    }

    public async Task<NotificationBulkResultDto?> GetBulkAsync(Guid operationId, CancellationToken ct)
    {
        var userId = await UserIdAsync(ct);
        var operation = await db.NotificationBulkOperations.AsNoTracking().SingleOrDefaultAsync(x => x.SysUserId == userId && x.OperationId == operationId, ct);
        return operation is null ? null : BulkResult(operation);
    }

    private static NotificationBulkResultDto BulkResult(NotificationBulkOperation operation)
    {
        var selected = JsonSerializer.Deserialize<Guid[]>(operation.SelectedIdsJson)?.Length ?? 0;
        var completed = JsonSerializer.Deserialize<Guid[]>(operation.CompletedIdsJson)?.Length ?? 0;
        return new(operation.OperationId, operation.Action, selected, operation.Modified, operation.Omitted,
            Math.Max(0, selected - completed), operation.IsCompleted);
    }
}
