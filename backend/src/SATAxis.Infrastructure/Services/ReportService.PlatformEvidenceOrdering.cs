namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static string PlatformEvidenceEmptyValue(string column) => column switch
    {
        "tarea" => "Sin tarea de remediación vinculada",
        "cola" => "Sin elemento de cola vinculado",
        "persona" => "Sin identidad vinculada",
        "cuenta" => "Sin cuenta vinculada",
        "conector" => "Sin conector vinculado",
        "plataforma" or "operacion" => "No informada",
        "permiso" => "Sin Permiso Técnico vinculado",
        "recurso" => "Sin Recurso Técnico vinculado",
        "destino" or "estado" => "No informado",
        "resultado" => "Sin resultado registrado",
        _ => "—"
    };

    private static string PlatformVerificationOrderExpression()
    {
        const string json = "CASE WHEN ISJSON(e.VerificationJson)=1 THEN e.VerificationJson ELSE N'{}' END";
        var verified = $"CASE UPPER(JSON_VALUE({json},N'$.Verified')) WHEN N'TRUE' THEN N'Sí' WHEN N'1' THEN N'Sí' WHEN N'FALSE' THEN N'No' WHEN N'0' THEN N'No' ELSE N'No informada' END";
        var status = $"CASE UPPER(ISNULL(JSON_VALUE({json},N'$.Status'),N'')) " +
            "WHEN N'VERIFIED' THEN N'Verificada' WHEN N'EXECUTED' THEN N'Ejecutada' " +
            "WHEN N'VERIFICATIONFAILED' THEN N'Verificación fallida' WHEN N'FAILED' THEN N'Fallida' WHEN N'ERROR' THEN N'Fallida' " +
            "WHEN N'DRYRUNCOMPLETED' THEN N'Prueba completada' " +
            "WHEN N'COMPLETED' THEN N'Completada' WHEN N'SUCCESS' THEN N'Completada' WHEN N'SUCCEEDED' THEN N'Completada' " +
            "WHEN N'PENDING' THEN N'Pendiente' WHEN N'RUNNING' THEN N'En ejecución' WHEN N'NOTVERIFIED' THEN N'No verificada' " +
            "WHEN N'NOTSUPPORTED' THEN N'No admitida' WHEN N'UNSUPPORTED' THEN N'No admitida' " +
            "WHEN N'UNAVAILABLE' THEN N'No disponible' WHEN N'' THEN N'Sin estado' ELSE N'Estado no reconocido' END";
        return $"({verified})+N' · '+({status})";
    }
}
