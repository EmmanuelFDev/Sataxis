using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public static class ModelChangeOperations
{
    public static IReadOnlyList<string> ForLifecycleUpdate(UpdateIntent? intent, bool wasActive, bool willBeActive)
    {
        if (intent is null) return [];
        var activationChanged = wasActive != willBeActive;
        return ForChanges(intent.ChangedProperties.Any(field => !activationChanged
                || !field.Equals("status", StringComparison.OrdinalIgnoreCase)),
            false, activationChanged, willBeActive ? "Active" : "Inactive");
    }

    public static IReadOnlyList<string> ForUpdate(UpdateIntent? intent, string targetStatus, params string[] compositionProperties)
    {
        if (intent is null) return [];
        var changed = intent.ChangedProperties;
        return ForChanges(
            changed.Any(field => !field.Equals("status", StringComparison.OrdinalIgnoreCase)
                && !compositionProperties.Contains(field, StringComparer.OrdinalIgnoreCase)),
            changed.Any(field => compositionProperties.Contains(field, StringComparer.OrdinalIgnoreCase)),
            changed.Contains("status", StringComparer.OrdinalIgnoreCase), targetStatus);
    }

    public static IReadOnlyList<string> ForChanges(bool attributes, bool composition, bool status, string targetStatus)
    {
        var operations = new List<string>();
        if (attributes) operations.Add(ExecutionOperationTypes.UpdateAttributes);
        if (composition) operations.Add(ExecutionOperationTypes.ChangeTechnicalComposition);
        if (status) operations.Add(targetStatus.Equals("Active", StringComparison.OrdinalIgnoreCase)
            ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate);
        return operations;
    }

    public static void RequireCoverage(JsonElement payload, IReadOnlyList<string> actual, string primaryOperation)
    {
        if (actual.Count == 0) return;
        var declared = payload.TryGetProperty("operationTypes", out var operations)
            ? operations.Deserialize<string[]>() ?? [] : [primaryOperation];
        if (declared.Length != actual.Count || !declared.ToHashSet(StringComparer.Ordinal).SetEquals(actual))
            throw new InvalidOperationException("Las operaciones de la propuesta no coinciden con las políticas que deben autorizar el cambio completo.");
    }
}
