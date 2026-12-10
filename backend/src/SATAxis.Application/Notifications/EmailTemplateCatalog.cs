namespace SATAxis.Application.Notifications;

public sealed record EmailTemplateDefinition(string Key, string Label, string DefaultSubject,
    string DefaultBody, IReadOnlyList<string> Variables)
{
    public string SubjectParameter => $"MailTemplate{Key}Subject";
    public string BodyParameter => $"MailTemplate{Key}Body";
}

public static class EmailTemplateCatalog
{
    public static readonly string[] CommonVariables = ["message", "subject", "reference", "operation", "resource",
        "requester", "recipientName", "occurredAt", "now", "result", "detailUrl", "receiptReason", "operationReason"];
    public const string PreviousDefaultBody = "<p>{message}</p><p><strong>Referencia:</strong> {reference}<br />"
        + "<strong>Fecha:</strong> {occurredAt}<br /><strong>Recibís este aviso por:</strong> {receiptReason}</p>"
        + "<p><a href=\"{detailUrl}\">Abrir en SATAxis</a></p>";
    private const string Resource = "<p>{operation}<br /><strong>«{resource}»</strong></p>";
    private const string Details = "<p><strong>Solicitante:</strong> {requester}<br /><strong>Motivo de la solicitud:</strong><br />{operationReason}</p>";
    private const string Changes = "<h3>Cambios solicitados</h3><p>{changes}</p>";
    private const string Metadata = "<hr /><p><strong>Fecha del aviso:</strong> {occurredAt}<br />"
        + "<strong>Recibís este aviso por:</strong> {receiptReason}</p><p><a href=\"{detailUrl}\">Ver detalle en SATAxis</a></p>";

    public static readonly IReadOnlyList<EmailTemplateDefinition> Business = [
        new("ApprovalRequested", "Solicitud de aprobación", "Aprobación pendiente · {reference}",
            "<h2>Tenés una aprobación pendiente</h2>" + Resource + "<p><strong>Nivel {level}</strong> · Decisión: {decisionMode}</p><p>{message}</p>" + Details + Changes + Metadata,
            ["level", "currentLevel", "decisionMode", "changes"]),
        new("ApprovalLevelCompleted", "Nivel de aprobación completado", "Nivel {level} aprobado · {reference}",
            "<h2>Nivel {level} aprobado</h2>" + Resource + "<p>{message}</p>" + Changes + Metadata,
            ["level", "currentLevel", "decisionMode", "approvedBy", "changes"]),
        new("RequestApproved", "Solicitud aprobada", "Solicitud aprobada · {reference}",
            "<h2>Tu solicitud fue aprobada</h2>" + Resource + "<p>{message}</p>" + Changes + Metadata, ["changes"]),
        new("RequestRejected", "Solicitud rechazada", "Solicitud rechazada · {reference}",
            "<h2>Solicitud rechazada</h2>" + Resource + "<p>{message}</p><h3>Motivo del rechazo</h3><p>{decisionReason}</p>" + Metadata, ["decisionReason", "changes"]),
        new("RequestCancelled", "Solicitud cancelada", "Solicitud cancelada · {reference}",
            "<h2>Solicitud cancelada</h2>" + Resource + "<p>{message}</p><h3>Motivo de la cancelación</h3><p>{decisionReason}</p>" + Metadata, ["decisionReason", "changes"]),
        new("OperationReasonRequested", "Motivo requerido", "Motivo requerido · {reference}",
            "<h2>Completá el Motivo para continuar</h2>" + Resource + "<p>{message}</p>" + Changes + Metadata, ["changes"]),
        new("LogicalAccountResolutionRequested", "Resolución de Cuenta receptora", "Cuenta receptora requerida · {resource}",
            "<h2>Cuenta receptora pendiente de resolución</h2><p><strong>«{personName}»</strong><br />{applicationName} · {connectorName}</p>"
                + "<p>{message}</p><h3>Requisito pendiente</h3><p>{requirementReason}</p>" + Metadata,
            ["personName", "applicationName", "connectorName", "requirementReason"])
    ];

    public static readonly EmailTemplateDefinition Campaign = new("Campaign", "Evaluación de Certificación",
        "Evaluación de Certificación · {reference}",
        "<h2>Evaluación de Certificación finalizada</h2><p><strong>«{campaignName}»</strong><br />Ejecución: {runNumber}</p>"
            + "<p>{message}</p><h3>Resultado de la evaluación</h3><p><strong>{result}</strong><br />{evaluationSummary}</p>" + Metadata,
        ["campaignName", "runNumber", "evaluationSummary", "evaluatedCount", "compliantCount", "notEvaluableCount"]);
    public static readonly EmailTemplateDefinition Report = new("Report", "Exportación de Reporte",
        "Exportación de Reporte · {reference}",
        "<h2>Exportación finalizada</h2><p><strong>«{reportName}»</strong><br />Ejecución: {runNumber} · Formato: {format}</p>"
            + "<p>{message}</p><p><strong>Resultado:</strong> {result}</p>" + Metadata,
        ["reportCode", "reportName", "runNumber", "format", "exportPurpose", "fileAvailability"]);

    public static EmailTemplateDefinition ForType(string type)
        => type == EmailNotificationTypes.CertificationEvaluationFinished ? Campaign
            : type is EmailNotificationTypes.ReportExportFinished or EmailNotificationTypes.CertificationPdfExportFinished ? Report
            : Business.Single(x => x.Key == type);

    public static IReadOnlySet<string> AllowedVariables(EmailTemplateDefinition definition)
        => CommonVariables.Concat(definition.Variables).ToHashSet(StringComparer.OrdinalIgnoreCase);
}
