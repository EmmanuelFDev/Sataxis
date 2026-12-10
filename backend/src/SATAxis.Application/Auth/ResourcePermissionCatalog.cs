using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Auth;

public sealed record ResourcePermissionDefinition(string Key, string Resource, string Action)
{
    public string? GroupKey { get; init; }

    public bool RequiredForRecovery => SecurityAdministrationPermissions.RecoveryGrants.Contains(Key, StringComparer.Ordinal);
}

public static class PositionPermissions
{
    public const string Read = "Position.Read";
    public const string Create = "Position.Create";
    public const string UpdateAttributes = "Position.UpdateAttributes";
    public const string Activate = "Position.Activate";
    public const string Deactivate = "Position.Deactivate";
    public const string Delete = "Position.Delete";
    public const string AddLaborRole = "Position.AddLaborRole";
    public const string RemoveLaborRole = "Position.RemoveLaborRole";
}

public static class OrganizationUnitTypePermissions
{
    public const string Read = "OrganizationUnitType.Read";
    public const string Create = "OrganizationUnitType.Create";
    public const string UpdateAttributes = "OrganizationUnitType.UpdateAttributes";
    public const string Activate = "OrganizationUnitType.Activate";
    public const string Deactivate = "OrganizationUnitType.Deactivate";
    public const string Delete = "OrganizationUnitType.Delete";
}

public static class CompanyPermissions
{
    public const string Read = "Company.Read";
    public const string UpdateAttributes = "Company.UpdateAttributes";
}

public static class BusinessProcessPermissions
{
    public const string Read = "BusinessProcess.Read";
    public const string Create = "BusinessProcess.Create";
    public const string UpdateAttributes = "BusinessProcess.UpdateAttributes";
    public const string Activate = "BusinessProcess.Activate";
    public const string Deactivate = "BusinessProcess.Deactivate";
    public const string Delete = "BusinessProcess.Delete";
}

public static class CostCenterPermissions
{
    public const string Read = "CostCenter.Read";
    public const string Create = "CostCenter.Create";
    public const string UpdateAttributes = "CostCenter.UpdateAttributes";
    public const string Activate = "CostCenter.Activate";
    public const string Deactivate = "CostCenter.Deactivate";
    public const string Delete = "CostCenter.Delete";
    public const string ChangeMembershipAction = "UpdateMembership";
    public const string UpdateMembership = "CostCenter." + ChangeMembershipAction;
}

public static class OrganizationUnitPermissions
{
    public const string Read = "OrganizationUnit.Read";
    public const string Create = "OrganizationUnit.Create";
    public const string UpdateAttributes = "OrganizationUnit.UpdateAttributes";
    public const string Activate = "OrganizationUnit.Activate";
    public const string Deactivate = "OrganizationUnit.Deactivate";
    public const string Delete = "OrganizationUnit.Delete";
    public const string Move = "OrganizationUnit.Move";
    public const string AddPosition = "OrganizationUnit.AddPosition";
    public const string RemovePosition = "OrganizationUnit.RemovePosition";
    public const string AddContextualLaborRole = "OrganizationUnit.AddContextualLaborRole";
    public const string RemoveContextualLaborRole = "OrganizationUnit.RemoveContextualLaborRole";
}

public static class LaborRolePermissions
{
    public const string Read = "LaborRole.Read";
    public const string Create = "LaborRole.Create";
    public const string UpdateAttributes = "LaborRole.UpdateAttributes";
    public const string Activate = "LaborRole.Activate";
    public const string Deactivate = "LaborRole.Deactivate";
    public const string Delete = "LaborRole.Delete";
    public const string ChangeTechnicalComposition = "LaborRole.ChangeTechnicalComposition";
}

public static class PersonPermissions
{
    public const string Read = "Person.Read";
    public const string Create = "Person.Create";
    public const string UpdateAttributes = "Person.UpdateAttributes";
    public const string Activate = "Person.Activate";
    public const string Deactivate = "Person.Deactivate";
    public const string Delete = "Person.Delete";
    public const string AddAdditionalLaborRole = "Person.AddAdditionalLaborRole";
    public const string RemoveAdditionalLaborRole = "Person.RemoveAdditionalLaborRole";
    public const string AssignOrganizationalPosition = "Person.AssignOrganizationalPosition";
    public const string MoveOrganizationalPosition = "Person.MoveOrganizationalPosition";
    public const string RemoveOrganizationalAssignment = "Person.RemoveOrganizationalAssignment";
    public const string UpdatePrimaryOrganizationalPosition = "Person.UpdatePrimaryOrganizationalPosition";
    public const string CancelOrganizationalSchedule = "Person.CancelOrganizationalSchedule";
    public const string SynchronizeAccess = "Person.SynchronizeAccess";
    public const string ManageAccessExclusions = "Person.ManageAccessExclusions";
}

