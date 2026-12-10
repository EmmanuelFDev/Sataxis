using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class IndependentResponsibilityChange
{
    internal static bool CanShare(ExecutionQueueItem pending, UpdateIntent? intent, string variant, IReadOnlyCollection<string> owners)
    {
        return intent is not null && pending.Status is not (ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Failed)
            && AreIndependent(intent.ChangedProperties, ReadChangedProperties(pending, variant), owners);
    }

    internal static bool CanShare(string pendingPayload, UpdateIntent? intent, string variant, IReadOnlyCollection<string> owners)
        => intent is not null && AreIndependent(intent.ChangedProperties, ReadChangedProperties(pendingPayload, variant), owners);

    internal static bool IsIndependentReplacement(ExecutionQueueItem replacement, ExecutionQueueItem prior)
    {
        if (prior.IsDeleted || replacement.EntityId is not > 0 || replacement.EntityId != prior.EntityId
            || replacement.EntityType != prior.EntityType || replacement.JobType != ExecutionQueueTypes.AccessModelReconciliation
            || replacement.JobType != prior.JobType) return false;

        return replacement.EntityType switch
        {
            nameof(OrganizationUnit) => EditsOnlyResponsibilityAndAttributes(replacement, prior,
                OrganizationTreeAdministrationService.ModelOperationVariant, OrganizationTreeAdministrationService.UnitOwnerFields),
            nameof(BusinessApplication) => EditsOnlyResponsibilityAndAttributes(replacement, prior,
                BusinessApplicationManagementService.ModelVariant, BusinessApplicationManagementService.ModelOwnerFields),
            _ => false
        };
    }

    internal static bool IsWaitingBeforeExecution(ExecutionQueueItem prior) =>
        prior.Status == ExecutionQueueStatuses.Paused && prior.Attempts == 0 && !prior.StartedAt.HasValue;

    // Se omite la espera de secuencia únicamente para los recursos del agregado. La reserva del Worker sigue siendo exclusiva.
    internal static bool IsAggregateResource(ExecutionQueueItem replacement, string resourceKey) =>
        replacement.EntityId is long id && (resourceKey == ExecutionQueueModelRegistration.EntityResourceKey(replacement.EntityType, id)
            || replacement.EntityType == nameof(BusinessApplication)
                && resourceKey == BusinessApplicationManagementService.ConnectorLinksResourceKey(id));

    private static bool EditsOnlyResponsibilityAndAttributes(ExecutionQueueItem replacement, ExecutionQueueItem prior,
        string variant, IReadOnlyCollection<string> owners)
    {
        var replacementFields = ReadChangedProperties(replacement, variant);
        var priorFields = ReadChangedProperties(prior, variant);
        return replacementFields.Count > 0 && replacementFields.All(owners.Contains)
            && priorFields.Count > 0 && priorFields.All(IsIndependentAttribute);
    }

    private static IReadOnlyList<string> ReadChangedProperties(ExecutionQueueItem item, string variant)
        => item.OperationType == ExecutionOperationTypes.UpdateAttributes ? ReadChangedProperties(item.PayloadJson, variant) : [];

    private static IReadOnlyList<string> ReadChangedProperties(string payloadJson, string variant)
    {
        try
        {
            using var payload = JsonDocument.Parse(payloadJson);
            var data = payload.RootElement;
            if (data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("operationVariant", out var operation) || operation.ValueKind != JsonValueKind.String
                || operation.GetString() != variant
                || !data.TryGetProperty("operationTypes", out var operations)
                || operations.Deserialize<string[]>() is not [ExecutionOperationTypes.UpdateAttributes]
                || !data.TryGetProperty("updateIntent", out var intent) || intent.ValueKind != JsonValueKind.Object) return [];
            return intent.Deserialize<UpdateIntent>()?.ChangedProperties ?? [];
        }
        catch (JsonException) { return []; }
    }

    internal static bool AreIndependent(IReadOnlyList<string> first, IReadOnlyList<string> second, IReadOnlyCollection<string> owners)
        => first.Count > 0 && second.Count > 0 && (first.All(owners.Contains) && second.All(IsIndependentAttribute)
            || second.All(owners.Contains) && first.All(IsIndependentAttribute));

    private static bool IsIndependentAttribute(string name) => name is "name" or "description" or "certificationFrequency";
}
