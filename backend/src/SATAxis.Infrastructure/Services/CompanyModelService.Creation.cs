using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CompanyModelService
{
    public Task<Company?> GetForManagementAsync(Guid id, CancellationToken cancellationToken = default)
        => db.Companies.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, cancellationToken);

    public Task<UseCaseResponse> CreateAsync(CreateCompanyRequest request, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            System.ComponentModel.DataAnnotations.Validator.ValidateObject(request, new(request), true);
            var definition = Normalize(request.ToDefinition());
            await ValidateAsync(definition, 0, ct);
            var policy = await ActionGovernancePolicyResolver.ResolveAsync(db, nameof(Company), ExecutionOperationTypes.Create, ct);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(db, [new(nameof(Company), ExecutionOperationTypes.Create)], false, ct);
            string? reason;
            try { reason = OperationReasonRules.NormalizeAndValidate(definition.OperationReason, requirements.EffectiveMode); }
            catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
            var entity = Entity(new(definition.Code, definition.Name, definition.LegalName, definition.TaxId, definition.Description), []);
            entity.CreationPending = policy.ExecutionMode != ActionExecutionModes.Immediate;
            var created = await crud.CreateAsync(entity, ct,
                OperationAuditReason.Captured(reason, requirements.EffectiveMode == OperationReasonMode.Required));
            if (!created.CreationPending)
            {
                await audit.WriteCapturedOperationReasonAsync("CreateCompany", nameof(Company), created.PublicId,
                    newValues: Snapshot(created), justification: reason ?? string.Empty,
                    required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
                    message: "Se creó la Empresa.");
                return UseCaseResponse.Created(Response(created, null));
            }
            var proposal = await PrepareCompanyCreationAsync(created, definition, requirements, ct);
            return UseCaseResponse.Created(proposal.Value);
        }, cancellationToken, IsolationLevel.Serializable);

    private async Task<UseCaseResponse> SaveCreationDraftAsync(Company current, PutCompanyRequest definition, CancellationToken ct)
    {
        var policy = await ActionGovernancePolicyResolver.ResolveAsync(db, nameof(Company), ExecutionOperationTypes.Create, ct);
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(db, [new(nameof(Company), ExecutionOperationTypes.Create)], false, ct);
        string? reason;
        try { reason = OperationReasonRules.NormalizeAndValidate(definition.OperationReason, requirements.EffectiveMode); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        if (policy.ExecutionMode == ActionExecutionModes.Immediate)
        {
            var created = await ApplyCompanyCreationAsync(current,
                new(definition.Code, definition.Name, definition.LegalName, definition.TaxId, definition.Description),
                OperationAuditReason.Captured(reason, requirements.EffectiveMode == OperationReasonMode.Required), ct);
            await audit.WriteCapturedOperationReasonAsync("CreateCompany", nameof(Company), created.PublicId,
                newValues: Snapshot(created), justification: reason ?? string.Empty,
                required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
                message: "Se creó la Empresa a partir de su borrador.");
            return UseCaseResponse.Ok(Response(created, null));
        }
        return await PrepareCompanyCreationAsync(current, definition, requirements, ct);
    }

    private async Task<UseCaseResponse> PrepareCompanyCreationAsync(Company draft, PutCompanyRequest definition,
        OperationReasonRequirements requirements, CancellationToken ct)
    {
        var after = new CompanyAttributes(definition.Code, definition.Name, definition.LegalName, definition.TaxId, definition.Description);
        var prepared = await tasks.PrepareEntityAsync(new(nameof(Company), draft.Id,
            ExecutionQueueTypes.FormalOrganizationLifecycle, ExecutionOperationTypes.Create,
            $"Crear Empresa {after.Name}", definition.OperationReason, "{}", JsonSerializer.Serialize(after, JsonOptions), []), ct);
        if (prepared.Value is not AccessChangeTaskDto task || (int)prepared.Status >= 400)
            throw new InvalidOperationException("No se pudo registrar la propuesta de alta de la Empresa.");
        var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
        await GovernedCommandApplicationCheckpoint.CaptureAsync<Company>(db, taskId, draft.Id, ct);
        await audit.WriteCapturedChangeAsync("RequestCompanyCreation", nameof(Company), draft.PublicId,
            before: null, after, context: new { TaskId = task.Id }, justification: definition.OperationReason?.Trim() ?? string.Empty, cancellationToken: ct,
            required: requirements.EffectiveMode == OperationReasonMode.Required,
            message: "Se reservó el alta de la Empresa; no puede utilizarse hasta aplicar su propuesta aprobada.");
        return UseCaseResponse.Ok(Response(draft, task));
    }

    private async Task ApplyCreationByInternalTaskIdAsync(ExecutionQueueItem task, AccessChangeEntitySnapshot snapshot,
        Company current, GovernedCommandApplicationCheckpoint checkpoint, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(task.PayloadJson);
        if (!current.CreationPending || snapshot.BeforeJson != "{}"
            || payload.RootElement.GetProperty("baseRowVersion").ValueKind != JsonValueKind.Null
            || payload.RootElement.GetProperty("updateIntent").ValueKind != JsonValueKind.Null)
            throw new InvalidOperationException("El alta de Empresa ya no conserva su borrador reservado.");
        checkpoint.RequireOperations([ExecutionOperationTypes.Create]);
        var after = JsonSerializer.Deserialize<CompanyAttributes>(snapshot.AfterJson, JsonOptions)
            ?? throw new InvalidOperationException("El alta no conserva la definición aprobada de la Empresa.");
        await ValidateAsync(ToPut(Entity(after, current.RowVersion)), current.Id, ct);
        await ApplyCompanyCreationAsync(current, after, OperationAuditReason.Reused(checkpoint.OperationReason), ct);
        await checkpoint.CompleteAsync(db, [], ct);
    }

    private async Task<Company> ApplyCompanyCreationAsync(Company current, CompanyAttributes after,
        OperationAuditReason auditReason, CancellationToken ct)
    {
        var stored = await db.Companies.IgnoreQueryFilters().SingleAsync(x => x.Id == current.Id && !x.IsDeleted, ct);
        await db.Entry(stored).ReloadAsync(ct);
        UpdateVersion.RequireMatch(Convert.ToBase64String(current.RowVersion), stored.RowVersion);
        if (!stored.CreationPending) throw new InvalidOperationException("La Empresa ya no tiene un alta pendiente.");
        stored.Code = after.Code; stored.Name = after.Name; stored.LegalName = after.LegalName;
        stored.TaxId = after.TaxId; stored.Description = after.Description; stored.CreationPending = false;
        await db.SaveChangesAsync(ct);
        if (auditReason.Context is { } context)
            await audit.WriteOperationReasonAsync("ApplyCompanyCreation", nameof(Company), stored.PublicId,
                null, after, auditReason.Reason, context, ct, message: "Se aplicó la definición completa de la nueva Empresa.");
        else
            await audit.WriteCapturedOperationReasonAsync("ApplyCompanyCreation", nameof(Company), stored.PublicId,
                newValues: after, justification: auditReason.Reason, required: auditReason.Required,
                cancellationToken: ct, message: "Se aplicó la definición completa de la nueva Empresa.");
        return stored;
    }
}