public static class ResourcePermissionCatalog
{
    private static readonly HashSet<string> RetiredPermissionKeys = new(StringComparer.Ordinal)
    {
        "CertificationEvidencePackage.Read", "CertificationEvidencePackage.Generate", "NotificationAdministration.Read",
        "Position.SynchronizeAccess", "TechnicalRole.SynchronizeAccess", "Configuration.ReadRawParameters",
        "SecurityAdministration.ManagePrivilegedAccess",
        "CertificationCampaignRun.RunDirect",
        "Approval.DecideAccess", "Approval.DecideModel", "NotificationAdministration.ReadApprovers",
        "ActionGovernancePolicy.ManageSettings", "ChangeTask.ExtendAgileExpiration"
    };

    private static readonly HashSet<string> HiddenRoleEditorKeys = new(StringComparer.Ordinal)
    {
        AccessReconciliationPermissions.Read, AccessReconciliationPermissions.Run,
        CertificationCampaignRunPermissions.GrantExceptions,
        AccessPolicyExceptionPermissions.Grant, AccessPolicyExceptionPermissions.UpdateAttributes, AccessPolicyExceptionPermissions.ExtendValidity,
        ConnectorPermissions.TestConnection, ConnectorPermissions.ExecuteRead, ConnectorPermissions.ReadRawSnapshots,
        DashboardPermissions.ReadInventories, DashboardPermissions.ReadAdvanced,
        "ReportDefinition.Create", "ReportDefinition.UpdateAttributes", "ReportDefinition.Activate",
        "ReportDefinition.Deactivate", "ReportDefinition.Delete"
    };

    private static readonly HashSet<string> MigratedResources = new(StringComparer.Ordinal)
    {
        "ReportCenter", nameof(ReportRun), nameof(ReportDefinition),
        nameof(Position), nameof(OrganizationUnitType), nameof(Company), nameof(BusinessProcess), nameof(CostCenter),
        nameof(OrganizationUnit), nameof(LaborRole),
        nameof(AgileTribe), nameof(AgileSquad), nameof(AgileChapter), nameof(AgileGuild), nameof(AgileRole),
        nameof(BusinessApplication), nameof(Connector), nameof(TechnicalConnection), nameof(Account),
        nameof(TechnicalPlatform), nameof(TechnicalRole), nameof(TechnicalPermission),
        nameof(ActionGovernancePolicy), nameof(AccessGovernancePolicy), "ChangeTask", "Approval",
        nameof(AccessDeviation), "AccessOperation", "Worker", nameof(AccessPolicyException), "AccessReconciliation",
        nameof(CertificationCampaign), nameof(CertificationCampaignRun), nameof(ScheduledJob),
        "MatrixGroup", "MatrixTemplate", "SecurityMatrix", "MatrixImport", "SoDRule", "SoDViolation", "SysUser", "SysGroup", "SysRole", "SecurityAdministration", "Configuration", "NotificationAdministration", "Dashboard", "AuditLog"
    };
    private static readonly HashSet<string> IdentityPermissions = new(StringComparer.Ordinal)
    {
        PersonPermissions.Read,
        PersonPermissions.Create,
        PersonPermissions.UpdateAttributes,
        PersonPermissions.Activate,
        PersonPermissions.Deactivate,
        PersonPermissions.Delete,
        PersonPermissions.AddAdditionalLaborRole,
        PersonPermissions.RemoveAdditionalLaborRole,
        PersonPermissions.AssignOrganizationalPosition,
        PersonPermissions.MoveOrganizationalPosition,
        PersonPermissions.RemoveOrganizationalAssignment,
        PersonPermissions.UpdatePrimaryOrganizationalPosition,
        PersonPermissions.CancelOrganizationalSchedule,
        PersonPermissions.SynchronizeAccess,
        PersonPermissions.ManageAccessExclusions,
        "Person.AssignAgileRoleInTribe",
        "Person.ExtendAgileAssignmentInTribe",
        "Person.RemoveAgileAssignmentInTribe",
        "Person.AssignAgileRoleInSquad",
        "Person.ExtendAgileAssignmentInSquad",
        "Person.RemoveAgileAssignmentInSquad",
        "Person.AssignAgileRoleInChapter",
        "Person.ExtendAgileAssignmentInChapter",
        "Person.RemoveAgileAssignmentInChapter",
        "Person.AssignAgileRoleInGuild",
        "Person.ExtendAgileAssignmentInGuild",
        "Person.RemoveAgileAssignmentInGuild",
    };

