namespace SATAxis.Application.Auditing;

public static class AuditHttpRequestClassifier
{
    public static string ResolveAction(
        string method,
        string path
    )
    {
        var normalizedMethod = method.ToUpperInvariant();
        if (path.Contains(
                "/login",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "LoginRequest";
        }
        if (path.Contains(
                "export",
                StringComparison.OrdinalIgnoreCase
            )
            || path.Contains(
                "download",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "ExportOrDownload";
        }
        return normalizedMethod switch
        {
            "POST" => "HttpPostAction",
            "PUT" => "HttpPutAction",
            "PATCH" => "HttpPatchAction",
            "DELETE" => "HttpDeleteAction",
            _ => "HttpReadAction"
        };
    }

    public static string ResolveCategory(
        string path,
        string action
    )
    {
        if (action.StartsWith(
                "Login",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "Conexion";
        }
        if (path.Contains(
                "matrix-import",
                StringComparison.OrdinalIgnoreCase
            )
            || action.StartsWith(
                "MatrixImport",
                StringComparison.OrdinalIgnoreCase
            )
            || action.StartsWith(
                "Connector",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "CargaInformacion";
        }
        if (path.Contains(
                "certification",
                StringComparison.OrdinalIgnoreCase
            )
            || action.StartsWith(
                "Certification",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "Certificacion";
        }
        if (path.Contains(
                "remediation",
                StringComparison.OrdinalIgnoreCase
            )
            || action.StartsWith(
                "Remediation",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "Remediacion";
        }
        if (path.Contains(
                "report",
                StringComparison.OrdinalIgnoreCase
            )
            || action.StartsWith(
                "Report",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "Reporte";
        }
        return "Actividad";
    }

    public static string ResolveModule(
        string path,
        string action
    )
    {
        if (path.Contains(
                "auth",
                StringComparison.OrdinalIgnoreCase
            )
            || action.StartsWith(
                "Login",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "AUT";
        }
        if (path.Contains(
                "systemparameters",
                StringComparison.OrdinalIgnoreCase
            )
            || path.Contains(
                "sataxis",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "CFG";
        }
        if (path.Contains(
                "persons",
                StringComparison.OrdinalIgnoreCase
            )
            || path.Contains(
                "accounts",
                StringComparison.OrdinalIgnoreCase
            )
            || path.Contains(
                "identity",
                StringComparison.OrdinalIgnoreCase
            )
            || path.Contains(
                "identities",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "IAM";
        }
        if (path.Contains(
                "org",
                StringComparison.OrdinalIgnoreCase
            )
            || path.Contains(
                "positions",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "ORG";
        }
        if (path.Contains(
                "matrix",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "MTX";
        }
        if (path.Contains(
                "connector",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "CON";
        }
        if (path.Contains(
                "certification",
                StringComparison.OrdinalIgnoreCase
            )
            || path.Contains(
                "deviation",
                StringComparison.OrdinalIgnoreCase
            )
            || path.Contains(
                "sod",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "CRT";
        }
        if (path.Contains(
                "remediation",
                StringComparison.OrdinalIgnoreCase
            )
            || path.Contains(
                "accesspolicyexception",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "RMD";
        }
        if (path.Contains(
                "report",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "RPT";
        }
        if (path.Contains(
                "audit",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "AUD";
        }
        if (path.Contains(
                "scheduled",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "JOB";
        }
        return "SYS";
    }

    public static string ResolveTargetEntityType(
        string path,
        string action
    )
    {
        if (action.StartsWith(
                "Matrix",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return "MatrixImportBatch";
        }
        var parts = path.Split(
            '/',
            StringSplitOptions.RemoveEmptyEntries
        );
        if (parts.Length >= 2
            && parts[0].Equals(
                "api",
                StringComparison.OrdinalIgnoreCase
            ))
        {
            return parts[1].ToLowerInvariant() switch
            {
                "positions" => "Posición laboral",
                "persons" => "Identidad",
                "accounts" => "Cuenta",
                "roles" => "Rol",
                "permissions" => "Permiso",
                "connectors" => "Conector",
                "certificationcampaigns" => "Campaña de certificación",
                "accessdeviations" => "Desvío de acceso",
                "accesspolicyexceptions" => "Excepción de acceso",
                "sodrules" => "Regla de segregación de funciones",
                "sodviolations" => "Incumplimiento de segregación de funciones",
                "accessremediationtasks" => "Tarea de remediación de acceso",
                "accesschangetasks" => "Tarea de cambio de acceso",
                "reports" => "Reporte",
                _ => parts[1]
            };
        }
        return "Solicitud API";
    }
}
