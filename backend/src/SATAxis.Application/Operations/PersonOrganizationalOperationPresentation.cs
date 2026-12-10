using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

/// <summary>Distingue la preparación organizativa de sus trabajos de acceso.</summary>
public static class PersonOrganizationalOperationPresentation
{
    public static bool IsOperation(string entityType, string jobType) =>
        entityType == nameof(PersonOrganizationalAssignment)
        && jobType is ExecutionQueueTypes.FormalOrganizationLifecycle or ExecutionQueueTypes.AccessModelReconciliation;

    public static string AppliedState(GovernedOperationChildSummaryDto children, IReadOnlyCollection<string>? statuses)
    {
        var active = statuses?.Where(GovernedOperationSummaryFactory.IsPendingStatus).ToArray() ?? [];
        if (children.Failed > 0) return active.Contains(ExecutionQueueStatuses.Running)
            ? "OrganizationalAccessFailedRunning" : "OrganizationalAccessFailed";
        if (children.Rejected > 0) return active.Contains(ExecutionQueueStatuses.Running)
            ? "OrganizationalAccessRejectedRunning" : "OrganizationalAccessRejected";
        if (children.Active == 0) return "Applied";
        if (active.Contains(ExecutionQueueStatuses.Running)) return "OrganizationalAccessRunning";
        if (active.Contains(ExecutionQueueStatuses.Retry)) return "OrganizationalAccessRetry";
        if (active.Length == children.Active && active.All(x => x == ExecutionQueueStatuses.Scheduled))
            return "OrganizationalAccessScheduled";
        return "OrganizationalAccessPending";
    }

    public static string Summary(ExecutionQueueItem item, string state)
    {
        var action = ActionLabel(item);
        var detail = state switch
        {
            "PendingApproval" => "Pendiente de aprobación", "WaitingManual" => "Espera envío",
            "DispatchFailed" => "Sin enviar", "WaitingPredecessor" => "Espera tarea anterior",
            "WaitingResource" => "Bloqueado", "Scheduled" => "Programado", "Running" => "En ejecución",
            "Retry" => "En reintento", "Failed" => "Fallido", "Cancelled" => "Cancelado",
            "Rejected" => "Rechazado", "OrganizationalAccessScheduled" => "Aplicación de accesos en espera",
            "OrganizationalAccessRunning" => "Aplicando accesos", "OrganizationalAccessRetry" => "Reintentando aplicación de accesos",
            "OrganizationalAccessPending" => "Aplicación de accesos pendiente", "OrganizationalAccessFailed" => "Error al aplicar accesos",
            "OrganizationalAccessFailedRunning" => "Aplicando accesos; hay errores",
            "OrganizationalAccessRejected" => "Aplicación de accesos rechazada",
            "OrganizationalAccessRejectedRunning" => "Aplicando accesos; hay rechazos",
            "PendingVerification" => "Verificación de accesos pendiente",
            "Applied" => "Preparación finalizada", _ => "En cola"
        };
        return $"{action} · {detail}";
    }

    public static string ActionLabel(ExecutionQueueItem item) =>
        ActionLabel(item.EntityType, item.JobType, item.OperationType, item.PayloadJson)
        ?? "Cambio de Posición/Unidad";

    public static string? ActionLabel(string entityType, string jobType, string operationType, string payloadJson)
    {
        if (!IsOperation(entityType, jobType)) return null;
        try
        {
            using var payload = JsonDocument.Parse(payloadJson);
            if (payload.RootElement.ValueKind != JsonValueKind.Object) return "Cambio de Posición/Unidad";
            if (payload.RootElement.TryGetProperty("operationVariant", out var variant) && variant.ValueKind == JsonValueKind.String)
            {
                var action = variant.GetString() switch
                {
                    OrganizationalPlanOperations.Move => "Traslado",
                    OrganizationalPlanOperations.CompensateMovement => "Vuelta",
                    OrganizationalPlanOperations.CancelMovement => "Cancelación del traslado",
                    OrganizationalPlanOperations.CancelReturn => "Cancelación de la vuelta",
                    OrganizationalPlanOperations.CancelClosure => "Cancelación del retiro",
                    PersonOrganizationalAssignmentDeletionKinds.PhysicalFutureCancellation => "Cancelación de la asignación",
                    _ => null
                };
                if (action is not null) return action;
            }
            if (payload.RootElement.TryGetProperty("isReturn", out var returning) && returning.ValueKind == JsonValueKind.True)
                return "Vuelta";
        }
        catch (JsonException) { return "Cambio de Posición/Unidad"; }
        return operationType switch
        {
            ExecutionOperationTypes.Move => "Traslado",
            ExecutionOperationTypes.AssignRelation or ExecutionOperationTypes.Create => "Asignación",
            ExecutionOperationTypes.RemoveRelation or ExecutionOperationTypes.Delete => "Retiro",
            ExecutionOperationTypes.Expire => "Vencimiento",
            ExecutionOperationTypes.UpdateAttributes => "Asignación principal",
            _ => "Cambio de Posición/Unidad"
        };
    }
}
