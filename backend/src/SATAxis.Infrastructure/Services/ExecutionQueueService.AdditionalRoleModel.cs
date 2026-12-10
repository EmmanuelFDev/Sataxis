using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    // La cola genérica tampoco puede incorporar una relación efectiva sin consultar su política.
    private Task<ExecutionQueueItemDto> EnqueueAdditionalRoleModelAsync(EnqueueExecutionRequest request, CancellationToken ct)
        => SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            using var json = JsonDocument.Parse(request.PayloadJson);
            var payload = json.RootElement;
            if (payload.TryGetProperty("execute", out var execute) && !execute.GetBoolean()
                || payload.TryGetProperty("dryRun", out var dryRun) && dryRun.GetBoolean())
                return await EnqueueCoreAsync(request, token);
            AdditionalLaborRoleQueueIntent? intent;
            try { intent = JsonSerializer.Deserialize<AdditionalLaborRoleQueueIntent>(request.PayloadJson, PersonDefinitionModelCommand.Json); }
            catch (JsonException error) { throw new InvalidOperationException("El alta de Rol Laboral requiere identificadores internos resueltos por el servidor.", error); }
            var personId = intent?.PersonId ?? 0; var roleId = intent?.LaborRoleId ?? 0;
            if (personId <= 0 || roleId <= 0)
                throw new InvalidOperationException("El alta de Rol Laboral requiere una Identidad y un Rol Laboral resueltos por el servidor.");
            if (_currentSysUser is null || _audit is null)
                throw new InvalidOperationException("El alta de Rol Laboral desde la cola requiere identificar al solicitante y registrar su auditoría.");
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
            var person = await _db.Persons.SingleOrDefaultAsync(x => x.Id == personId, token)
                ?? throw new InvalidOperationException("La Identidad no está disponible para asignar el Rol Laboral.");
            var role = await _db.LaborRoles.OperationallyEffective().SingleOrDefaultAsync(x => x.Id == roleId, token)
                ?? throw new InvalidOperationException("El Rol Laboral no está disponible para la asignación.");
            await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, personId, token);
            var now = DateTimeOffset.UtcNow;
            if (await _db.PersonAdditionalLaborRoleAssignments.AnyAsync(x => x.PersonId == personId && x.LaborRoleId == roleId
                && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                && (!x.ValidFrom.HasValue || x.ValidFrom <= now) && (!x.ValidTo.HasValue || x.ValidTo > now), token))
                throw new InvalidOperationException("El Rol Laboral ya está asignado; no se creó otro trabajo.");
            var reason = payload.TryGetProperty("reason", out var reasonValue) && reasonValue.ValueKind == JsonValueKind.String
                ? reasonValue.GetString() ?? string.Empty : string.Empty;
            var task = await AdditionalLaborRoleModelRegistration.PrepareAsync(_db,
                new AccessChangeTaskApplicationService(_db, _currentSysUser, audit: _audit), _audit, person, role,
                request.AvailableAt ?? now, reason, token,
                request.Resources?.Select(x => new AccessChangeExecutionResource(x.ResourceKey, x.SafeDescription)).ToArray());
            var item = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.PublicId == task.Id, token);
            return ToDto(item);
        }, ct, IsolationLevel.Serializable);
}
