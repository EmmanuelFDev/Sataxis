using SATAxis.Application.Auth;
namespace SATAxis.Application.Operations;

public sealed record ReportRunPresentation(
    string ReportName,
    string EntityType,
    string EntityLabel);

/// <summary>
/// Presentación funcional y ámbito de entidad de cada tipo de reporte.
/// El código técnico se conserva como contrato; este catálogo evita exponerlo como nombre visible.
/// </summary>
public static class ReportRunPresentationCatalog
{
    private static readonly IReadOnlyDictionary<string, ReportRunPresentation> Entries =
        new Dictionary<string, ReportRunPresentation>(StringComparer.OrdinalIgnoreCase)
        {
            ["APPROVAL_HISTORY"] = Item("Solicitudes de aprobación", "ApprovalRequest", "Solicitud de aprobación"),
            ["AUD_LOGIN"] = Item("Auditoría de login y sesiones", "AuditLog", "Evento de auditoría"),
            ["AUD_ACTIVITY"] = Item("Auditoría de actividad", "AuditLog", "Evento de auditoría"),
            ["LOAD_EVENTS"] = Item("Eventos de carga y conectores", "Connector", "Conector"),
            ["PLATFORM_CHANGE_EVIDENCE"] = Item("Cambios ejecutados y evidencia de plataforma", "TechnicalPlatform", "Plataforma técnica"),
            ["CERT_CAMPAIGN_RESULTS"] = Item("Resultados de campañas de certificación", "CertificationCampaign", "Campaña de certificación"),
            ["CERT_RUN_DETAIL"] = Item("Detalle completo de certificación", "CertificationCampaign", "Campaña de certificación"),
            ["CERT_DEVIATIONS"] = Item("Desvíos detectados en certificación", "AccessDeviation", "Desvío de acceso"),
            ["RMD_REMEDIATIONS"] = Item("Remediaciones y seguimiento", "AccessRemediationTask", "Tarea de remediación de acceso"),
            ["ORG_PERSONNEL_BY_POSITION"] = Item("Personal por puesto y rol laboral", "Position", "Posición laboral"),
            ["LIST_PERSONS"] = Item("Listado de Identidades", "Person", "Identidad"),
            ["LIST_APPLICATIONS"] = Item("Listado de Aplicaciones", "BusinessApplication", "Aplicación"),
            ["LIST_AGILE_TRIBES"] = Item("Listado de Tribes", "AgileTribe", "Tribe"),
            ["LIST_AGILE_SQUADS"] = Item("Listado de Squads", "AgileSquad", "Squad"),
            ["LIST_AGILE_CHAPTERS"] = Item("Listado de Chapters", "AgileChapter", "Chapter"),
            ["LIST_AGILE_GUILDS"] = Item("Listado de Guilds", "AgileGuild", "Guild"),
            ["LIST_AGILE_ROLES"] = Item("Listado de Roles Agile", "AgileRole", "Rol Agile"),
            ["LIST_AGILE_ROLE_CONFIGURATIONS"] = Item("Listado de Configuraciones de Roles Agile", "AgileStructureRoleConfiguration", "Configuración de Rol Agile"),
            ["LIST_AGILE_OVERVIEW"] = Item("Listado de Vista Agile", "AgileStructure", "Organización Agile"),
            ["LIST_ORGANIZATION_UNITS"] = Item("Listado de Unidades organizativas", "OrganizationUnit", "Unidad organizativa"),
            ["LIST_ORGANIZATION_UNIT_TYPES"] = Item("Listado de Tipos de unidad", "OrganizationUnitType", "Tipo de unidad organizativa"),
            ["LIST_BUSINESS_PROCESSES"] = Item("Listado de Procesos de negocio", "BusinessProcess", "Proceso de negocio"),
            ["LIST_COST_CENTERS"] = Item("Listado de Centros de costo", "CostCenter", "Centro de costo"),
            ["LIST_POSITIONS"] = Item("Listado de Posiciones laborales", "Position", "Posición laboral"),
            ["LIST_LABOR_ROLES"] = Item("Listado de Roles laborales", "LaborRole", "Rol laboral"),
            ["LIST_TECHNICAL_PLATFORMS"] = Item("Listado de Plataformas técnicas", "TechnicalPlatform", "Plataforma técnica"),
            ["LIST_TECHNICAL_ROLES"] = Item("Listado de Roles técnicos", "TechnicalRole", "Rol técnico"),
            ["LIST_TECHNICAL_PERMISSIONS"] = Item("Listado de Permisos técnicos", "TechnicalPermission", "Permiso técnico"),
            ["LIST_ACCOUNTS"] = Item("Listado de Cuentas", "Account", "Cuenta"),
            ["LIST_TECHNICAL_CONNECTIONS"] = Item("Listado de Conexiones técnicas", "TechnicalConnection", "Conexión técnica"),
            ["LIST_CONNECTORS"] = Item("Listado de Conectores", "Connector", "Conector"),
            ["LIST_SYS_USERS"] = Item("Listado de Usuarios del sistema", "SysUser", "Usuario del sistema"),
            ["LIST_SYS_GROUPS"] = Item("Listado de Grupos de acceso del sistema", "SysGroup", "Grupo de acceso del sistema"),
            ["LIST_SYS_ROLES"] = Item("Listado de Roles de acceso del sistema", "SysRole", "Rol de acceso del sistema"),
            ["LIST_ACCESS_CHANGE_TASKS"] = Item("Listado de Tareas de cambios de modelo", "AccessChangeTask", "Tarea de cambio de modelo"),
            ["LIST_ACCESS_REMEDIATION_TASKS"] = Item("Listado de Tareas de cambios de acceso", "AccessRemediationTask", "Tarea de remediación de acceso"),
            ["LIST_ACTION_GOVERNANCE_POLICIES"] = Item("Listado de Políticas de gobierno de cambios", "ActionGovernancePolicy", "Política de gobierno de cambios"),
            ["LIST_ACCESS_GOVERNANCE_POLICIES"] = Item("Listado de Políticas de gobierno de accesos", "AccessGovernancePolicy", "Política de gobierno de accesos"),
            ["LIST_CERTIFICATION_CAMPAIGNS"] = Item("Listado de Procesos de certificación", "CertificationCampaign", "Campaña de certificación"),
            ["LIST_CERTIFICATION_RUNS"] = Item("Listado de Campañas ejecutadas", "CertificationCampaignRun", "Ejecución de campaña"),
            ["LIST_ACCESS_DEVIATIONS"] = Item("Listado de Desvíos detectados", "AccessDeviation", "Desvío de acceso"),
            ["LIST_ACCESS_POLICY_EXCEPTIONS"] = Item("Listado de Excepciones de acceso", "AccessPolicyException", "Excepción de acceso"),
            ["ORG_STRUCTURE"] = Item("Estructura organizativa", "OrganizationUnit", "Unidad organizativa"),
            ["ACCESS_BY_PERSON"] = Item("Accesos por identidad", "Person", "Identidad"),
            ["ACCESS_BY_TECHNICAL_PLATFORM"] = Item("Accesos por Plataforma Técnica", "TechnicalPlatform", "Plataforma técnica"),
            ["EXPECTED_MODEL"] = Item("Modelo esperado de acceso", "Person", "Identidad"),
            ["SOD_CONFLICTS"] = Item("Conflictos SoD", "SoDRule", "Regla de segregación de funciones"),
            ["CUSTOM_REPORT"] = Item("Reporte personalizado", "ReportDefinition", "Definición de reporte"),
        };

    public static ReportRunPresentation Resolve(string? reportCode)
    {
        var code = reportCode?.Trim() ?? string.Empty;
        if (Entries.TryGetValue(code, out var presentation)) return presentation;
        return new ReportRunPresentation("Reporte de accesos e identidades", "ReportDefinition", "Definición de reporte");
    }

    public static IReadOnlyList<string> ReportCodesFor(string entityType) => Entries
        .Where(entry => !ReportSourcePermissions.IsUnavailable(entry.Key)
            && entry.Value.EntityType.Equals(entityType, StringComparison.OrdinalIgnoreCase))
        .Select(entry => entry.Key)
        .ToArray();

    public static IReadOnlyList<ReportRunPresentation> EntityOptions => Entries
        .Where(entry => !ReportSourcePermissions.IsUnavailable(entry.Key)).Select(entry => entry.Value)
        .GroupBy(item => item.EntityType, StringComparer.OrdinalIgnoreCase)
        .Select(group => group.First())
        .OrderBy(item => item.EntityLabel, StringComparer.Create(new System.Globalization.CultureInfo("es-AR"), true))
        .ToArray();

    private static ReportRunPresentation Item(string reportName, string entityType, string entityLabel) =>
        new(reportName, entityType, entityLabel);
}