    public static IReadOnlyList<ResourcePermissionDefinition> All { get; } =
        ModelBusinessActionCatalog.All
            .Where(action => action.PolicyEntityType != nameof(Company) || action.PolicyOperationType != ExecutionOperationTypes.Create)
            .GroupBy(action => Key(action.PolicyEntityType, action.PolicyOperationType), StringComparer.Ordinal)
            .Select(actions =>
            {
                var action = actions.FirstOrDefault(entry =>
                    entry.EntityType == entry.PolicyEntityType && entry.OperationType == entry.PolicyOperationType)
                    ?? actions.First();
                var key = actions.Key;
                if (action.PolicyEntityType == nameof(Person))
                {
                    foreach (var kind in new[] { "Tribe", "Squad", "Chapter", "Guild" })
                    {
                        var label = key == $"Person.AssignAgileRoleIn{kind}" ? "Asignar Rol Agile a una Identidad"
                            : key == $"Person.ExtendAgileAssignmentIn{kind}" ? "Ampliar vigencia de una asignación"
                            : key == $"Person.RemoveAgileAssignmentIn{kind}" ? "Retirar una asignación" : null;
                        if (label is not null) return new ResourcePermissionDefinition(key, kind, label) { GroupKey = $"Agile{kind}" };
                    }
                }
                return new ResourcePermissionDefinition(key, action.EntityLabel, action.OperationLabel);
            })
            .Append(new(PositionPermissions.Read, "Posición laboral", "Consultar"))
            .Append(new(OrganizationUnitTypePermissions.Read, "Tipo de Unidad Organizativa", "Consultar"))
            .Append(new(CompanyPermissions.Read, "Empresa", "Consultar"))
            .Append(new(BusinessProcessPermissions.Read, "Proceso de negocio", "Consultar"))
            .Append(new(CostCenterPermissions.Read, "Centro de costo", "Consultar"))
            .Append(new(CostCenterPermissions.UpdateMembership, "Centro de costo", "Cambiar Identidades asignadas"))
            .Append(new(OrganizationUnitPermissions.Read, "Unidad organizativa", "Consultar"))
            .Append(new(LaborRolePermissions.Read, "Rol laboral", "Consultar"))
            .Append(new(PersonPermissions.Read, "Identidad", "Consultar"))
            .Append(new(PersonPermissions.ManageAccessExclusions, "Identidad", "Administrar exclusiones de acceso"))
            .Append(new(AgileTribePermissions.Read, "Tribe", "Consultar"))
            .Append(new(AgileSquadPermissions.Read, "Squad", "Consultar"))
            .Append(new(AgileTribePermissions.UpdateValidity, "Tribe", "Modificar vigencia"))
            .Append(new(AgileSquadPermissions.UpdateValidity, "Squad", "Modificar vigencia"))
            .Append(new(AgileChapterPermissions.Read, "Chapter", "Consultar"))
            .Append(new(AgileGuildPermissions.Read, "Guild", "Consultar"))
            .Append(new(AgileRolePermissions.Read, "Rol Agile", "Consultar"))
            .Append(new(BusinessApplicationPermissions.Read, "Aplicación", "Consultar"))
            .Append(new(AccountPermissions.Read, "Cuenta", "Consultar"))
            .Append(new(ConnectorPermissions.Read, "Conector", "Consultar"))
            .Append(new(TechnicalConnectionPermissions.UpdateAuthenticationConnection, "Conexión técnica", "Modificar la conexión usada para autenticar"))
            .Append(new(TechnicalConnectionPermissions.Read, "Conexión técnica", "Consultar"))
            .Append(new(TechnicalPlatformPermissions.Read, "Plataforma técnica", "Consultar"))
            .Append(new(TechnicalRolePermissions.Read, "Rol Técnico", "Consultar"))
            .Append(new(TechnicalRolePermissions.ConfigureOperations, "Rol Técnico", "Configurar operaciones"))
            .Append(new(TechnicalPermissionPermissions.Read, "Permiso Técnico", "Consultar"))
            .Append(new(TechnicalPermissionPermissions.ConfigureOperations, "Permiso Técnico", "Configurar operaciones"))
            .Append(new(ActionGovernancePolicyPermissions.Read, "Política de cambio", "Consultar"))
            .Append(new ResourcePermissionDefinition(ActionGovernancePolicyPermissions.ManageAgileExpiration, "Configuración del sistema", "Configurar vencimientos Agile") { GroupKey = "Configuration" })
            .Append(new(AccessGovernancePolicyPermissions.Read, "Política de acceso", "Consultar"))
            .Append(new(ChangeTaskPermissions.Read, "Tareas de cambios", "Consultar"))
            .Append(new(ChangeTaskPermissions.Dispatch, "Tareas de cambios", "Despachar o programar"))
            .Append(new(ChangeTaskPermissions.RetryDispatch, "Tareas de cambios", "Reintentar despacho"))
            .Append(new(ChangeTaskPermissions.Withdraw, "Tareas de cambios", "Retirar propuesta"))
            .Append(new ResourcePermissionDefinition(ChangeTaskPermissions.AcknowledgeAgileExpiration, "Vencimientos Agile", "Registrar acuse de vencimiento") { GroupKey = "AgileExpiration" })
            .Append(new(AccountPermissions.ReadRecipients, "Cuenta", "Consultar cuentas receptoras"))
            .Append(new(AccountPermissions.ManageRecipients, "Cuenta", "Cambiar cuentas receptoras"))
            .Append(new(AccountPermissions.ReadDiscovery, "Cuenta", "Consultar descubrimiento de cuentas"))
            .Append(new(AccountPermissions.PreviewDiscovery, "Cuenta", "Probar descubrimiento externo"))
            .Append(new(AccountPermissions.ResolveDiscoveryOwnership, "Cuenta", "Resolver titularidad en descubrimiento"))
            .Append(new(AccountPermissions.EvaluateNamePolicy, "Cuenta", "Probar política de nombres"))
            .Append(new(ConnectorPermissions.ConfigureOperations, "Conector", "Configurar operaciones"))
            .Append(new(ConnectorPermissions.TestConnection, "Conector", "Probar conexión"))
            .Append(new(ConnectorPermissions.PreviewData, "Conector", "Previsualizar datos"))
            .Append(new(ConnectorPermissions.ExecuteRead, "Conector", "Ejecutar lectura"))
            .Append(new(ConnectorPermissions.ReadExecutionDetails, "Conector", "Consultar trazas de ejecución"))
            .Append(new(ConnectorPermissions.ReadRawSnapshots, "Conector", "Consultar capturas originales"))
            .Append(new(WorkerPermissions.Read, "Worker", "Consultar trabajos"))
            .Append(new(WorkerPermissions.ReadLogs, "Worker", "Consultar registros"))
            .Append(new(WorkerPermissions.ReadMetrics, "Worker", "Consultar métricas"))
            .Append(new(WorkerPermissions.ReadSettings, "Worker", "Consultar configuración y control"))
            .Append(new(WorkerPermissions.UpdateSettings, "Worker", "Editar configuración"))
            .Append(new(WorkerPermissions.ControlQueue, "Worker", "Pausar, reanudar o recargar el procesamiento"))
            .Append(new(WorkerPermissions.RestartService, "Worker", "Reiniciar o detener el servicio"))
            .Append(new(WorkerPermissions.RunDiagnostics, "Worker", "Ejecutar diagnóstico"))
            .Append(new(WorkerPermissions.ReportProgress, "Worker", "Registrar avance"))
            .Append(new(WorkerPermissions.Observe, "Worker", "Solicitar observación"))
            .Append(new(WorkerPermissions.Retry, "Worker", "Reintentar trabajos"))
            .Append(new(WorkerPermissions.Pause, "Worker", "Pausar trabajos"))
            .Append(new(WorkerPermissions.Resume, "Worker", "Reanudar trabajos"))
            .Append(new(WorkerPermissions.Cancel, "Worker", "Cancelar trabajos"))
            .Append(new(WorkerPermissions.ResolveOutcome, "Worker", "Resolver resultado externo"))
            .Append(new(WorkerPermissions.CloseAdministrative, "Worker", "Cerrar trabajos administrativamente"))
            .Append(new(WorkerPermissions.RecoverOperability, "Worker", "Recuperar operabilidad"))
            .Append(new(AccessDeviationPermissions.Read, "Desvío de acceso", "Consultar"))
            .Append(new(AccessDeviationPermissions.Assign, "Desvío de acceso", "Asignar responsable"))
            .Append(new(AccessDeviationPermissions.ResolveRecipient, "Desvío de acceso", "Resolver cuenta receptora"))
            .Append(new(AccessOperationPermissions.ReceiveMissingReasonAlerts, "Operación de acceso", "Recibir avisos de remediaciones sin motivo con prioridad"))
            .Append(new(AccessOperationPermissions.Dispatch, "Operación de acceso", "Despachar o programar"))
            .Append(new(AccessOperationPermissions.RetryDispatch, "Operación de acceso", "Reintentar despacho"))
            .Append(new(AccessOperationPermissions.Execute, "Operación de acceso", "Operar remediación"))
            .Append(new(AccessOperationPermissions.Verify, "Operación de acceso", "Verificar o completar manualmente"))
            .Append(new(AccessOperationPermissions.RequestException, "Operación de acceso", "Solicitar excepción"))
            .Append(new(AccessOperationPermissions.Review, "Operación de acceso", "Registrar revisión sin cambio técnico"))
            .Append(new(AccessPolicyExceptionPermissions.Read, "Excepción de acceso", "Consultar"))
            .Append(new(AccessReconciliationPermissions.Read, "Reconciliación de accesos", "Consultar"))
            .Append(new(AccessReconciliationPermissions.Run, "Reconciliación de accesos", "Ejecutar"))
            .Append(new(AccessOperationPermissions.ReadEvidence, "Operación de acceso", "Consultar evidencia"))
            .Append(new(AccessOperationPermissions.ReadHistory, "Operación de acceso", "Consultar remediaciones automáticas"))
            .Append(new(CertificationCampaignPermissions.ManageAcrossCompanies, "Campaña de certificación", "Gestionar campañas de otras empresas"))
            .Append(new(CertificationCampaignPermissions.ManageWithinCompany, "Campaña de certificación", "Gestionar campañas de otros responsables de la propia empresa"))
            .Append(new(CertificationCampaignPermissions.ReadAcrossCompanies, "Campaña de certificación", "Consultar campañas y ejecuciones de otras empresas"))
            .Append(new(CertificationCampaignPermissions.Read, "Campaña de certificación", "Consultar"))
            .Append(new(CertificationCampaignPermissions.Preview, "Campaña de certificación", "Previsualizar alcance"))
            .Append(new(CertificationCampaignPermissions.ReadRawCatalog, "Campaña de certificación", "Consultar catálogos técnicos"))
            .Append(new(CertificationCampaignRunPermissions.VerifyOtherVerifiers, "Ejecución de certificación", "Verificar sin ser la Identidad verificadora asignada"))
            .Append(new(CertificationCampaignRunPermissions.AnnotateOtherVerifiers, "Ejecución de certificación", "Anotar resultados sin ser la Identidad verificadora asignada"))
            .Append(new(CertificationCampaignRunPermissions.Read, "Ejecución de certificación", "Consultar"))
            .Append(new(CertificationCampaignRunPermissions.Pause, "Ejecución de certificación", "Pausar"))
            .Append(new(CertificationCampaignRunPermissions.Resume, "Ejecución de certificación", "Reanudar"))
            .Append(new(CertificationCampaignRunPermissions.Cancel, "Ejecución de certificación", "Cancelar"))
            .Append(new(CertificationCampaignRunPermissions.Verify, "Ejecución de certificación", "Verificar"))
            .Append(new(CertificationCampaignRunPermissions.ExecuteAgain, "Ejecución de certificación", "Ejecutar otra vez"))
            .Append(new(CertificationCampaignRunPermissions.RetryFailedSources, "Ejecución de certificación", "Reintentar fuentes fallidas"))
            .Append(new(CertificationCampaignRunPermissions.Remediate, "Ejecución de certificación", "Remediar por lote"))
            .Append(new(CertificationCampaignRunPermissions.GrantExceptions, "Ejecución de certificación", "Solicitar excepciones por lote"))
            .Append(new(CertificationCampaignRunPermissions.Annotate, "Ejecución de certificación", "Anotar resultados"))
            .Append(new(CertificationCampaignRunPermissions.ExportPdf, "Ejecución de certificación", "Exportar a PDF"))
            .Append(new(ScheduledJobPermissions.Read, "Proceso programado", "Consultar"))
            .Append(new(ScheduledJobPermissions.ControlQueue, "Proceso programado", "Pausar o reanudar la cola"))
            .Append(new(MatrixGroupPermissions.Read, "Grupo de Matriz", "Consultar"))
            .Append(new(MatrixTemplatePermissions.Read, "Plantilla de Matriz", "Consultar"))
            .Append(new(MatrixTemplatePermissions.UpdateFields, "Plantilla de Matriz", "Modificar campos"))
            .Append(new(SecurityMatrixPermissions.Read, "Matriz de Seguridad", "Consultar"))
            .Append(new(SecurityMatrixPermissions.CreateVersion, "Matriz de Seguridad", "Crear versión"))
            .Append(new(SecurityMatrixPermissions.SubmitVersion, "Matriz de Seguridad", "Solicitar aprobación de versión"))
            .Append(new(SecurityMatrixPermissions.DecideVersion, "Matriz de Seguridad", "Decidir versión"))
            .Append(new(SecurityMatrixPermissions.ExportCsv, "Matriz de Seguridad", "Exportar CSV"))
            .Append(new(SecurityMatrixPermissions.DownloadOriginal, "Matriz de Seguridad", "Descargar archivo original"))
            .Append(new(MatrixImportPermissions.Read, "Importación de Matriz", "Consultar"))
            .Append(new(MatrixImportPermissions.Prepare, "Importación de Matriz", "Preparar y validar"))
            .Append(new(MatrixImportPermissions.Commit, "Importación de Matriz", "Confirmar importación"))
            .Append(new(MatrixImportPermissions.Cancel, "Importación de Matriz", "Cancelar importación"))
            .Append(new(MatrixImportPermissions.DownloadSource, "Importación de Matriz", "Descargar archivos de importación"))
            .Append(new(SoDRulePermissions.Read, "Regla de segregación de funciones", "Consultar"))
            .Append(new(SoDViolationPermissions.Read, "Conflicto SoD", "Consultar"))
            .Append(new(SoDViolationPermissions.Scan, "Conflicto SoD", "Evaluar"))
            .Append(new(SysUserPermissions.Read, "Usuario del Sistema", "Consultar"))
            .Append(new(SysUserPermissions.UpdateAuthentication, "Usuario del Sistema", "Administrar autenticación"))
            .Append(new(SysGroupPermissions.Read, "Grupo de acceso del Sistema", "Consultar"))
            .Append(new(SysRolePermissions.Read, "Rol de acceso del Sistema", "Consultar"))
            .Append(new(ConfigurationPermissions.VerifyInstallerConnectivity, "Configuración del sistema", "Verificar conectividad del instalador"))
            .Append(new(ConfigurationPermissions.Read, "Configuración del sistema", "Consultar"))
            .Append(new(ConfigurationPermissions.UpdateGeneral, "Configuración del sistema", "Modificar opciones generales"))
            .Append(new(ConfigurationPermissions.ManageDirectory, "Configuración del sistema", "Administrar acceso y directorio"))
            .Append(new(ConfigurationPermissions.ManageMail, "Configuración del sistema", "Administrar correo y plantillas"))
            .Append(new(ConfigurationPermissions.ManageGovernance, "Configuración del sistema", "Configurar gobierno de cambios y accesos"))
            .Append(new(ConfigurationPermissions.ManageTestData, "Configuración del sistema", "Administrar datos de prueba"))
            .Append(new(ConfigurationPermissions.ResetDatabase, "Configuración del sistema", "Vaciar base de desarrollo"))
            .Append(new ResourcePermissionDefinition(NotificationAdministrationPermissions.ManageSettings, "Configuración del sistema", "Administrar notificaciones") { GroupKey = "Configuration" })
            .Append(new(DashboardPermissions.ReadExecutive, "Tablero", "Consultar tablero ejecutivo"))
            .Append(new(DashboardPermissions.ReadInventories, "Tablero", "Consultar indicadores de inventario"))
            .Append(new(DashboardPermissions.ReadAdvanced, "Tablero", "Consultar tableros avanzados"))
            .Append(new(AuditLogPermissions.Read, "Auditoría", "Consultar actividad"))
            .Append(new(AuditLogPermissions.ReadDetails, "Auditoría", "Consultar detalle de cambios"))
            .Append(new(AuditLogPermissions.ReadTechnical, "Auditoría", "Consultar eventos técnicos"))
            .Append(new(AuditLogPermissions.Export, "Auditoría", "Exportar"))
            .Append(new(ReportCenterPermissions.Read, "Centro de reportes", "Consultar"))
            .Append(new(ReportCenterPermissions.Export, "Centro de reportes", "Exportar"))
            .Append(new(ReportRunPermissions.Read, "Historial de exportaciones", "Consultar"))
            .Append(new(ReportRunPermissions.Download, "Historial de exportaciones", "Abrir archivos"))
            .Append(new(ReportDefinitionPermissions.Read, "Definición de reporte", "Consultar"))
            .OrderBy(permission => permission.Key, StringComparer.Ordinal)
            .ToArray();

