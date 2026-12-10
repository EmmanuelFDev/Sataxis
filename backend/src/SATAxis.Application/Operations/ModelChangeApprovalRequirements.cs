using System.Text.Json;

namespace SATAxis.Application.Operations;

public static class ModelChangeApprovalRequirements
{
    public static IReadOnlyList<ModelChangeApprovalRequirement> Read(string payloadJson)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        return Read(payload.RootElement);
    }

    public static IReadOnlyList<ModelChangeApprovalRequirement> Read(JsonElement payload)
    {
        var operations = payload.TryGetProperty("operationTypes", out var operationValue)
            ? operationValue.Deserialize<string[]>() ?? [] : [];
        var hasScopes = payload.TryGetProperty("policyScopes", out var scopeValue);
        if (hasScopes && scopeValue.ValueKind is not (JsonValueKind.Array or JsonValueKind.Null))
            throw new InvalidOperationException("Los ámbitos de políticas del cambio no son válidos.");
        var scopes = hasScopes && scopeValue.ValueKind == JsonValueKind.Array
            ? scopeValue.Deserialize<ModelChangePolicyScope[]>(new JsonSerializerOptions(JsonSerializerDefaults.Web)) : null;
        if (scopes is not null && (scopes.Length == 0 || scopes.Any(x => x is null || ModelActionExecutionPolicies.Find(x.EntityType, x.OperationType) is null)
            || scopes.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != scopes.Length))
            throw new InvalidOperationException("Los ámbitos de políticas del cambio no son válidos.");
        if (payload.TryGetProperty("businessPolicyScopes", out var businessScopeValue))
        {
            var businessScopes = businessScopeValue.ValueKind == JsonValueKind.Array
                ? businessScopeValue.Deserialize<ModelChangePolicyScope[]>(new JsonSerializerOptions(JsonSerializerDefaults.Web)) : null;
            if (businessScopes is null || businessScopes.Length == 0 || businessScopes.Any(x => x is null)
                || businessScopes.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != businessScopes.Length)
                throw new InvalidOperationException("La propuesta no conserva sus ámbitos de negocio.");
            var entity = payload.TryGetProperty("governanceEntityType", out var governance) && governance.ValueKind == JsonValueKind.String
                ? governance.GetString()! : payload.GetProperty("entityType").GetString()!;
            var executionScopes = scopes ?? operations.Select(x => new ModelChangePolicyScope(entity, x)).ToArray();
            var expected = ModelBusinessActionScopes.Resolve(executionScopes, payload);
            if (!expected.Select(x => x.Key).ToHashSet(StringComparer.Ordinal).SetEquals(businessScopes.Select(x => x.Key)))
                throw new InvalidOperationException("Las políticas de negocio no cubren las operaciones completas de la propuesta.");
            scopes = businessScopes;
            operations = scopes.Select(x => x.OperationType).Distinct(StringComparer.Ordinal).ToArray();
        }
        if (!payload.TryGetProperty("approvalRequirements", out var value))
        {
            if (operations.Length > 1 || scopes is not null)
                throw new InvalidOperationException("El cambio conjunto no conserva sus políticas de aprobación.");
            return [];
        }
        var requirements = value.Deserialize<ModelChangeApprovalRequirement[]>(new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("La solicitud no conserva sus requisitos de aprobación.");
        if (requirements.Length < (scopes is null ? 2 : 1) || requirements.Any(x => x is null)
            || requirements.Select(x => x.FlowKey).Distinct(StringComparer.Ordinal).Count() != requirements.Length
            || operations.Length != requirements.Select(x => x.OperationType).Distinct(StringComparer.Ordinal).Count()
            || !operations.ToHashSet(StringComparer.Ordinal).SetEquals(requirements.Select(x => x.OperationType))
            || (scopes is null ? requirements.Any(x => x.EntityType is not null)
                : !scopes.Select(x => x.Key).ToHashSet(StringComparer.Ordinal).SetEquals(requirements.Select(x => x.FlowKey)))
            || requirements.Any(x => string.IsNullOrWhiteSpace(x.OperationType) || x.RequiredApprovalCount < 0
                || x.ApprovalLevels is null || x.ApprovalLevels.Count != x.RequiredApprovalCount))
            throw new InvalidOperationException("Los requisitos de aprobación de la solicitud no son válidos.");
        return requirements;
    }
}
