namespace SATAxis.Api.Middleware;

public static class RequestAuditPolicy
{
    private static readonly HashSet<string> SensitiveDetailRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "persons", "accounts", "sysusers", "detectedidentities", "detectedaccounts",
        "detectedtechnicalaccesses", "certificationcampaigns", "certificationcampaignruns",
        "certificationitems", "certificationevidencepackages", "accesschangetasks",
        "accesschangeentitysnapshots", "accessremediationtasks", "accessremediationevidence",
        "accessreconciliation", "accessdeviations", "accesspolicyexceptions",
        "technicalaccessmodels", "connectorruns", "connectorrawsnapshots", "reports"
    };

    private static readonly HashSet<string> RoutineHubNegotiations = new(StringComparer.OrdinalIgnoreCase)
    {
        "/api/hubs/executionqueue/negotiate",
        "/api/hubs/governedoperations/negotiate"
    };

    public static bool ShouldAudit(string method, string path, int statusCode)
    {
        if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
            || method.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase)
            || IsRouteOrChild(path, "/api/auth/login")
            || IsRouteOrChild(path, "/api/auth/me")
            || IsRouteOrChild(path, "/api/querycancellations"))
            return false;

        // SignalR negocia con POST en cada conexión. Un éxito es tráfico rutinario;
        // un rechazo o fallo sigue siendo evidencia auditable.
        if (method.Equals("POST", StringComparison.OrdinalIgnoreCase)
            && statusCode < 400
            && RoutineHubNegotiations.Contains(path))
            return false;

        if (!method.Equals("GET", StringComparison.OrdinalIgnoreCase))
            return true;

        // Los fallos de lectura son evidencia incluso cuando la ruta suele ser un refresco.
        if (statusCode >= 400)
            return true;

        // El monitor operativo consulta estas rutas periódicamente; sus cambios y fallos
        // ya tienen eventos propios de Worker y de auditoría.
        if (IsRouteOrChild(path, "/api/executionqueue")
            || IsRouteOrChild(path, "/api/executionqueueitemlogs")
            || path.Contains("/job/latest", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/jobs/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/summary", StringComparison.OrdinalIgnoreCase))
            return false;

        if (path.Contains("export", StringComparison.OrdinalIgnoreCase)
            || path.Contains("download", StringComparison.OrdinalIgnoreCase)
            || path.Contains("evidence", StringComparison.OrdinalIgnoreCase)
            || path.Contains("attachment", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/snapshot", StringComparison.OrdinalIgnoreCase))
            return true;

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            return false;

        if (parts[1].Equals("configuration", StringComparison.OrdinalIgnoreCase))
            return true;

        if (!SensitiveDetailRoots.Contains(parts[1]))
            return false;

        return path.Contains("/logs", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/runs/", StringComparison.OrdinalIgnoreCase)
            || path.Contains("/accessmodel", StringComparison.OrdinalIgnoreCase)
            || (parts.Length >= 3 && (long.TryParse(parts[2], out _) || Guid.TryParse(parts[2], out _)));
    }

    private static bool IsRouteOrChild(string path, string route) =>
        path.Equals(route, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(route + "/", StringComparison.OrdinalIgnoreCase);
}
