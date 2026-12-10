using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class LocalCatalogDeletion
{
    internal static async Task<UseCaseResponse> PrepareAsync<T>(IAccessChangeTaskApplicationService tasks, T entity,
        Guid? submissionKey, PrepareEntityAccessChangeTaskRequest command, CancellationToken ct) where T : BaseEntity
    {
        if (submissionKey is not Guid key) return await tasks.PrepareEntityAsync(command, ct);
        if (command.OperationType != ExecutionOperationTypes.Delete || entity.IsDeleted)
            throw new ResourceVersionConflictException("La baja ya no corresponde al estado de la entidad.");
        var service = (AccessChangeTaskApplicationService)tasks;
        var request = await service.RegisterLocalAsync(entity, command with
        {
            BaseRowVersion = Convert.ToBase64String(entity.RowVersion)
        }, key, ct);
        return UseCaseResponse.Ok(await service.LocalDetailAsync(request, ct));
    }

    internal static void Require<T, TSnapshot>(ModelChangeRequest? request, T entity, TSnapshot before,
        TSnapshot after) where T : BaseEntity
    {
        if (request is null) return;
        if (request.EntityType != typeof(T).Name || request.EntityId != entity.Id || entity.IsDeleted
            || request.OperationType != ExecutionOperationTypes.Delete)
            throw new ResourceVersionConflictException("La entidad ya no coincide con la baja solicitada.");
        var evidence = ModelDefinitionApplication.FromRequest(request);
        evidence.RequireVersion(entity.RowVersion);
        using var payload = JsonDocument.Parse(request.PayloadJson);
        evidence.RequireOperations(payload.RootElement, [ExecutionOperationTypes.Delete]);
        GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(before), evidence.BeforeJson);
        GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(after), evidence.AfterJson);
    }

    internal static async Task<string> ConfirmAsync<T>(SataxisDbContext db, ModelChangeRequest request,
        Func<Task<UseCaseResponse>> apply, CancellationToken ct) where T : BaseEntity
    {
        var current = await db.Set<T>().IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(x => x.Id == request.EntityId, ct);
        if (current.IsDeleted) throw new ResourceVersionConflictException("El registro ya está eliminado.");
        ModelDefinitionApplication.FromRequest(request).RequireVersion(current.RowVersion);
        var result = await apply();
        if (result.Status != UseCaseHttpStatus.Ok || !await db.Set<T>().IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(x => x.Id == request.EntityId && x.IsDeleted, ct))
            throw new ResourceVersionConflictException("La baja no se completó. Revise los datos y las dependencias.");
        return request.Snapshot.AfterJson;
    }
}
