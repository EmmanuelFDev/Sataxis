using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileEnterpriseService
{
    public async Task ValidatePersonAgileRoleAssignmentAvailabilityAsync(
        SavePersonAgileRoleAssignmentRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        request = NormalizePersonAgileAssignmentMode(request);
        var type = AgileStructureKinds.Normalize(request.StructureType);
        await RequireAssignmentCreationAsync(type, request, ct);
        request = await ResolvePersonAgileRoleAssignmentRequestAsync(type, request, ct);
        if (request.InternalPersonId <= 0 || request.InternalStructureId <= 0 || request.InternalAgileRoleId <= 0)
            throw new InvalidOperationException("Identidad, estructura y Rol Agile son obligatorios.");
        var start = request.ValidFrom ?? DateTimeOffset.UtcNow;
        var end = request.ValidTo?.ToUniversalTime();
        ValidateDates(start, end);
        await SataxisEfTransaction.ExecuteReadOnlyAsync(_db, async token =>
        {
            await EnsurePersonAgileAssignmentAvailabilityAsync(request.InternalPersonId, type,
                request.InternalStructureId, request.InternalAgileRoleId, start, end, token);
            return true;
        }, ct);
    }

    private static SavePersonAgileRoleAssignmentRequest NormalizePersonAgileAssignmentMode(SavePersonAgileRoleAssignmentRequest request)
    {
        var mode = string.IsNullOrWhiteSpace(request.AssignmentMode) ? "Permanente" : request.AssignmentMode.Trim();
        var allowed = new[] { "Permanente", "Temporal", "Suplencia", "Excepción" };
        var canonical = allowed.FirstOrDefault(value => value.Equals(mode, StringComparison.OrdinalIgnoreCase));
        if (canonical is null) throw new InvalidOperationException("La modalidad debe ser Permanente, Temporal, Suplencia o Excepción.");
        return request with { AssignmentMode = canonical, ValidTo = canonical == "Permanente" ? null : request.ValidTo };
    }

    private async Task EnsurePersonAgileAssignmentAvailabilityAsync(long personId, string type,
        long structureId, long roleId, DateTimeOffset start, DateTimeOffset? end, CancellationToken ct)
    {
        var currentAssignments = _db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(item => item.PersonId == personId && !item.IsDeleted
                && item.Status != "Removido" && item.Status != "Removed" && item.Status != "Cancelado" && item.Status != "Cancelled"
                && (!item.EndDate.HasValue || item.EndDate.Value > start)
                && (!end.HasValue || !item.StartDate.HasValue || item.StartDate.Value < end.Value));
        var allowMultiple = await PersonFunctionPolicyPersistence.ReadAllowMultipleAsync(_db, ct);
        if (!allowMultiple) await EnsureNoTribeAndSquadAssignmentConflictAsync(currentAssignments, type, structureId, ct);
        var duplicate = allowMultiple ? currentAssignments.Where(item => item.AgileRoleId == roleId) : currentAssignments;
        duplicate = type switch
        {
            AgileStructureKinds.Tribe => duplicate.Where(item => item.TribeId == structureId),
            AgileStructureKinds.Squad => duplicate.Where(item => item.SquadId == structureId),
            AgileStructureKinds.Chapter => duplicate.Where(item => item.ChapterId == structureId),
            _ => duplicate.Where(item => item.GuildId == structureId)
        };
        if (await duplicate.AnyAsync(ct))
            throw new InvalidOperationException(allowMultiple
                ? "La Identidad ya tiene una asignación de este mismo Rol Agile en la estructura seleccionada con vigencias superpuestas. No se permiten duplicados, aunque estén habilitadas las funciones simultáneas."
                : "La Identidad ya tiene una asignación vigente o pendiente en la estructura seleccionada. Retírela o cancele la tarea antes de asignar otro Rol Agile.");
    }
}
