using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileExpirationService
{
    internal static string ExtensionStateBlockReason(ExecutionQueueItem task)
        => !task.EntityType.StartsWith("AgileExpiration:", StringComparison.OrdinalIgnoreCase)
            ? "No es una tarea de vencimiento Agile."
            : task.CancelRequested || task.Status is not (ExecutionQueueStatuses.Paused or ExecutionQueueStatuses.Scheduled
                or ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Retry)
                ? "La tarea no admite prórroga en su estado actual." : string.Empty;

    internal async Task<IReadOnlyDictionary<long, string>> ExtensionBlockReasonsAsync(
        IReadOnlyList<ExecutionQueueItem> tasks, CancellationToken ct)
    {
        var result = tasks.ToDictionary(x => x.Id, ExtensionStateBlockReason);
        var eligible = tasks.Where(x => result[x.Id].Length == 0).ToArray();
        if (eligible.Length == 0) return result;
        var sources = await ReadTaskExpirationSourcesAsync(eligible, ct);
        foreach (var task in eligible)
        {
            var sourceType = ReadString(ParseObject(task.PayloadJson), "sourceType");
            var sourceId = task.EntityId ?? 0;
            sources.TryGetValue((sourceType, sourceId), out var source);
            result[task.Id] = sourceType == nameof(PersonAgileRoleAssignment) && source?.RemovalRequested == true
                ? "La asignación Agile tiene una baja solicitada y no admite prórroga de vigencia."
                : source?.At is null || !(sourceType == nameof(PersonAgileRoleAssignment)
                    ? IsActiveAssignmentStatus(source.Status) : IsActiveModelStatus(source.Status))
                    ? "La fuente Agile ya no está activa o no tiene un vencimiento prorrogable."
                    : task.EntityType != $"AgileExpiration:{sourceType}:{source.At.Value.UtcDateTime.Ticks}"
                        ? "El vencimiento cambió desde la creación de esta tarea. Actualice el listado antes de prorrogar."
                        : string.Empty;
        }
        return result;
    }

    private sealed record TaskExpirationSource(string Type, long Id, DateTimeOffset? At, string Status, bool RemovalRequested);

    private async Task<Dictionary<(string, long), TaskExpirationSource>> ReadTaskExpirationSourcesAsync(
        IReadOnlyList<ExecutionQueueItem> tasks, CancellationToken ct)
    {
        var requested = tasks.Where(task => task.EntityId.HasValue)
            .ToLookup(task => ReadString(ParseObject(task.PayloadJson), "sourceType"), task => task.EntityId!.Value);
        var tribes = requested[nameof(AgileTribe)].Distinct().ToArray();
        var squads = requested[nameof(AgileSquad)].Distinct().ToArray();
        var roles = requested[nameof(AgileRole)].Distinct().ToArray();
        var configurations = requested[nameof(AgileStructureRoleConfiguration)].Distinct().ToArray();
        var assignments = requested[nameof(PersonAgileRoleAssignment)].Distinct().ToArray();
        // La capacidad de una página no necesita descubrir todas las vigencias,
        // sus nombres ni los límites de preparación de Cuentas del planificador.
        var sources = new List<TaskExpirationSource>();
        if (tribes.Length > 0) sources.AddRange(await _db.AgileTribes.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted && tribes.Contains(x.Id))
            .Select(x => new TaskExpirationSource(nameof(AgileTribe), x.Id, x.EndDate, x.Status, false)).ToArrayAsync(ct));
        if (squads.Length > 0) sources.AddRange(await _db.AgileSquads.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted && squads.Contains(x.Id))
            .Select(x => new TaskExpirationSource(nameof(AgileSquad), x.Id, x.EndDate, x.Status, false)).ToArrayAsync(ct));
        if (roles.Length > 0) sources.AddRange(await _db.AgileRoles.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted && roles.Contains(x.Id))
            .Select(x => new TaskExpirationSource(nameof(AgileRole), x.Id, x.ValidTo, x.Status, false)).ToArrayAsync(ct));
        if (configurations.Length > 0) sources.AddRange(await _db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted && configurations.Contains(x.Id))
            .Select(x => new TaskExpirationSource(nameof(AgileStructureRoleConfiguration), x.Id, x.ValidTo, x.Status, false)).ToArrayAsync(ct));
        if (assignments.Length > 0) sources.AddRange(await _db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted && assignments.Contains(x.Id))
            .Select(x => new TaskExpirationSource(nameof(PersonAgileRoleAssignment), x.Id, x.EndDate, x.Status, x.RemovalRequestedAt != null)).ToArrayAsync(ct));
        return sources.ToDictionary(source => (source.Type, source.Id));
    }

    internal static string AcknowledgementBlockReason(ExecutionQueueItem task)
        => !task.EntityType.StartsWith("AgileExpiration:", StringComparison.OrdinalIgnoreCase)
            ? "No es una tarea de vencimiento Agile."
            : task.Status != ExecutionQueueStatuses.Completed ? "Sólo se puede confirmar un vencimiento completado."
            : !ReadBoolean(ParseObject(task.PayloadJson), "requiresAcknowledgement") ? "El vencimiento no requiere confirmación."
            : ReadBoolean(ParseObject(task.ResultJson), "acknowledged") ? "El vencimiento ya fue confirmado."
            : string.Empty;
}
