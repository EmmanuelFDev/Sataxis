using SATAxis.Application.Auth;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class ActionGovernancePolicyDefinitionRules
{
    internal static UpdateIntent DescribeUpdate(PutActionGovernancePolicyRequest before, PutActionGovernancePolicyRequest after,
        PutActionGovernancePolicyRequest request, JsonSerializerOptions json)
    {
        // El campo singular de los clientes anteriores sustituye la colección completa.
        var requested = request.RequestedProperties?.Select(property => property == "operationType" ? "operationTypes" : property)
            .Distinct(StringComparer.Ordinal).ToArray();
        return PartialUpdateContract<PutActionGovernancePolicyRequest>.Describe(before, after, json, requested);
    }

    internal static void Validate(
        SaveActionGovernancePolicyRequest request
    )
    {
        if (!Enum.TryParse<ActionOperationReasonMode>(request.OperationReasonMode, out var reasonMode)
            || !Enum.IsDefined(reasonMode) || reasonMode.ToString() != request.OperationReasonMode)
            throw new ArgumentException("El modo de motivo de la política de cambio no es válido.", nameof(request));
        if (UnavailableModelResources.Contains(request.EntityType))
            throw new ArgumentException("El tipo de entidad no está disponible en esta versión.", nameof(request));
        var validationError = ModelActionExecutionPolicies.Validate(request);
        if (validationError is not null)
        {
            throw new ArgumentException(validationError, nameof(request));
        }

    }

    internal static void Apply(
        ActionGovernancePolicy policy,
        SaveActionGovernancePolicyRequest request,
        bool isNew,
        SataxisDbContext? db = null
    )
    {
        var definitions = request.SelectedOperations()
            .Select(operation => ModelBusinessActionCatalog.CanonicalScope(request.EntityType, operation))
            .Select(scope => ModelActionExecutionPolicies.Find(scope.EntityType, scope.OperationType)!).ToArray();
        var definition = definitions[0];
        var operationTypes = definitions.Select(item => item.OperationType)
            .Order(StringComparer.Ordinal).ToArray();
        policy.Code = request.Code.Trim().ToUpperInvariant();
        policy.Name = request.Name.Trim();
        policy.EntityType = definition.EntityType;
        var removed = policy.Operations.Where(item => !operationTypes.Contains(item.OperationType)).ToArray();
        foreach (var item in removed)
        {
            db?.Remove(item);
            policy.Operations.Remove(item);
        }
        foreach (var operationType in operationTypes.Except(policy.Operations.Select(item => item.OperationType)))
            policy.Operations.Add(new ActionGovernancePolicyOperation { OperationType = operationType });
        policy.OperationType = operationTypes[0];
        if (db is not null) policy.UpdatedAt = DateTimeOffset.UtcNow;
        // La columna histórica exige Governed si hay votos. El cliente no decide el ejecutor.
        if (request.RequiredApprovalCount > 0 || request.Flows?.Any(flow => flow.Levels.Count > 0) == true)
            policy.ExecutionMode = ActionExecutionModes.Governed;
        policy.OperationReasonMode = request.OperationReasonMode;
        policy.RequiredApprovalCount = request.RequiredApprovalCount;
        policy.Flows = request.Flows is { Count: > 0 }
            ? request.Flows : ApprovalPolicyFlows.FromSharedLevels(request.ApprovalLevels ?? []);
        if (isNew || !string.IsNullOrWhiteSpace(request.Status))
        {
            policy.Status = string.Equals(request.Status, GovernancePolicyStatuses.Active, StringComparison.OrdinalIgnoreCase)
                ? GovernancePolicyStatuses.Active
                : GovernancePolicyStatuses.Inactive;
        }
    }

    internal static async Task ValidatePersistenceAsync(
        SataxisDbContext db, ActionGovernancePolicy policy,
        CancellationToken cancellationToken, string? targetStatus = null
    )
    {
        var previous = policy.Id == 0 ? null : await db.ActionGovernancePolicies.AsNoTracking().Where(p => p.Id == policy.Id)
            .Select(p => p.Flows).SingleOrDefaultAsync(cancellationToken);
        await ApprovalPolicyFlowValidation.NormalizeAsync(db, policy.Flows, policy.ReadOperationTypes(), policy.EntityType, policy.RequiredApprovalCount, cancellationToken, previous);
        policy.RequiredApprovalCount = policy.Flows.Select(flow => flow.Levels.Count).DefaultIfEmpty().Max();
        var duplicateCode = await db.ActionGovernancePolicies.Where(x => !x.IsDeleted)
            .AnyAsync(x => x.Id != policy.Id && x.Code == policy.Code, cancellationToken);
        if (duplicateCode)
        {
            throw new InvalidOperationException($"Ya existe una política con el código {policy.Code}.");
        }
        if (!(targetStatus ?? policy.Status).Equals(GovernancePolicyStatuses.Active, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        var operations = policy.ReadOperationTypes();
        var overlappingOperation = await db.ActionGovernancePolicyOperations
            .Where(x => x.PolicyId != policy.Id && x.ActiveEntityType == policy.EntityType && operations.Contains(x.OperationType))
            .OrderBy(x => x.OperationType).Select(x => x.OperationType).FirstOrDefaultAsync(cancellationToken);
        if (overlappingOperation is not null)
        {
            throw new InvalidOperationException(
                $"Ya existe una política activa para {policy.EntityType}/{overlappingOperation}.");
        }
        // Al definir la política aún no hay solicitante. Su exclusión se valida al registrar cada solicitud.
        foreach (var flow in policy.Flows)
            if (previous is null || targetStatus == GovernancePolicyStatuses.Active
                || !previous.Any(old => old.Id == flow.Id && ApprovalPolicyFlowValidation.SameLevels(old.Levels, flow.Levels)))
                await ApprovalPolicyFlowValidation.RequireFixedCapacityAsync(db, "Model", flow.Levels, cancellationToken);
    }

}