    public static IReadOnlyList<ResourcePermissionDefinition> Assignable { get; } = All
        .Where(permission => MigratedResources.Contains(permission.Key.Split('.')[0]) || IdentityPermissions.Contains(permission.Key))
        .Where(permission => !IsUnavailablePermission(permission.Key))
        .ToArray();

    public static IReadOnlyList<ResourcePermissionDefinition> RoleEditorOptions { get; } = Assignable
        .Where(permission => !HiddenRoleEditorKeys.Contains(permission.Key))
        .ToArray();

    private static readonly HashSet<string> AssignableKeys = Assignable.Select(permission => permission.Key)
        .ToHashSet(StringComparer.Ordinal);

    public static string Key(string resource, string action) => $"{resource}.{action}";

    public static bool IsAssignable(string key) => AssignableKeys.Contains(key);

    public static bool IsUnavailablePermission(string key) =>
        RetiredPermissionKeys.Contains(key) || UnavailableModelResources.ContainsPermission(key);

    public static bool IsValidSelection(IReadOnlyCollection<string> keys) =>
        keys.Count <= AssignableKeys.Count
        && keys.All(IsAssignable)
        && keys.Distinct(StringComparer.Ordinal).Count() == keys.Count;

    private static readonly IReadOnlyList<string> CatalogReadPermissions = Assignable
        .Where(permission => permission.Key.EndsWith(".Read", StringComparison.Ordinal)
                && permission.Key is not (SysUserPermissions.Read or SysRolePermissions.Read
                    or SysGroupPermissions.Read or MatrixImportPermissions.Read or SoDViolationPermissions.Read
                    or ConfigurationPermissions.Read or AuditLogPermissions.Read
                    or ReportDefinitionPermissions.Read)
            || permission.Key is CertificationCampaignRunPermissions.Verify or CertificationCampaignRunPermissions.ExportPdf
                or SecurityMatrixPermissions.ExportCsv or DashboardPermissions.ReadExecutive
                or ReportCenterPermissions.Export or ReportRunPermissions.Download
                or WorkerPermissions.ReadLogs or WorkerPermissions.ReadMetrics
                or AccessOperationPermissions.ReadEvidence or AccessOperationPermissions.ReadHistory)
        .Select(permission => permission.Key).ToArray();

