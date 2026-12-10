using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure.Services;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessChangeTaskApplicationService
{
    // Los consumidores internos anteriores pueden no inyectar auditoría. La administración
    // siempre usa un escritor real sobre el mismo contexto y la misma transacción.
    private IAuditWriter PolicyAdministrationAudit() => _audit
        ?? new AuditWriter(_db, _currentSysUser, NullLogger<AuditWriter>.Instance);

    public Task<UseCaseResponse> UpdateActionGovernancePolicyAsync(Guid policyId, PutActionGovernancePolicyRequest request, CancellationToken cancellationToken = default)
        => UpdatePolicyCoreAsync(policyId, _ => request, cancellationToken);

    public Task<UseCaseResponse> PatchActionGovernancePolicyAsync(Guid policyId, JsonElement payload, CancellationToken cancellationToken = default)
        => UpdatePolicyCoreAsync(policyId, current => PartialUpdateContract<PutActionGovernancePolicyRequest>.Apply(current,
            PartialUpdateContract<PutActionGovernancePolicyRequest>.Read(payload, ConsoleUpdateExecution.Json), ConsoleUpdateExecution.Json), cancellationToken);

    private Task<UseCaseResponse> UpdatePolicyCoreAsync(Guid id, Func<PutActionGovernancePolicyRequest, PutActionGovernancePolicyRequest> read, CancellationToken token)
        => ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            var entity = await Current<ActionGovernancePolicy>().SingleOrDefaultAsync(value => value.PublicId == id, ct);
            if (entity is null) return UseCaseResponse.NotFound();
            if (await ConsoleUpdateExecution.HasPendingDeletionAsync(_db, nameof(ActionGovernancePolicy), entity.Id, ct))
                return UseCaseResponse.Conflict("La política tiene una eliminación pendiente.");
            var before = PolicyPut(entity);
            var request = read(before);
            ConsoleUpdateExecution.Validate(request, entity.RowVersion);
            var desired = new ActionGovernancePolicy { Id = entity.Id, ExecutionMode = entity.ExecutionMode };
            try
            {
                ValidatePolicyRequest(request.ToSave());
                ApplyPolicyRequest(desired, request.ToSave(), isNew: false);
                await ValidatePolicyPersistenceAsync(desired, ct);
            }
            catch (ArgumentException error) { return UseCaseResponse.BadRequest(error.Message); }
            catch (InvalidOperationException error) { return UseCaseResponse.BadRequest(error.Message); }
            var normalized = PolicyPut(desired);
            var intent = ActionGovernancePolicyDefinitionRules.DescribeUpdate(before, normalized, request, ConsoleUpdateExecution.Json);
            if (intent.ChangedProperties.Count == 0) return UseCaseResponse.Ok(ToDto(entity));
            var reasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, reasonMode);
            var statusOnly = intent.ChangedProperties.Count == 1
                && intent.ChangedProperties.Contains(nameof(PutActionGovernancePolicyRequest.Status), StringComparer.OrdinalIgnoreCase);
            var operation = statusOnly
                ? string.Equals(normalized.Status, GovernancePolicyStatuses.Active, StringComparison.OrdinalIgnoreCase)
                    ? ExecutionOperationTypes.Activate
                    : ExecutionOperationTypes.Deactivate
                : ExecutionOperationTypes.UpdateAttributes;
            IReadOnlyList<string> noticeOperations = operation == ExecutionOperationTypes.UpdateAttributes
                && intent.ChangedProperties.Contains("status", StringComparer.OrdinalIgnoreCase)
                    ? [operation, normalized.Status == GovernancePolicyStatuses.Active ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate]
                    : [operation];
            await CatalogResourcePermissions.RequireAsync(_permissions, nameof(ActionGovernancePolicy), noticeOperations, ct);
            var audit = PolicyAdministrationAudit();
            ActionGovernancePolicyDefinitionRules.Apply(entity, normalized.ToSave(), isNew: false, _db);
            _db.Entry(entity).Property(value => value.RowVersion).OriginalValue = request.RowVersion;
            await _db.SaveChangesAsync(ct);
            await audit.WriteCapturedOperationReasonAsync(operation, nameof(ActionGovernancePolicy), entity.PublicId, before,
                new { UpdateIntent = intent, BaseRowVersion = Convert.ToBase64String(request.RowVersion), Configuration = normalized },
                justification: reason ?? string.Empty, required: reasonMode == OperationReasonMode.Required,
                cancellationToken: ct, module: "Gobierno de cambios", category: "Configuración",
                message: statusOnly
                    ? $"Se {(operation == ExecutionOperationTypes.Activate ? "activó" : "desactivó")} la política de gobierno de cambios."
                    : "Se actualizó la política de gobierno de cambios.");
            await CatalogModelNotice.PublishAppliedAsync(_db, entity, noticeOperations, ct, beforeValues: before, afterValues: normalized);
            return UseCaseResponse.Ok(ToDto(entity));
        }, token);

    private static PutActionGovernancePolicyRequest PolicyPut(ActionGovernancePolicy entity) => new()
    {
        RowVersion = entity.RowVersion, Code = entity.Code, Name = entity.Name, EntityType = entity.EntityType,
        OperationTypes = entity.ReadOperationTypes(), ExecutionMode = entity.ExecutionMode, OperationReasonMode = entity.OperationReasonMode,
        RequiredApprovalCount = entity.RequiredApprovalCount, Status = entity.Status,
        ApprovalLevels = entity.ApprovalLevels.ToList(), Flows = entity.Flows.ToList()
    };
}
