using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations.ModelDefinitions;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class GovernancePolicyModelService
{
    public Task<UseCaseResponse> CreateAccessAsync(SaveAccessGovernancePolicyRequest input, CancellationToken ct = default)
        => SubmitAccessAsync(null, input, null, ct);
    public Task<UseCaseResponse> UpdateAccessAsync(Guid id, PutAccessGovernancePolicyRequest input, CancellationToken ct = default)
        => SubmitAccessAsync(id, null, _ => input, ct);
    public Task<UseCaseResponse> PatchAccessAsync(Guid id, JsonElement payload, CancellationToken ct = default)
        => SubmitAccessAsync(id, null, current => PartialUpdateContract<PutAccessGovernancePolicyRequest>.Apply(current,
            PartialUpdateContract<PutAccessGovernancePolicyRequest>.Read(payload, Json), Json), ct);

    private async Task<AccessGovernancePolicy> ResolveAccessAsync(SaveAccessGovernancePolicyRequest input, long? id, CancellationToken ct)
    {
        Validator.ValidateObject(input, new ValidationContext(input), true);
        var resolved = await boundary.ResolveAsync(input, ct);
        if (resolved.Status != OperationStatus.Success)
            throw new ValidationException(resolved.Error ?? "El ámbito contiene una referencia inexistente.");
        var desired = resolved.Value!;
        try { await accessDefinitions.NormalizeDefinitionAsync(desired, id, ct); }
        catch (InvalidOperationException error) { throw new ValidationException(error.Message); }
        return desired;
    }

    private static IReadOnlyList<string> AccessOperations(UpdateIntent intent, string status)
        => intent.ChangedProperties.Any(property => !property.Equals("status", StringComparison.OrdinalIgnoreCase)
            && !property.Equals("confirmGlobalScope", StringComparison.OrdinalIgnoreCase))
            ? [ExecutionOperationTypes.UpdateAttributes] : DefinitionOperations(intent, status);

    internal Task<UseCaseResponse> SaveLocalAccessAsync(Guid? id, SaveAccessGovernancePolicyRequest? input,
        PutAccessGovernancePolicyRequest? update, Guid key, CancellationToken ct)
        => SubmitAccessAsync(id, input, _ => update!, ct, key);

    private async Task<UseCaseResponse> SubmitAccessAsync(Guid? id, SaveAccessGovernancePolicyRequest? input,
        Func<PutAccessGovernancePolicyRequest, PutAccessGovernancePolicyRequest>? read, CancellationToken ct, Guid? explicitKey = null)
    {
        var key = explicitKey ?? LocalModelChangeCatalog.SubmissionKey(tasks);
        var result = await SaveAccessAsync(id, input, read, ct, key);
        if (result.Value is not AccessGovernancePolicyResponse { GovernedTask.ApplicationStatus: ModelChangeRequestStatuses.Accepted } dto)
            return result;
        var task = await GovernedCatalogCommand.ApplyAcceptedAsync(db, tasks, dto.GovernedTask, ApplyLocalPolicyAsync, ct);
        var entity = await db.AccessGovernancePolicies.AsNoTracking().SingleAsync(x => x.PublicId == dto.Id, ct);
        return UseCaseResponse.Ok((await boundary.ToResponseAsync(entity, ct)) with
        { GovernedTask = task, CreationPending = dto.CreationPending && task.ApplicationStatus != ModelChangeRequestStatuses.Applied });
    }

    private async Task<UseCaseResponse> SaveAccessAsync(Guid? id, SaveAccessGovernancePolicyRequest? input,
        Func<PutAccessGovernancePolicyRequest, PutAccessGovernancePolicyRequest>? read, CancellationToken ct, Guid? key = null)
    {
        var dispatch = new List<Guid>();
        var response = await ExecuteAsync(async token =>
        {
            dispatch.Clear();
            var entity = id.HasValue ? await db.AccessGovernancePolicies.SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, token) : null;
            if (id.HasValue && entity is null) return UseCaseResponse.NotFound();
            if (entity is not null)
            {
                await ConsoleUpdateExecution.RequireCurrentVersionAsync(db.Entry(entity), token);
                if (await GovernedCatalogCommand.PendingAsync(db, nameof(AccessGovernancePolicy), entity.Id, token))
                    return UseCaseResponse.Conflict("La política tiene otro cambio pendiente.");
            }
            var creation = entity is null || await GovernancePolicyCreationState.IsPendingAsync(db, nameof(AccessGovernancePolicy), entity.Id, token);
            var current = entity is null ? null : PutAccessGovernancePolicyRequest.From(await boundary.ToResponseAsync(entity, token));
            if (creation && current is not null) current.Status = "Inactive";
            var before = creation ? null : current;
            var request = entity is null ? null : read!(current!);
            if (request is not null) ConsoleUpdateExecution.Validate(request, entity!.RowVersion);
            var desired = await ResolveAccessAsync(input ?? request!.ToSave(), entity?.Id, token);
            if (creation) desired.Status = "Inactive";
            var after = PutAccessGovernancePolicyRequest.From(await boundary.ToResponseAsync(desired, token));
            var intent = creation ? null : PartialUpdateContract<PutAccessGovernancePolicyRequest>.Describe(before!, after, Json, request!.RequestedProperties);
            var configurationChanged = !creation && AccessOperations(intent!, after.Status).Contains(ExecutionOperationTypes.UpdateAttributes);
            var onlyApprovals = configurationChanged && ApprovalPolicyFlowValidation.OnlyApprovalChanges(intent!.ChangedProperties);
            if (configurationChanged)
            {
                if (before!.Status != after.Status)
                    throw new ValidationException("El estado y la configuración deben modificarse en solicitudes separadas.");
                if (!onlyApprovals)
                {
                    if (before.Status == "Active") await pendingTasks.RequireNoReservedTasksAsync(entity!.PublicId, token);
                    desired.Status = after.Status = "Inactive";
                }
            }
            IReadOnlyList<string> operations = creation ? [ExecutionOperationTypes.Create] : AccessOperations(intent!, after.Status);
            if (operations.Count == 0) return UseCaseResponse.Ok(await boundary.ToResponseAsync(entity!, token));
            var projected = key.HasValue && (creation || configurationChanged && before!.Status == after.Status);
            var dependencies = projected ? await AccessDependenciesAsync(desired, request?.ConfirmGlobalScope ?? false, token, true) : null;
            await ModelChangeAdmissionGuard.RequireDefinitionAsync(db, nameof(AccessGovernancePolicy), entity?.Id ?? 0,
                before, after, token, intent, dependencies);
            if (!creation)
                await ApprovalContinuityPersistence.RequirePolicyStructureAsync(db, entity!.PublicId, true,
                    desired.Status is "Active" or "Activo", entity.Flows, desired.Flows, token);
            if (after.Status == "Active" && !onlyApprovals) await ValidateAccessActivationAsync(desired, request!.ConfirmGlobalScope, token);
            var reason = await CaptureReasonAsync(nameof(AccessGovernancePolicy), operations, input?.OperationReason ?? request?.OperationReason, token);
            // El cambio de vigencia, incluso la desactivación implícita, puede renovar y despachar tareas de acceso.
            var local = creation || configurationChanged && before!.Status == after.Status;
            if (key.HasValue || creation && entity is not null || await GovernedCatalogCommand.NeedsGovernanceAsync(db, nameof(AccessGovernancePolicy), operations, token))
            {
                if (entity is null)
                {
                    entity = desired; entity.Status = "Inactive";
                    db.AccessGovernancePolicies.Add(entity); await db.SaveChangesAsync(token);
                }
                dependencies ??= await AccessDependenciesAsync(desired, request?.ConfirmGlobalScope ?? false, token);
                var task = await GovernedCatalogCommand.PrepareAsync(db, tasks, audit, entity,
                    before is null ? null : AccessGovernancePolicyDefinition.From(before), AccessGovernancePolicyDefinition.From(after),
                    intent, operations, dependencies, "Guardar política de acceso", reason.Text, token, local ? key : null);
                return UseCaseResponse.Ok((await boundary.ToResponseAsync(entity, token)) with { GovernedTask = task, CreationPending = creation });
            }
            var newRow = entity is null;
            var noticeBefore = creation ? null : await CatalogResponsibilityNotice.ReadAsync(db, entity!, token);
            entity ??= desired;
            ApplyAccess(entity, desired);
            if (newRow) db.AccessGovernancePolicies.Add(entity);
            await db.SaveChangesAsync(token);
            await audit.WriteCapturedChangeAsync(creation ? "Create" : operations[0], nameof(AccessGovernancePolicy), entity.PublicId,
                before is null ? null : AccessGovernancePolicyDefinition.From(before),
                AccessGovernancePolicyDefinition.From(after), context: new { UpdateIntent = intent,
                    BaseRowVersion = request is null ? null : Convert.ToBase64String(request.RowVersion) },
                justification: reason.Text ?? "", required: reason.Required, cancellationToken: token);
            if (!creation && before!.Status != after.Status)
                dispatch.AddRange(await pendingTasks.RefreshAsync(entity.PublicId, after.Status == "Active", token));
            await FormalCatalogNotice.CaptureAsync(db, entity, operations, [], token,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(db, noticeBefore,
                    await CatalogResponsibilityNotice.ReadAsync(db, entity, token), token), beforeValues: before, afterValues: after);
            return UseCaseResponse.Ok(await boundary.ToResponseAsync(entity, token));
        }, ct);
        if (response.Status == UseCaseHttpStatus.Ok) await pendingTasks.DispatchAsync(dispatch, ct);
        return response;
    }

    private async Task ValidateAccessActivationAsync(AccessGovernancePolicy desired, bool confirmed, CancellationToken ct)
    {
        if (AccessGovernancePolicyScope.IsGlobal(desired) && !confirmed)
            throw new ValidationException("Debe confirmar explícitamente la activación de una política con alcance global.");
        foreach (var flow in desired.Flows)
            await ApprovalPolicyFlowValidation.RequireFixedCapacityAsync(db, "Access", flow.Levels, ct);
    }

    private static void ApplyAccess(AccessGovernancePolicy entity, AccessGovernancePolicy desired)
    {
        entity.Code = desired.Code; entity.Name = desired.Name; entity.RequiredApprovalCount = desired.RequiredApprovalCount;
        entity.Flows = desired.Flows.ToList(); entity.RequiresEvidence = desired.RequiresEvidence;
        entity.AppliesToGrant = desired.AppliesToGrant; entity.AppliesToRevoke = desired.AppliesToRevoke;
        entity.MinimumCriticality = desired.MinimumCriticality; entity.TechnicalPlatformId = desired.TechnicalPlatformId;
        entity.BusinessApplicationId = desired.BusinessApplicationId; entity.ConnectorId = desired.ConnectorId;
        entity.ConnectorType = desired.ConnectorType; entity.TechnicalAction = desired.TechnicalAction;
        entity.TechnicalRoleId = desired.TechnicalRoleId; entity.TechnicalPermissionId = desired.TechnicalPermissionId;
        entity.Status = desired.Status;
    }

    private async Task<string> AccessDependenciesAsync(AccessGovernancePolicy value, bool confirmGlobalScope, CancellationToken ct, bool projected = false,
        AccessPolicyDependencies? approved = null)
    {
        async Task<string?> Version<T>(long? id, string? expected) where T : SATAxis.Domain.Common.PublicEntity
        {
            if (!id.HasValue) return null;
            var row = await db.Set<T>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct)
                ?? throw new ValidationException("El ámbito contiene una referencia inexistente.");
            return projected ? ModelFieldDelta.ReferenceVersion(db, row,
                legacy: expected?.StartsWith("reference-v1:", StringComparison.Ordinal) == true) : Convert.ToBase64String(row.RowVersion);
        }
        return JsonSerializer.Serialize(new AccessPolicyDependencies(confirmGlobalScope, await Version<TechnicalPlatform>(value.TechnicalPlatformId, approved?.Platform),
            await Version<BusinessApplication>(value.BusinessApplicationId, approved?.Application), await Version<Connector>(value.ConnectorId, approved?.Connector),
            await Version<TechnicalRole>(value.TechnicalRoleId, approved?.Role), await Version<TechnicalPermission>(value.TechnicalPermissionId, approved?.Permission), projected), Json);
    }

    private sealed record AccessPolicyDependencies(bool ConfirmGlobalScope, string? Platform, string? Application,
        string? Connector, string? Role, string? Permission,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        bool ReferenceProfile = false);
}
