using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class SysSecurityCatalogService
{
    internal async Task<OperationResult<SysGroupResponse>> SaveLocalGroupAsync(Guid? id, SaveSysGroupRequest input,
        PutSysGroupRequest? request, Guid key, CancellationToken ct, bool validatePut = true)
    {
        var result = await SaveGroupModelAsync(id, input, request, ct, validatePut, localSubmissionKey: key);
        if (result.Value?.GovernedTask is not { ApplicationStatus: ModelChangeRequestStatuses.Accepted } receipt)
            return result;
        var updated = await ApplyAcceptedSecurityAsync(receipt.Id, ct);
        var group = await GetGroupAsync(result.Value.Id, ct) ?? throw new InvalidOperationException("No se encontró el Grupo de la solicitud.");
        return OperationResult<SysGroupResponse>.Success(group with { GovernedTask = updated });
    }

    internal async Task<OperationResult<SysRoleResponse>> SaveLocalRoleAsync(Guid? id, SaveSysRoleRequest input,
        PutSysRoleRequest? request, Guid key, CancellationToken ct)
    {
        var result = await SaveRoleModelAsync(id, input, request, ct, localSubmissionKey: key);
        if (result.Value?.GovernedTask is not { ApplicationStatus: ModelChangeRequestStatuses.Accepted } receipt)
            return result;
        var updated = await ApplyAcceptedSecurityAsync(receipt.Id, ct);
        var role = await GetRoleAsync(result.Value.Id, ct) ?? throw new InvalidOperationException("No se encontró el Rol de la solicitud.");
        return OperationResult<SysRoleResponse>.Success(role with { GovernedTask = updated });
    }

    private async Task<AccessChangeTaskDto> ApplyAcceptedSecurityAsync(Guid publicId, CancellationToken ct)
    {
        var request = await SecurityDb.ModelChangeRequests.AsNoTracking().SingleAsync(x => x.PublicId == publicId, ct);
        var service = (AccessChangeTaskApplicationService)_tasks!;
        var result = await service.ApplyAtSaveAsync(request, ApplyDefinitionAsync, ct);
        return await service.LocalDetailAsync(result, ct);
    }

    internal Task<ModelChangeRequest> ApplyLocalSecurityAsync(Guid id, byte[] expectedVersion, long actorId,
        bool retry, CancellationToken ct)
        => LocalModelChangeApplication.ApplyAsync(SecurityDb, id, expectedVersion, actorId, retry, ApplyDefinitionAsync, ct);

    internal async Task<string> ApplyDefinitionAsync(ModelChangeRequest request, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(request.PayloadJson);
        var payload = document.RootElement;
        if (payload.GetProperty("operationVariant").GetString() != "SecurityDefinition"
            || payload.GetProperty("jobType").GetString() != ExecutionQueueTypes.OperationalCatalogLifecycle
            || !SecuritySaveOperations.Contains(request.OperationType))
            throw new InvalidOperationException("La solicitud no corresponde a una definición de seguridad.");
        var definition = ModelDefinitionApplication.FromRequest(request);
        return request.EntityType switch
        {
            nameof(SysGroup) => await ApplyGroupDefinitionAsync(definition, payload, ct),
            nameof(SysRole) => await ApplyRoleDefinitionAsync(definition, payload, ct),
            _ => throw new InvalidOperationException("La operación no corresponde a un Grupo o Rol del Sistema.")
        };
    }
}
