using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessGovernancePolicyService
{
    public Task<UseCaseResponse> UpdateAsync(Guid id, PutAccessGovernancePolicyRequest request, CancellationToken token = default)
        => UpdateCoreAsync(id, _ => request, token);

    public Task<UseCaseResponse> PatchAsync(Guid id, JsonElement payload, CancellationToken token = default)
        => UpdateCoreAsync(id, current => PartialUpdateContract<PutAccessGovernancePolicyRequest>.Apply(current,
            PartialUpdateContract<PutAccessGovernancePolicyRequest>.Read(payload, ConsoleUpdateExecution.Json), ConsoleUpdateExecution.Json), token);

    private async Task<UseCaseResponse> UpdateCoreAsync(Guid id,
        Func<PutAccessGovernancePolicyRequest, PutAccessGovernancePolicyRequest> read, CancellationToken token)
    {
        var refreshed = new List<Guid>();
        var result = await ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            refreshed.Clear();
            var entity = await _db.AccessGovernancePolicies.SingleOrDefaultAsync(value => value.PublicId == id && !value.IsDeleted, ct);
            if (entity is null) return UseCaseResponse.NotFound();
            if (await ConsoleUpdateExecution.HasPendingDeletionAsync(_db, nameof(AccessGovernancePolicy), entity.Id, ct))
                return UseCaseResponse.Conflict("La política tiene una eliminación pendiente.");
            var boundary = new AccessCatalogPublicBoundaryService(_db);
            var before = PutAccessGovernancePolicyRequest.From(await boundary.ToResponseAsync(entity, ct));
            var request = read(before);
            ConsoleUpdateExecution.Validate(request, entity.RowVersion);
            if (request.RequestedProperties is { } edited && edited.Contains("approvalLevels", StringComparer.OrdinalIgnoreCase)
                && !edited.Contains("flows", StringComparer.OrdinalIgnoreCase))
            {
                if (request.Flows.Count > 1 || request.Flows.Any(flow => ContextualApproverResolver.HasContextualLevels(flow.Levels)))
                    return UseCaseResponse.BadRequest("Para cambiar una política con varios flujos o responsables, envíe sus flujos completos.");
                request.Flows = request.Flows.Select(flow => flow with { Levels = request.ApprovalLevels }).ToList();
                request.RequiredApprovalCount = request.ApprovalLevels.Count;
            }
            var resolved = await boundary.ResolveAsync(request.ToSave(), ct);
            if (resolved.Status != OperationStatus.Success)
                return UseCaseResponse.BadRequest("El ámbito de la política contiene una referencia inexistente.");
            var desired = resolved.Value!;
            try { await NormalizeAndValidateAsync(desired, entity.Id, ct); }
            catch (InvalidOperationException error) { return UseCaseResponse.BadRequest(error.Message); }
            var normalized = PutAccessGovernancePolicyRequest.From(await boundary.ToResponseAsync(desired, ct));
            var intent = PartialUpdateContract<PutAccessGovernancePolicyRequest>.Describe(before, normalized, ConsoleUpdateExecution.Json, request.RequestedProperties);
            var configurationChanged = intent.ChangedProperties.Any(property =>
                !property.Equals("status", StringComparison.OrdinalIgnoreCase)
                && !property.Equals("confirmGlobalScope", StringComparison.OrdinalIgnoreCase));
            var requestedStatusChanged = !string.Equals(before.Status, desired.Status, StringComparison.OrdinalIgnoreCase);
            if (configurationChanged && requestedStatusChanged)
                return UseCaseResponse.BadRequest("El estado y la configuración deben modificarse en solicitudes separadas.");
            if (configurationChanged && !ApprovalPolicyFlowValidation.OnlyApprovalChanges(intent.ChangedProperties))
            {
                if (before.Status is ActiveStatus or "Activo")
                    await RequireNoReservedTasksAsync(entity.PublicId, ct);
                desired.Status = InactiveStatus;
                normalized = PutAccessGovernancePolicyRequest.From(await boundary.ToResponseAsync(desired, ct));
                intent = PartialUpdateContract<PutAccessGovernancePolicyRequest>.Describe(
                    before, normalized, ConsoleUpdateExecution.Json, request.RequestedProperties);
            }
            if (intent.ChangedProperties.Count == 0) return UseCaseResponse.Ok(await boundary.ToResponseAsync(entity, ct));
            var reasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, reasonMode);
            var statusChanged = !string.Equals(before.Status, desired.Status, StringComparison.OrdinalIgnoreCase);
            if (statusChanged && string.Equals(desired.Status, ActiveStatus, StringComparison.OrdinalIgnoreCase))
            {
                foreach (var flow in desired.Flows)
                    await ApprovalPolicyFlowValidation.RequireFixedCapacityAsync(_db, "Access", flow.Levels, ct);
                var preview = await PreviewAsync(desired, entity.Id, ct);
                if (preview.IsGlobalScope && !request.ConfirmGlobalScope)
                    return UseCaseResponse.BadRequest("Debe confirmar explícitamente la activación de una política con alcance global.");
            }
            var operation = configurationChanged ? ExecutionOperationTypes.UpdateAttributes : statusChanged
                ? string.Equals(desired.Status, ActiveStatus, StringComparison.OrdinalIgnoreCase)
                    ? ExecutionOperationTypes.Activate
                    : ExecutionOperationTypes.Deactivate
                : ExecutionOperationTypes.UpdateAttributes;
            await CatalogResourcePermissions.RequireAsync(_permissions, nameof(AccessGovernancePolicy), [operation], ct);
            var audit = _audit ?? throw new InvalidOperationException("La edición de políticas requiere auditoría transaccional.");
            var noticeBefore = await CatalogResponsibilityNotice.ReadAsync(_db, entity, ct);
            entity.Code = desired.Code;
            entity.Name = desired.Name;
            entity.RequiredApprovalCount = desired.RequiredApprovalCount;
            entity.Flows = desired.Flows.ToList();
            entity.RequiresEvidence = desired.RequiresEvidence;
            entity.AppliesToGrant = desired.AppliesToGrant;
            entity.AppliesToRevoke = desired.AppliesToRevoke;
            entity.MinimumCriticality = desired.MinimumCriticality;
            entity.TechnicalPlatformId = desired.TechnicalPlatformId;
            entity.BusinessApplicationId = desired.BusinessApplicationId;
            entity.ConnectorId = desired.ConnectorId;
            entity.ConnectorType = desired.ConnectorType;
            entity.TechnicalAction = desired.TechnicalAction;
            entity.TechnicalRoleId = desired.TechnicalRoleId;
            entity.TechnicalPermissionId = desired.TechnicalPermissionId;
            entity.Status = desired.Status;
            entity.UpdatedAt = DateTimeOffset.UtcNow;
            _db.Entry(entity).Property(value => value.RowVersion).OriginalValue = request.RowVersion;
            await _db.SaveChangesAsync(ct);
            await audit.WriteCapturedOperationReasonAsync(operation, nameof(AccessGovernancePolicy), entity.PublicId, before,
                new { UpdateIntent = intent, BaseRowVersion = Convert.ToBase64String(request.RowVersion), Configuration = normalized, entity.Status },
                justification: reason ?? string.Empty, required: reasonMode == OperationReasonMode.Required,
                cancellationToken: ct, module: "Gobierno de acceso", category: "Configuración",
                message: operation switch
                {
                    ExecutionOperationTypes.Activate => "Se activó la política de gobierno de acceso.",
                    ExecutionOperationTypes.Deactivate => "Se desactivó la política de gobierno de acceso.",
                    _ => entity.Status == ActiveStatus ? "Se actualizó el flujo de aprobación de la política de gobierno de acceso."
                        : "Se actualizó la política de gobierno de acceso y quedó inactiva."
                });
            if (!configurationChanged
                && string.Equals(before.Status, ActiveStatus, StringComparison.OrdinalIgnoreCase)
                && string.Equals(entity.Status, InactiveStatus, StringComparison.OrdinalIgnoreCase))
                refreshed.AddRange(await RefreshPendingTasksAsync(entity.PublicId, ct));
            if (statusChanged && string.Equals(entity.Status, ActiveStatus, StringComparison.OrdinalIgnoreCase))
                refreshed.AddRange(await RefreshPendingTasksAsync(entity.PublicId, ct, forceReauthorization: true));
            await FormalCatalogNotice.CaptureAsync(_db, entity, [operation], [], ct,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, noticeBefore, await CatalogResponsibilityNotice.ReadAsync(_db, entity, ct), ct),
                beforeValues: before, afterValues: normalized);
            return UseCaseResponse.Ok(await boundary.ToResponseAsync(entity, ct));
        }, token);
        if (result.Status == UseCaseHttpStatus.Ok)
            await DispatchRefreshedTasksAsync(refreshed, token);
        return result;
    }
}
