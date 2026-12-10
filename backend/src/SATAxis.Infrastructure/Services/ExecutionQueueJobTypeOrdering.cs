using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class ExecutionQueueJobTypeOrdering
{
    private static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["CertificationCampaign"] = "Campaña de certificación",
        ["LaborRoleAssignment"] = "Asignación de rol laboral",
        ["LaborRoleRemoval"] = "Baja de rol laboral",
        ["ReportGeneration"] = "Generación de reporte",
        ["AccountRecipientRetentionReview"] = "Revisión de vínculos sin acceso esperado",
        ["ScheduledJob"] = "Proceso programado",
        ["Notification"] = "Notificación",
        ["PermissionImport"] = "Importación de permisos",
        ["GrantPermission"] = "Alta de permiso",
        ["RevokePermission"] = "Baja de permiso",
        ["PositionModelApplication"] = "Aplicación de modelo de posición laboral",
        ["RoleModelApplication"] = "Aplicación de cambio de Rol Técnico",
        ["LaborRoleModelApplication"] = "Aplicación de cambio de Rol Laboral",
        ["PermissionModelApplication"] = "Aplicación de cambio de Permiso Técnico",
        ["AgileRoleModelApplication"] = "Aplicación de cambio de Rol Ágil",
        ["AgileStructureModelApplication"] = "Aplicación de cambio de Estructura Ágil",
        ["PersonAgileRoleAssignmentApplication"] = "Asignación de Rol Ágil a identidad",
        ["PersonAgileRoleAssignmentRemoval"] = "Retiro de Rol Ágil de identidad",
        ["AgilePersonLifecycle"] = "Cambio de identidad en organización ágil",
        ["OrganizationUnitPositionLifecycle"] = "Cambio de posición en Unidad Organizacional",
        ["FormalOrganizationLifecycle"] = "Cambio de organización formal",
        ["TechnicalCatalogLifecycle"] = "Cambio de catálogo técnico",
        ["OperationalCatalogLifecycle"] = "Cambio de catálogo operativo",
        ["AccessModelReconciliation"] = "Reconciliación del modelo de acceso",
        ["AccessModelPersonReconciliation"] = "Reconciliación individual del acceso de la Identidad",
        ["LogicalAccountRequirement"] = "Registro de necesidad de Cuenta lógica",
        ["ResolveLogicalAccountRequirement"] = "Resolución de Cuenta lógica",
        ["AccessRemediationExecution"] = "Ejecución gobernada de acceso",
        ["AccessRemediationObservation"] = "Consulta posterior de acceso sin modificaciones",
        ["ConnectorRead"] = "Lectura de conector",
        ["CertificationCampaign.Execute"] = "Ejecución de campaña de certificación",
        ["CertificationCampaign.RetryFailedSources"] = "Reintento de fuentes fallidas de certificación",
        ["CertificationCampaign.RemediateRun"] = "Generación de remediaciones de certificación",
        ["system.queue.smoke-test"] = "Diagnóstico de cola de trabajos",
        ["test-data.load"] = "Carga del escenario de datos de prueba",
        ["test-data.activate"] = "Activación del escenario de datos de prueba",
        ["test-data.deactivate"] = "Desactivación del escenario de datos de prueba",
        ["test-data.remove"] = "Eliminación del escenario de datos de prueba",
    };

    internal static IReadOnlyDictionary<string, string> LabelMap => Labels;

    internal static string Label(string type) => Labels.TryGetValue(type, out var label) ? label : $"Tipo de trabajo no reconocido ({type})";

    public static IOrderedQueryable<ExecutionQueueItem> Apply(IQueryable<ExecutionQueueItem> query, bool descending)
    {
        var parameter = Expression.Parameter(typeof(ExecutionQueueItem), "item");
        var value = Expression.Property(parameter, nameof(ExecutionQueueItem.JobType));
        Expression body = Expression.Call(typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string), typeof(string)])!,
            Expression.Constant("Tipo de trabajo no reconocido ("), value, Expression.Constant(")"));
        Expression<Func<ExecutionQueueItem, string>> exactType = item => EF.Functions.Collate(item.JobType, "Latin1_General_100_BIN2");
        var exactValue = new ReplaceParameter(exactType.Parameters[0], parameter).Visit(exactType.Body)!;
        foreach (var pair in Labels)
            body = Expression.Condition(Expression.Equal(exactValue, Expression.Constant(pair.Key)), Expression.Constant(pair.Value), body);
        var label = Expression.Lambda<Func<ExecutionQueueItem, string>>(body, parameter);
        var present = query.OrderBy(item => item.JobType == null || item.JobType == "");
        return (descending ? present.ThenByDescending(label) : present.ThenBy(label)).ThenBy(item => item.Id);
    }

    private sealed class ReplaceParameter(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
