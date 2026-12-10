using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

/// <summary>Acción funcional que presenta la cola, independientemente de cómo se despacha el trabajo.</summary>
public static class ExecutionQueueOperationLabels
{
    private static readonly IReadOnlyDictionary<string, string> JobActions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [ExecutionQueueTypes.CertificationCampaign] = "Ejecutar campaña de certificación",
        [ExecutionQueueTypes.PermissionImport] = "Importar permisos",
        [ExecutionQueueTypes.GrantPermission] = "Otorgar Permiso Técnico",
        [ExecutionQueueTypes.RevokePermission] = "Revocar Permiso Técnico",
        [ExecutionQueueTypes.LaborRoleAssignment] = "Asignar Rol Laboral",
        [ExecutionQueueTypes.LaborRoleRemoval] = "Retirar Rol Laboral",
        [ExecutionQueueTypes.PositionModelApplication] = "Aplicar modelo de Posición",
        [ExecutionQueueTypes.RoleModelApplication] = "Aplicar cambio de Rol Técnico",
        [ExecutionQueueTypes.LaborRoleModelApplication] = "Aplicar cambio de Rol Laboral",
        [ExecutionQueueTypes.PermissionModelApplication] = "Aplicar cambio de Permiso Técnico",
        [ExecutionQueueTypes.AgileRoleModelApplication] = "Aplicar cambio de Rol Agile",
        [ExecutionQueueTypes.AgileStructureModelApplication] = "Aplicar cambio de estructura Agile",
        [ExecutionQueueTypes.PersonAgileRoleAssignmentApplication] = "Asignar Rol Agile",
        [ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval] = "Retirar asignación de Rol Agile",
        [ExecutionQueueTypes.AgilePersonLifecycle] = "Aplicar cambio de Identidad en organización Agile",
        [ExecutionQueueTypes.OrganizationUnitPositionLifecycle] = "Aplicar cambio de Posición en Unidad Organizativa",
        [ExecutionQueueTypes.FormalOrganizationLifecycle] = "Aplicar cambio de organización formal",
        [ExecutionQueueTypes.TechnicalCatalogLifecycle] = "Aplicar cambio de catálogo técnico",
        [ExecutionQueueTypes.OperationalCatalogLifecycle] = "Aplicar cambio de catálogo operativo",
        [ExecutionQueueTypes.AccessModelReconciliation] = "Reconciliar modelo de acceso",
        [ExecutionQueueTypes.AccountRecipientRetentionReview] = "Revisar vínculos de Cuentas receptoras",
        [ExecutionQueueTypes.AccessModelPersonReconciliation] = "Reconciliar acceso de la Identidad",
        [ExecutionQueueTypes.LogicalAccountRequirement] = "Registrar necesidad de Cuenta receptora",
        [ExecutionQueueTypes.ResolveLogicalAccountRequirement] = "Preparar Cuenta receptora",
        [ExecutionQueueTypes.AccessRemediationExecution] = "Ejecutar cambio de acceso",
        [ExecutionQueueTypes.AccessRemediationObservation] = "Consultar acceso sin modificarlo",
        [ExecutionQueueTypes.ConnectorRead] = "Consultar Conector",
        [ExecutionQueueTypes.ReportGeneration] = "Generar reporte",
        [ExecutionQueueTypes.Notification] = "Enviar notificación",
        [ExecutionQueueTypes.ScheduledJob] = "Ejecutar proceso programado",
        [CertificationCampaignQueueJobTypes.Execute] = "Ejecutar campaña de certificación",
        [CertificationCampaignQueueJobTypes.RetryFailedSources] = "Reintentar fuentes fallidas de certificación",
        [CertificationCampaignQueueJobTypes.RemediateRun] = "Generar remediaciones de certificación",
        [ExecutionQueueSystemJobTypes.QueueSmokeTest] = "Probar cola de trabajos",
        [TestDataQueueJobTypes.Load] = "Cargar datos de prueba",
        [TestDataQueueJobTypes.Activate] = "Activar datos de prueba",
        [TestDataQueueJobTypes.Deactivate] = "Desactivar datos de prueba",
        [TestDataQueueJobTypes.Remove] = "Retirar datos de prueba",
    };

    // Se usa cuando la operación no tiene una etiqueta más específica para su entidad.
    private static readonly IReadOnlyDictionary<string, string> OperationActions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [ExecutionOperationTypes.AcceptRisk] = "Aceptar riesgo",
        [ExecutionOperationTypes.MarkFalsePositive] = "Marcar como falso positivo",
        [ExecutionOperationTypes.SynchronizeAccess] = "Sincronizar accesos",
        [ExecutionOperationTypes.Create] = "Crear",
        [ExecutionOperationTypes.UpdateAttributes] = "Actualizar atributos",
        [ExecutionOperationTypes.RotateCredentials] = "Cambiar credenciales",
        [ExecutionOperationTypes.Move] = "Mover",
        [ExecutionOperationTypes.Activate] = "Activar",
        [ExecutionOperationTypes.Deactivate] = "Desactivar",
        [ExecutionOperationTypes.Expire] = "Aplicar vencimiento",
        [ExecutionOperationTypes.Delete] = "Eliminar",
        [ExecutionOperationTypes.AssignRelation] = "Asignar relación",
        [ExecutionOperationTypes.RemoveRelation] = "Retirar relación",
        [ExecutionOperationTypes.ChangeTechnicalComposition] = "Modificar composición técnica",
        [ExecutionOperationTypes.Reconcile] = "Reconciliar",
        [ExecutionOperationTypes.Grant] = "Otorgar acceso",
        [ExecutionOperationTypes.Revoke] = "Revocar acceso",
        [ExecutionOperationTypes.Query] = "Consultar",
        [ExecutionOperationTypes.Verify] = "Verificar",
        [ExecutionOperationTypes.PublishVersion] = "Publicar versión",
        [ExecutionOperationTypes.ExtendValidity] = "Prorrogar vigencia",
        [ExecutionOperationTypes.UpdateSystemAssignments] = "Modificar asignaciones del Sistema",
        [ExecutionOperationTypes.UpdateSystemRoles] = "Modificar Roles del Sistema",
        [ExecutionOperationTypes.UpdateSystemGroups] = "Modificar Grupos del Sistema",
        [ExecutionOperationTypes.UpdateSystemPermissions] = "Modificar permisos del Sistema",
        [ExecutionOperationTypes.ActivateStructureRole] = "Activar configuración de Rol Agile",
        [ExecutionOperationTypes.AddAdditionalLaborRole] = "Agregar Rol Laboral adicional",
        [ExecutionOperationTypes.AddContextualLaborRole] = "Agregar Rol Laboral en Posición",
        [ExecutionOperationTypes.AddLaborRole] = "Agregar Rol Laboral",
        [ExecutionOperationTypes.AddPosition] = "Agregar Posición",
        [ExecutionOperationTypes.AssignAgileRoleInChapter] = "Asignar Rol Agile en Chapter",
        [ExecutionOperationTypes.AssignAgileRoleInGuild] = "Asignar Rol Agile en Guild",
        [ExecutionOperationTypes.AssignAgileRoleInSquad] = "Asignar Rol Agile en Squad",
        [ExecutionOperationTypes.AssignAgileRoleInTribe] = "Asignar Rol Agile en Tribe",
        [ExecutionOperationTypes.AssignIdentity] = "Asignar Identidad",
        [ExecutionOperationTypes.AssignOrganizationalPosition] = "Asignar Unidad/Posición",
        [ExecutionOperationTypes.AssignStructureRole] = "Agregar configuración de Rol Agile",
        [ExecutionOperationTypes.CancelOrganizationalSchedule] = "Cancelar programación de Unidad/Posición",
        [ExecutionOperationTypes.CancelSchedule] = "Cancelar programación",
        [ExecutionOperationTypes.DeactivateStructureRole] = "Desactivar configuración de Rol Agile",
        [ExecutionOperationTypes.ExtendAgileAssignment] = "Ampliar vigencia de asignación Agile",
        [ExecutionOperationTypes.ExtendAgileAssignmentInChapter] = "Ampliar vigencia de asignación Agile en Chapter",
        [ExecutionOperationTypes.ExtendAgileAssignmentInGuild] = "Ampliar vigencia de asignación Agile en Guild",
        [ExecutionOperationTypes.ExtendAgileAssignmentInSquad] = "Ampliar vigencia de asignación Agile en Squad",
        [ExecutionOperationTypes.ExtendAgileAssignmentInTribe] = "Ampliar vigencia de asignación Agile en Tribe",
        [ExecutionOperationTypes.MoveOrganizationalPosition] = "Trasladar Unidad/Posición",
        [ExecutionOperationTypes.PauseSchedule] = "Pausar programación",
        [ExecutionOperationTypes.RemoveAdditionalLaborRole] = "Quitar Rol Laboral adicional",
        [ExecutionOperationTypes.RemoveAgileAssignmentInChapter] = "Retirar asignación de Identidad de Chapter",
        [ExecutionOperationTypes.RemoveAgileAssignmentInGuild] = "Retirar asignación de Identidad de Guild",
        [ExecutionOperationTypes.RemoveAgileAssignmentInSquad] = "Retirar asignación de Identidad de Squad",
        [ExecutionOperationTypes.RemoveAgileAssignmentInTribe] = "Retirar asignación de Identidad de Tribe",
        [ExecutionOperationTypes.RemoveContextualLaborRole] = "Quitar Rol Laboral de Posición",
        [ExecutionOperationTypes.RemoveIdentityAssignment] = "Retirar asignación de Identidad",
        [ExecutionOperationTypes.RemoveLaborRole] = "Quitar Rol Laboral",
        [ExecutionOperationTypes.RemoveOrganizationalAssignment] = "Retirar asignación de Unidad/Posición",
        [ExecutionOperationTypes.RemovePosition] = "Quitar Posición",
        [ExecutionOperationTypes.RemoveStructureRole] = "Quitar configuración de Rol Agile",
        [ExecutionOperationTypes.ResumeSchedule] = "Reanudar programación",
        [ExecutionOperationTypes.RunManually] = "Ejecutar manualmente",
        [ExecutionOperationTypes.Schedule] = "Programar",
        [ExecutionOperationTypes.UpdateConnectors] = "Modificar Conectores",
        [ExecutionOperationTypes.UpdateExternalIdentifier] = "Modificar identificador externo en Conector",
        [ExecutionOperationTypes.UpdateMainAccount] = "Modificar Cuenta principal",
        [ExecutionOperationTypes.UpdateOwnership] = "Modificar titularidad",
        [ExecutionOperationTypes.UpdatePrimaryOrganizationalPosition] = "Modificar Unidad/Posición principal",
        [ExecutionOperationTypes.UpdateStructureRoleValidity] = "Modificar vigencia de configuración de Rol Agile",
        // Códigos admitidos en trabajos históricos.
        [AccessModelPersonReconciliationOperations.ApplyPositionModel] = "Aplicar modelo de Posición",
        [AccessModelPersonReconciliationOperations.ReconcileAccess] = "Reconciliar acceso de la Identidad",
        ["ApplyRoleModel"] = "Aplicar cambio de Rol Técnico",
        ["ApplyLaborRoleModel"] = "Aplicar cambio de Rol Laboral",
        ["ApplyPermissionModel"] = "Aplicar cambio de Permiso Técnico",
        ["ApplyAgileRoleModel"] = "Aplicar cambio de Rol Agile",
        ["ApplyAgileStructureModel"] = "Aplicar cambio de estructura Agile",
        ["AssignPersonAgileRole"] = "Asignar Rol Agile",
        ["RemovePersonAgileRole"] = "Retirar asignación de Rol Agile",
        ["ReconcileAccessModel"] = "Reconciliar modelo de acceso",
        ["ReconcilePersonAccessModel"] = "Reconciliar acceso de la Identidad",
        ["ExecuteAccessRemediation"] = "Ejecutar cambio de acceso",
        ["ObserveAccessRemediation"] = "Consultar acceso sin modificarlo",
        ["ImportCatalog"] = "Importar catálogo",
        ["Update"] = "Actualizar",
    };

    public static bool UsesAccessTask(string jobType) => jobType is
        ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission;

    public static string? TranslateOperation(string operationType) => OperationActions.GetValueOrDefault(operationType);

    public static string? Resolve(string jobType, string operationType, string entityType, string payloadJson, string? remediationType = null)
    {
        var jobAction = JobActions.GetValueOrDefault(jobType);
        if (jobType is ExecutionQueueTypes.LogicalAccountRequirement or ExecutionQueueTypes.ResolveLogicalAccountRequirement)
            return jobAction;
        if (UsesAccessTask(jobType) && AccessTaskOperationLabels.FindAccess(remediationType) is { } accessAction)
            return accessAction;

        if (GovernedExecutionQueueJobTypes.Contains(jobType))
            return AccessTaskOperationLabels.ModelFromPayload(jobType, operationType, entityType, payloadJson, jobAction);

        if (jobType == ExecutionQueueTypes.AccessModelPersonReconciliation)
            return IsPersonPositionApplication(operationType, payloadJson)
                ? "Aplicar modelo de Posición a la Identidad"
                : jobAction;

        // Estos trabajos representan una acción específica incluso cuando se encolaron con un código genérico.
        if (jobType is ExecutionQueueTypes.AccessRemediationObservation
            or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission
            or ExecutionQueueTypes.LaborRoleAssignment or ExecutionQueueTypes.LaborRoleRemoval)
            return jobAction;

        var action = ModelBusinessActionCatalog.Find(entityType, operationType);
        return action is null
            ? TranslateOperation(operationType) ?? jobAction
            : $"{action.OperationLabel} · {action.EntityLabel}";
    }

    private static bool IsPersonPositionApplication(string operationType, string payloadJson)
    {
        if (operationType == AccessModelPersonReconciliationOperations.ApplyPositionModel)
            return true;

        try
        {
            using var document = JsonDocument.Parse(payloadJson);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && (document.RootElement.TryGetProperty(nameof(AccessModelPersonReconciliationRequest.Operation), out var operation)
                    || document.RootElement.TryGetProperty("operation", out operation))
                && operation.ValueKind == JsonValueKind.String
                && operation.GetString() == AccessModelPersonReconciliationOperations.ApplyPositionModel;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
