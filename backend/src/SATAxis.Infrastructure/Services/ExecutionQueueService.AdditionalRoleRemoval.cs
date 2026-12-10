using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private Task<ExecutionQueueItemDto> EnqueueAdditionalRoleRemovalAsync(EnqueueExecutionRequest request, CancellationToken ct)
        => SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            using var json = JsonDocument.Parse(request.PayloadJson);
            var payload = json.RootElement;
            if (payload.TryGetProperty("execute", out var execute) && !execute.GetBoolean()
                || payload.TryGetProperty("dryRun", out var dryRun) && dryRun.GetBoolean())
                return await EnqueueCoreAsync(request, token);
            AdditionalLaborRoleRemovalQueueIntent? intent;
            try { intent = JsonSerializer.Deserialize<AdditionalLaborRoleRemovalQueueIntent>(request.PayloadJson, PersonDefinitionModelCommand.Json); }
            catch (JsonException error) { throw new InvalidOperationException("La baja requiere la Identidad y su asignación resueltas por el servidor.", error); }
            if (intent is null || intent.PersonId <= 0 || intent.AssignmentId <= 0 || _currentSysUser is null || _audit is null)
                throw new InvalidOperationException("La baja requiere la Identidad, su asignación, el solicitante y auditoría.");
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
            var assignment = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == intent.AssignmentId && x.PersonId == intent.PersonId, token)
                ?? throw new InvalidOperationException("La asignación no pertenece a la Identidad indicada o ya no está disponible.");
            var reason = payload.TryGetProperty("reason", out var reasonValue) ? reasonValue.GetString() ?? "Baja desde cola" : "Baja desde cola";
            var prepared = await AdditionalLaborRoleRemovalRegistration.PrepareAsync(_db,
                new AccessChangeTaskApplicationService(_db, _currentSysUser, audit: _audit), assignment, reason, token,
                request.Resources?.Select(x => new AccessChangeExecutionResource(x.ResourceKey, x.SafeDescription)).ToArray(), request.AvailableAt);
            if ((int)prepared.Status >= 400 || prepared.Value is not AccessChangeTaskDto task)
                throw new InvalidOperationException("No se pudo registrar la baja gobernada; la asignación se conservó.");
            return ToDto(await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .SingleAsync(x => x.PublicId == task.Id, token));
        }, ct, IsolationLevel.Serializable);
}
