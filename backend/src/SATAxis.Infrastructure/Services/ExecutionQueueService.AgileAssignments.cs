using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private Task<ExecutionQueueItemDto> EnqueueAgileAssignmentAsync(EnqueueExecutionRequest request, CancellationToken ct) =>
        SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            using var document = JsonDocument.Parse(request.PayloadJson);
            var payload = document.RootElement;
            if (payload.TryGetProperty("execute", out var execute) && !execute.GetBoolean()
                || payload.TryGetProperty("dryRun", out var dryRun) && dryRun.GetBoolean())
                return await EnqueueCoreAsync(request, token);
            var intent = JsonSerializer.Deserialize<AgileAssignmentQueueIntent>(request.PayloadJson, PersonDefinitionModelCommand.Json);
            if (intent is null || intent.EntityId <= 0 || _currentSysUser is null || _audit is null
                || request.InternalEntityId.HasValue && request.InternalEntityId != intent.EntityId)
                throw new InvalidOperationException("La operación Agile necesita una asignación resuelta por el servidor, solicitante y auditoría.");
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
            var assignment = await _db.PersonAgileRoleAssignments.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == intent.EntityId && !x.IsDeleted, token)
                ?? throw new InvalidOperationException("No se encontró la asignación Agile.");
            var task = await AgileAssignmentLifecycleRegistration.PrepareAsync(_db,
                new AccessChangeTaskApplicationService(_db, _currentSysUser, audit: _audit), assignment,
                request.JobType == ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval, intent.Reason, token,
                request.Resources?.Select(x => new AccessChangeExecutionResource(x.ResourceKey, x.SafeDescription)).ToArray(), request.AvailableAt);
            return ToDto(await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .SingleAsync(x => x.PublicId == task.Id, token));
        }, ct, IsolationLevel.Serializable);
}