    private static readonly string[] CertificationAuthorPermissions =
    [
        CertificationCampaignPermissions.Preview,
        CertificationCampaignPermissions.Create,
        CertificationCampaignPermissions.UpdateAttributes,
        CertificationCampaignPermissions.RunManually,
        CertificationCampaignPermissions.Schedule,
        CertificationCampaignPermissions.CancelSchedule,
        CertificationCampaignPermissions.PauseSchedule,
        CertificationCampaignPermissions.ResumeSchedule,
        CertificationCampaignRunPermissions.Pause,
        CertificationCampaignRunPermissions.Resume,
        CertificationCampaignRunPermissions.Cancel,
        CertificationCampaignRunPermissions.Annotate,
    ];

    private static readonly HashSet<string> SuperAdministratorPermissions = new(StringComparer.Ordinal)
    {
        SysUserPermissions.Read,
        SysUserPermissions.Create,
        SysUserPermissions.UpdateAttributes,
        SysUserPermissions.Activate,
        SysUserPermissions.Deactivate,
        SysUserPermissions.Delete,
        SysUserPermissions.UpdateAuthentication,
        SysUserPermissions.UpdateSystemAssignments,
        SysGroupPermissions.Create,
        SysGroupPermissions.UpdateAttributes,
        SysGroupPermissions.Activate,
        SysGroupPermissions.Deactivate,
        SysGroupPermissions.Delete,
        SysGroupPermissions.UpdateSystemRoles,
        SysRolePermissions.Read,
        SysRolePermissions.Create,
        SysRolePermissions.UpdateAttributes,
        SysRolePermissions.Activate,
        SysRolePermissions.Deactivate,
        SysRolePermissions.Delete,
        SysRolePermissions.UpdateSystemPermissions,
        ConfigurationPermissions.ManageDirectory,
        ConfigurationPermissions.ManageGovernance,
        ConfigurationPermissions.ResetDatabase,
        ConfigurationPermissions.VerifyInstallerConnectivity,
        NotificationAdministrationPermissions.ManageSettings,
    };

