namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    internal static readonly IReadOnlyDictionary<string, string> ApprovalColumnLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["solicitud"] = "ID de solicitud",
        ["ciclo"] = "Ciclo de aprobación",
        ["fecha_solicitud"] = "Fecha de solicitud",
        ["fecha_resolucion"] = "Fecha de resolución",
        ["solicitante"] = "Solicitante",
        ["nombre_solicitante"] = "Nombre del solicitante",
        ["email_solicitante"] = "Email del solicitante",
        ["solicitante_id"] = "ID del solicitante",
        ["accion"] = "Acción solicitada",
        ["recurso"] = "Recurso afectado",
        ["codigo_recurso"] = "Código del Recurso",
        ["tipo_recurso"] = "Tipo de recurso",
        ["recurso_id"] = "ID del recurso",
        ["resultado_solicitud"] = "Resultado de la solicitud",
        ["politica"] = "Política",
        ["codigo_politica"] = "Código de Política",
        ["nivel"] = "Nivel",
        ["designado"] = "Designado",
        ["tipo_designado"] = "Tipo de designado",
        ["designado_id"] = "ID del designado",
        ["decisor"] = "Usuario que decidió",
        ["decisor_id"] = "ID del decisor",
        ["nombre_decisor"] = "Nombre del decisor",
        ["email_decisor"] = "Email del decisor",
        ["decision"] = "Decisión del nivel",
        ["fecha_decision"] = "Fecha de decisión",
        ["comentario"] = "Comentario de decisión",
        ["justificacion"] = "Motivo solicitud",
        ["observaciones"] = "Observaciones",
        ["niveles_requeridos"] = "Niveles requeridos",
        ["niveles_resueltos"] = "Niveles resueltos",
        ["decisiones_requeridas"] = "Decisiones requeridas",
        ["decisiones_aprobadas"] = "Decisiones aprobadas",
        ["causa_bloqueo"] = "Causa del bloqueo",
        ["origen"] = "Origen",
        ["contexto_afectado"] = "Contexto afectado",
    };
}
