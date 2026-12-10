using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

/// <summary>Presentación y prioridad compartidas por los catálogos administrativos.</summary>
public static class GovernedOperationPresentation
{
    // Los comandos de modelo conservan la propuesta fallida hasta su resolución gobernada.
    // No usar este predicado de presentación para autorizar mutaciones.
    public static bool RequiresResolution(GovernedOperationSummaryDto operation) =>
        operation.AdministrativeClosure is null && operation.OperationalRecovery is null && RequiresResolution(operation.JobType, operation.Status, operation.EntitySequence);

    public static bool RequiresResolution(string jobType, string status, long? entitySequence) =>
        status == ExecutionQueueStatuses.Failed
        && (entitySequence.HasValue || GovernedExecutionQueueJobTypes.Contains(jobType));

    public static bool BlocksTechnicalModel(GovernedOperationSummaryDto operation) =>
        operation.AdministrativeClosure is null && operation.OperationalRecovery is null && operation.JobType is (ExecutionQueueTypes.RoleModelApplication or ExecutionQueueTypes.PermissionModelApplication)
        && (operation.IsPending || operation.ChildSummary.Active > 0 || operation.Status == ExecutionQueueStatuses.Failed);

    public static int Priority(GovernedOperationSummaryDto operation) =>
        operation.OperationalRecovery is not null ? 4 : RequiresResolution(operation) || BlocksTechnicalModel(operation) ? 0 : operation.IsPending ? 1 : operation.ChildSummary.Active > 0 ? 2 : 3;

    public static string Label(GovernedOperationSummaryDto? operation)
    {
        if (operation is null) return "";
        if (operation.AdministrativeClosure is not null) return "Seguimiento cerrado administrativamente";
        if (operation.OperationalRecovery is not null)
        {
            var state = operation.PresentationState switch
            {
                "RequiresAttention" => "Fallos pendientes",
                "DerivedWorkRunning" => "Trabajos derivados en curso",
                "PendingVerification" => "Verificación pendiente",
                _ => "Operabilidad recuperada",
            };
            return $"{operation.OperationLabel ?? operation.ActionLabel ?? "Operación"} · {state}";
        }
        if (PersonOrganizationalOperationPresentation.IsOperation(operation.EntityType, operation.JobType))
            return operation.Summary;
        var action = operation.ActionLabel ?? (operation.OperationType switch
        {
            "Create" => "Creación", "UpdateAttributes" => "Edición", "Activate" => "Activación",
            "Deactivate" => "Desactivación", "Delete" => "Eliminación", "ChangeTechnicalComposition" => "Composición",
            "AssignRelation" => "Asignación", "RemoveRelation" => "Retiro", "Expire" => "Expiración",
            "Grant" => "Concesión", "Revoke" => "Revocación", "ExtendValidity" => "Prórroga",
            "Reconcile" => "Reconciliación", _ => "Cambio"
        });
        var label = operation.PresentationState switch
        {
            "DerivedWorkRunning" => "Trabajos derivados en curso",
            "PendingApproval" => action + " pendiente de aprobación",
            "WaitingManual" => action + " espera envío",
            "Scheduled" => action + " programada",
            "WaitingPredecessor" => action + " espera tarea anterior",
            "WaitingResource" => action + " bloqueada",
            "Queued" => action + " en cola",
            "Running" => action + " en ejecución",
            "Retry" => action + " en reintento",
            "Failed" => action + " fallida",
            "Applied" => "Aplicado",
            "RequiresAttention" => "Requiere atención",
            "PendingVerification" => "Verificación de accesos pendiente",
            "DispatchFailed" => action + " sin enviar",
            "Cancelled" => action + " cancelada",
            "Rejected" => action + " rechazada",
            "AppliedWithChildren" => operation.ChildSummary.Failed > 0 ? "Aplicado con errores derivados"
                : operation.ChildSummary.Rejected > 0 ? "Aplicado con trabajos rechazados"
                : operation.ChildSummary.Cancelled > 0 ? "Aplicado con trabajos cancelados" : "Reconciliación pendiente",
            _ => action + " pendiente"
        };
        return operation.ActionLabel is null || label.StartsWith(operation.ActionLabel, StringComparison.Ordinal)
            ? label : operation.ActionLabel + " · " + label;
    }
}
