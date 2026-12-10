namespace SATAxis.Application.Certification;

public sealed record CertificationRunEventView(
    DateTimeOffset OccurredAt,
    string Stage,
    string Title,
    string Message)
{
    public static string ResolveTitle(string stage) => stage switch
    {
        "EvaluationStarted" => "Evaluación iniciada",
        "EvaluationResumed" => "Evaluación reanudada",
        "ScopeResolved" => "Alcance resuelto",
        "EvidenceCaptured" => "Evidencia capturada",
        "EvaluationCompleted" => "Evaluación completada",
        "EvaluationCompletedWithIncidents" => "Evaluación completada con incidencias",
        "EvaluationFailed" => "Evaluación fallida",
        "EvaluationPaused" => "Evaluación pausada",
        "EvaluationCancelled" => "Evaluación cancelada",
        "PerformanceMeasured" => "Métricas de ejecución registradas",
        "Queued" => "En cola",
        "Scheduled" => "Ejecución programada",
        "Rescheduled" => "Ejecución reprogramada",
        "Completed" => "Completada",
        "Failed" => "Fallida",
        "Cancelled" => "Cancelada",
        "RunVerified" => "Ejecución verificada",
        _ => "Evento de certificación"
    };
}
