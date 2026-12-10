using System.Net;
using SATAxis.Application.Notifications;

namespace SATAxis.Infrastructure.Batch;

public static class EmailTemplatePreviewRenderer
{
    public static EmailTemplatePreviewResult Render(EmailTemplatePreviewRequest request)
    {
        if (request.Subject.Length > 4000 || request.Body.Length > EmailInlineImages.MaximumFieldLength || request.Footer.Length > EmailInlineImages.MaximumFieldLength)
            throw new InvalidOperationException("La plantilla supera la longitud máxima permitida.");
        var definition = EmailTemplateCatalog.Business.Concat([EmailTemplateCatalog.Campaign, EmailTemplateCatalog.Report])
            .FirstOrDefault(x => x.Key.Equals(request.TemplateKey, StringComparison.OrdinalIgnoreCase));
        IReadOnlySet<string> allowed = definition is null && request.TemplateKey is "Default" or "Notification" or "Error"
            ? new HashSet<string>(["message", "jobType", "queueName", "correlationId", "now"], StringComparer.OrdinalIgnoreCase)
            : definition is not null ? EmailTemplateCatalog.AllowedVariables(definition)
            : throw new InvalidOperationException("La plantilla de correo no existe.");
        EmailTemplateRenderer.Validate(request.Subject, allowed);
        EmailTemplateRenderer.Validate(request.Body, allowed);
        var values = allowed.ToDictionary(x => x, _ => "Dato de ejemplo", StringComparer.OrdinalIgnoreCase);
        values["message"] = request.TemplateKey switch
        {
            "ApprovalRequested" => "Esta solicitud necesita tu revisión antes de continuar.\n\nEn este nivel se requieren las aprobaciones definidas por la política aplicada.",
            "ApprovalLevelCompleted" => "Se completó el nivel 1 de aprobación.\n\nAprobaciones registradas: laura (Laura Gómez).\n\nLa solicitud continúa con el nivel 2.",
            "RequestApproved" => "La solicitud obtuvo todas las aprobaciones requeridas.\n\nLa aprobación no acredita la ejecución del cambio ni de sus accesos.",
            "RequestRejected" => "La solicitud fue rechazada.\n\nYa no admite aprobaciones pendientes.",
            "RequestCancelled" => "La solicitud quedó cancelada.\n\nConsultá el resultado de su alcance y de cualquier limpieza necesaria.",
            "OperationReasonRequested" => "Esta operación necesita un Motivo antes de continuar con su aprobación.\n\nIngresá a SATAxis para completar la justificación solicitada.",
            "LogicalAccountResolutionRequested" => "El acceso sigue pendiente porque necesita una Cuenta receptora.\n\nRevisá las opciones disponibles en SATAxis.",
            "Campaign" => "Terminó la evaluación de esta ejecución.\n\nLas decisiones, la verificación humana y las remediaciones posteriores conservan sus procesos independientes.",
            "Report" => "La exportación terminó correctamente.\n\nEl archivo está disponible en SATAxis para su consulta o descarga.",
            _ => "Se registró una actualización de la operación.\n\nConsultá su detalle en SATAxis."
        };
        values["reference"] = "Modificar Proceso de Negocio · Gestión de ventas"; values["level"] = "1";
        values["currentLevel"] = request.TemplateKey == "ApprovalRequested" ? "1" : "2"; values["decisionMode"] = "Todos";
        values["subject"] = definition?.Label ?? "Aviso operativo";
        values["operation"] = "Modificar Proceso de Negocio"; values["resource"] = "Gestión de ventas";
        values["requester"] = "luis (Luis Rodríguez)"; values["operationReason"] = "Actualizar el alcance de atención comercial.\nSolicitud revisada por el área responsable.";
        values["decisionReason"] = "El alcance solicitado debe corregirse antes de continuar.";
        values["approvedBy"] = "laura (Laura Gómez)";
        values["changes"] = "• Nombre: Gestión comercial → Gestión de ventas\n• Descripción: Atención general → Atención comercial especializada";
        values["personName"] = "María Pérez"; values["applicationName"] = "Gestión Comercial"; values["connectorName"] = "Conector SQL Comercial";
        values["requirementReason"] = "Falta seleccionar una Cuenta receptora compatible.";
        values["campaignName"] = "Accesos comerciales"; values["runNumber"] = request.TemplateKey == "Campaign" ? "CERT-000078" : "RPT-000204";
        values["evaluationSummary"] = "Ítems evaluados: 50; conformes: 45; no evaluables: 0.\nFuentes disponibles: 2; no disponibles: 0.";
        values["evaluatedCount"] = "50"; values["compliantCount"] = "45"; values["notEvaluableCount"] = "0";
        values["reportCode"] = "ACCESS_BY_APPLICATION"; values["reportName"] = "Accesos por Aplicación"; values["format"] = "Excel";
        values["exportPurpose"] = "Reporte manual"; values["fileAvailability"] = "Archivo disponible en SATAxis";
        values["result"] = "completado"; values["recipientName"] = "María Pérez";
        values["occurredAt"] = values["now"] = "26/11/2026 10:30 -03:00";
        values["receiptReason"] = "Aprobador del nivel completado";
        values["detailUrl"] = Operations.NotificationEmailPreparation.PublicUrl(request.PublicBaseUrl, "/notifications");
        var subject = EmailTemplateRenderer.Subject(request.Subject, values);
        var body = EmailTemplateRenderer.Html(request.Body, values);
        if (definition is not null) body = EmailTemplateRenderer.WithDetailLink(body, values["detailUrl"]);
        return new(subject, EmailTemplateRenderer.Document(body, request.Footer));
    }
}