    public static IReadOnlyCollection<string> InitialPermissions(string roleCode) => roleCode.ToUpperInvariant() switch
    {
        SysRoleCodes.SuperAdministrator => Assignable.Select(permission => permission.Key)
            .Where(key => key != AccessOperationPermissions.ReceiveMissingReasonAlerts).ToArray(),
        SysRoleCodes.IamAdministrator => Assignable.Select(permission => permission.Key)
            .Where(key => !key.StartsWith("ActionGovernancePolicy.", StringComparison.Ordinal)
                || key == ActionGovernancePolicyPermissions.Read)
            .Where(key => !SuperAdministratorPermissions.Contains(key)
                && key != AccessOperationPermissions.ReceiveMissingReasonAlerts).ToArray(),
        SysRoleCodes.ConnectorOperator => [.. CatalogReadPermissions, ConnectorPermissions.TestConnection,
            ConnectorPermissions.PreviewData, ConnectorPermissions.ExecuteRead, ConnectorPermissions.ReadExecutionDetails, AccessReconciliationPermissions.Run],
        SysRoleCodes.Remediator => [.. CatalogReadPermissions,
            AccessOperationPermissions.ReceiveMissingReasonAlerts,
            AccessDeviationPermissions.Grant, AccessDeviationPermissions.Revoke, AccessOperationPermissions.Review,
            AccessDeviationPermissions.ResolveRecipient, AccessOperationPermissions.Dispatch, AccessOperationPermissions.RetryDispatch,
            AccessOperationPermissions.Execute, AccessOperationPermissions.Verify, AccessOperationPermissions.RequestException],
        SysRoleCodes.Certifier => [.. CatalogReadPermissions, .. CertificationAuthorPermissions,
            AccessDeviationPermissions.Grant, AccessDeviationPermissions.Revoke, AccessOperationPermissions.Review,
            AccessDeviationPermissions.Assign, AccessDeviationPermissions.MarkFalsePositive, AccessDeviationPermissions.AcceptRisk,
            AccessDeviationPermissions.ResolveRecipient, AccessOperationPermissions.Verify, AccessOperationPermissions.RequestException],
        SysRoleCodes.Auditor => [.. CatalogReadPermissions,
            AuditLogPermissions.Read, AuditLogPermissions.ReadDetails,
            AuditLogPermissions.ReadTechnical, AuditLogPermissions.Export, AccessDeviationPermissions.Assign, AccessDeviationPermissions.MarkFalsePositive,
            AccessDeviationPermissions.AcceptRisk, AccessOperationPermissions.RequestException],
        SysRoleCodes.ApplicationOwner => [.. CatalogReadPermissions, .. CertificationAuthorPermissions],
        SysRoleCodes.AreaManager => [.. CatalogReadPermissions, .. CertificationAuthorPermissions,
            CertificationCampaignPermissions.ManageWithinCompany],
        SysRoleCodes.ReadOnlyUser => CatalogReadPermissions.ToArray(),
        _ => []
    };
}
