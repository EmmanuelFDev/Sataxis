using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileExpirationService
{
    private Task<UseCaseResponse> RequestExtensionAsync(Guid taskId, ExtendAgileExpirationRequest request, CancellationToken token)
        => ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            var end = request.NewExpirationAt.ToUniversalTime();
            if (end <= DateTimeOffset.UtcNow) return UseCaseResponse.BadRequest("La nueva vigencia debe ser futura.");
            var original = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.PublicId == taskId && !x.IsDeleted, ct);
            if (original is null || !original.EntityType.StartsWith("AgileExpiration:", StringComparison.Ordinal))
                return UseCaseResponse.NotFound("No se encontró la tarea de vencimiento Agile.");
            var stateBlock = ExtensionStateBlockReason(original);
            if (stateBlock.Length > 0) return UseCaseResponse.Conflict(stateBlock);
            var sourceType = ReadString(ParseObject(original.PayloadJson), "sourceType");
            var sourceId = original.EntityId ?? 0;
            var candidate = (await LoadCandidatesAsync(ct)).Expirations.SingleOrDefault(x => x.SourceType == sourceType && x.SourceId == sourceId);
            if (candidate is null || original.EntityType != $"AgileExpiration:{sourceType}:{candidate.ExpirationAt.UtcDateTime.Ticks}")
                return UseCaseResponse.Conflict("El vencimiento cambió o su fuente dejó de estar disponible. Actualice el listado antes de prorrogar.");
            if (_permissions is not null)
                await _permissions.RequireAsync(await ResolveExtensionPermissionsAsync(original, ct), ct);
            if (end <= candidate.ExpirationAt) return UseCaseResponse.BadRequest("La prórroga debe extender la vigencia actual.");
            string? reason;
            OperationReasonMode reasonMode;
            try
            {
                reasonMode = await ResolveExtensionReasonModeAsync(original, ct);
                reason = OperationReasonRules.NormalizeAndValidate(request.Reason, reasonMode);
            }
            catch (ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
            var tasks = _modelTasks ?? throw new InvalidOperationException("El servicio de gobierno es obligatorio para prorrogar una vigencia.");
            var audit = _audit ?? throw new InvalidOperationException("La prórroga requiere auditoría transaccional.");
            var sourcePublicId = await ResolveSourcePublicIdAsync(sourceType, sourceId, ct)
                ?? throw new InvalidOperationException("La fuente de la prórroga no está disponible.");
            var lastId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(x => x.EntityType == sourceType && x.EntityId == sourceId).MaxAsync(x => (long?)x.Id, ct) ?? 0;
            var enterprise = new AgileEnterpriseService(_db, tasks, currentSysUser: _current, permissions: _permissions);
            switch (sourceType)
            {
                case nameof(AgileRole):
                    var role = await _db.AgileRoles.AsNoTracking().SingleAsync(x => x.Id == sourceId, ct);
                    await enterprise.SaveRoleModelAsync(sourcePublicId, new(role.Code, role.Name, role.Description, role.Status,
                        role.ValidFrom, end, reason) { RowVersion = Convert.ToBase64String(role.RowVersion), RequestedProperties = ["validTo"] }, ct);
                    break;
                case nameof(AgileTribe):
                case nameof(AgileSquad):
                    var kind = sourceType == nameof(AgileTribe) ? AgileStructureKinds.Tribe : AgileStructureKinds.Squad;
                    var structure = await enterprise.GetStructureAsync(kind, sourcePublicId, ct)
                        ?? throw new InvalidOperationException("La estructura de la prórroga no está disponible.");
                    var structureRequest = kind == AgileStructureKinds.Tribe
                        ? PutAgileTribeRequest.From(structure).ToSaveRequest() : PutAgileSquadRequest.From(structure).ToSaveRequest();
                    await enterprise.SaveStructureAsync(kind, sourcePublicId, structureRequest with
                        { ValidTo = end, Reason = reason, RequestedProperties = ["validTo"] }, ct);
                    break;
                case nameof(AgileStructureRoleConfiguration):
                    var configuration = (await enterprise.SearchStructureRoleConfigurationsAsync(null, null, null, null, 1, 1,
                        ct, configurationId: sourcePublicId)).Items.Single();
                    await enterprise.UpdateStructureRoleConfigurationAsync(sourcePublicId,
                        PutAgileStructureRoleConfigurationRequest.From(configuration).ToSaveRequest() with
                            { ValidTo = end, Reason = reason }, ct);
                    break;
                case nameof(PersonAgileRoleAssignment):
                    var assignment = await _db.PersonAgileRoleAssignments.AsNoTracking().SingleAsync(x => x.Id == sourceId, ct);
                    var planned = await enterprise.PlanAssignmentAsync(sourcePublicId, AgileAssignmentPlanOperations.ExtendValidity,
                        new(Convert.ToBase64String(assignment.RowVersion), reason, end), ct);
                    if ((int)planned.Status >= 400) return planned;
                    break;
                default: return UseCaseResponse.BadRequest("La fuente no admite prórroga de vigencia.");
            }
            var registered = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(x => !x.IsDeleted && x.EntityType == sourceType && x.EntityId == sourceId && x.Id > lastId)
                .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException("La prórroga no devolvió su propuesta gobernada.");
            var task = await tasks.GetByIdAsync(registered.PublicId, ct)
                ?? throw new InvalidOperationException("No se pudo recuperar la propuesta de prórroga.");
            await audit.WriteCapturedOperationReasonAsync("RequestValidityExtension", sourceType, sourcePublicId,
                new { ExpirationAt = candidate.ExpirationAt }, new { ExpirationAt = end, TaskId = task.Id },
                justification: reason ?? string.Empty, required: reasonMode == OperationReasonMode.Required,
                cancellationToken: ct,
                message: "Se solicitó la prórroga mediante el cambio de atributos de su fuente; se conserva el vencimiento vigente hasta aplicar la propuesta.");
            var receipt = new GovernedUpdateReceipt(registered.Status == ExecutionQueueStatuses.Completed,
                "agileValidity", sourcePublicId, registered.PublicId, task);
            return receipt.Saved ? UseCaseResponse.Ok(receipt) : UseCaseResponse.Accepted(receipt);
        }, token);

    internal async Task<string[]> ResolveExtensionPermissionsAsync(ExecutionQueueItem task, CancellationToken ct)
    {
        var scope = await ResolveExtensionScopeAsync(task, ct);
        var operation = scope.EntityType is nameof(AgileTribe) or nameof(AgileSquad) ? "UpdateValidity" : scope.OperationType;
        return [ResourcePermissionCatalog.Key(scope.EntityType, "Read"), ResourcePermissionCatalog.Key(scope.EntityType, operation)];
    }

    internal async Task<OperationReasonMode> ResolveExtensionReasonModeAsync(ExecutionQueueItem task, CancellationToken ct) =>
        (await OperationReasonPolicyResolver.ResolveAsync(_db, [await ResolveExtensionScopeAsync(task, ct)], false, ct)).EffectiveMode;

    private async Task<ModelChangePolicyScope> ResolveExtensionScopeAsync(ExecutionQueueItem task, CancellationToken ct)
    {
        var sourceType = ReadString(ParseObject(task.PayloadJson), "sourceType");
        var sourceId = task.EntityId ?? 0;
        return sourceType switch
        {
            nameof(AgileTribe) or nameof(AgileSquad) or nameof(AgileRole)
                => new ModelChangePolicyScope(sourceType, ExecutionOperationTypes.UpdateAttributes),
            nameof(AgileStructureRoleConfiguration)
                => new ModelChangePolicyScope(nameof(AgileRole), "UpdateStructureRoleValidity"),
            nameof(PersonAgileRoleAssignment)
                => new ModelChangePolicyScope(nameof(Person), "ExtendAgileAssignmentIn" + AgileStructureKinds.Normalize(
                    await _db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                        .Where(x => x.Id == sourceId && !x.IsDeleted)
                        .Select(x => x.StructureType).SingleAsync(ct))),
            _ => throw new InvalidOperationException("La fuente no admite prórroga de vigencia.")
        };
    }
}
