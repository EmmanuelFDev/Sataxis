using SATAxis.Domain.Entities;

namespace SATAxis.Application.Auditing;

public static class AuditEventClassifier
{
    private static readonly Dictionary<string, int> StableNumbers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LoginSucceeded"] = 1,
        ["LoginFailed"] = 2,
        ["RecoverAdministrator"] = 3,
        ["Create"] = 10,
        ["Update"] = 11,
        ["SoftDelete"] = 12,
        ["Delete"] = 13,
        ["MatrixImportUploaded"] = 20,
        ["MatrixImportMapped"] = 21,
        ["MatrixImportCommitted"] = 22,
        ["MatrixImportCancelled"] = 23,
        ["ConnectorTest"] = 30,
        ["ConnectorRun"] = 31,
        ["ConnectorRunFailed"] = 32,
        ["AccessReconciliationRun"] = 40,
        ["CertificationCampaignStarted"] = 50,
        ["CertificationCampaignClosed"] = 51,
        ["CertificationDelegated"] = 53,
        ["RemediationCreated"] = 60,
        ["RemediationManualCompleted"] = 61,
        ["RemediationVerified"] = 62,
        ["AutomatedRemediationRun"] = 63,
        ["ReportGenerated"] = 70,
        ["ScheduledJobRunNow"] = 80,
        ["ScheduledJobRunFailed"] = 81,
        ["IncompatibilityScan"] = 90,
        ["SoDExceptionApproved"] = 91,
        ["SoDConflictResolved"] = 92,
        ["SoDConflictStatusChanged"] = 93,
        ["SoDExceptionRejected"] = 94,
        ["SoDConflictInReview"] = 95,
        ["CertificationEvidencePackageGenerated"] = 100,
        ["HttpPostAction"] = 120,
        ["HttpPutAction"] = 121,
        ["HttpPatchAction"] = 122,
        ["HttpDeleteAction"] = 123,
        ["HttpReadAction"] = 124
    };

    public static string ResolveModule(
        string? module,
        string action,
        string targetEntityType,
        string path
    )
    {
        if (!string.IsNullOrWhiteSpace(module))
        {
            return module.Trim().ToUpperInvariant();
        }
        var p = path.ToLowerInvariant();
        if (p.Contains("auth") || action.StartsWith("Login", StringComparison.OrdinalIgnoreCase))
        {
            return "AUT";
        }
        if (p.Contains("dashboard"))
        {
            return "TBL";
        }
        if (p.Contains("persons") || p.Contains("accounts") || p.Contains("identity") || p.Contains("identities"))
        {
            return "IAM";
        }
        if (p.Contains("org") || p.Contains("companies") || p.Contains("areas") || p.Contains("departments") || p.Contains("positions") || p.Contains("costcenters"))
        {
            return "ORG";
        }
        if (p.Contains("matrix") || action.StartsWith("Matrix", StringComparison.OrdinalIgnoreCase) || targetEntityType.Contains("Matrix", StringComparison.OrdinalIgnoreCase))
        {
            return "MTX";
        }
        if (p.Contains("connector") || action.StartsWith("Connector", StringComparison.OrdinalIgnoreCase))
        {
            return "CON";
        }
        if (p.Contains("certification") || p.Contains("accessdeviations") || p.Contains("sod") || action.StartsWith("Certification", StringComparison.OrdinalIgnoreCase) || action.StartsWith("SoD", StringComparison.OrdinalIgnoreCase) || targetEntityType.Contains("Certification", StringComparison.OrdinalIgnoreCase) || targetEntityType.Contains("SoD", StringComparison.OrdinalIgnoreCase))
        {
            return "CRT";
        }
        if (p.Contains("remediation") || p.Contains("accesspolicyexceptions") || action.StartsWith("Remediation", StringComparison.OrdinalIgnoreCase) || action.Contains("Remediation", StringComparison.OrdinalIgnoreCase))
        {
            return "RMD";
        }
        if (p.Contains("reports") || p.Contains("report") || action.StartsWith("Report", StringComparison.OrdinalIgnoreCase))
        {
            return "RPT";
        }
        if (p.Contains("audit"))
        {
            return "AUD";
        }
        if (p.Contains("scheduled") || action.StartsWith("Scheduled", StringComparison.OrdinalIgnoreCase))
        {
            return "JOB";
        }
        if (p.Contains("systemparameters") || p.Contains("sysusers") || p.Contains("sysroles") || p.Contains("sataxis"))
        {
            return "CFG";
        }
        return targetEntityType switch
        {
            nameof(AuditLog) => "AUD",
            nameof(SysUser) => "AUT",
            nameof(AccessRemediationTask) or nameof(AccessRemediationEvidence) or nameof(AccessPolicyException) => "RMD",
            nameof(CertificationCampaign) or nameof(CertificationCampaignRun) or nameof(CertificationItem) or nameof(AccessDeviation) => "CRT",
            nameof(MatrixImportBatch) or nameof(SecurityMatrix) => "MTX",
            _ => "SYS"
        };
    }

    public static string ResolveCategory(
        string? category,
        string action,
        string targetEntityType,
        string path
    )
    {
        if (!string.IsNullOrWhiteSpace(category))
        {
            return category.Trim();
        }
        if (action.StartsWith("Login", StringComparison.OrdinalIgnoreCase))
        {
            return "Conexion";
        }
        if (action.Contains("MatrixImport", StringComparison.OrdinalIgnoreCase) || targetEntityType.Contains("Matrix", StringComparison.OrdinalIgnoreCase))
        {
            return "CargaInformacion";
        }
        if (action.Contains("Remediation", StringComparison.OrdinalIgnoreCase) || targetEntityType.Contains("Remediation", StringComparison.OrdinalIgnoreCase))
        {
            return "Remediacion";
        }
        if (action.Contains("Certification", StringComparison.OrdinalIgnoreCase) || action.StartsWith("SoD", StringComparison.OrdinalIgnoreCase) || targetEntityType.Contains("Certification", StringComparison.OrdinalIgnoreCase) || targetEntityType.Contains("AccessDeviation", StringComparison.OrdinalIgnoreCase) || targetEntityType.Contains("SoD", StringComparison.OrdinalIgnoreCase))
        {
            return "Certificacion";
        }
        if (AuditActionCatalog.IsCoreCrudDataChangeAction(action))
        {
            return "CambioDatos";
        }
        if (action.Contains("Report", StringComparison.OrdinalIgnoreCase))
        {
            return "Reporte";
        }
        return "Actividad";
    }

    public static string ResolveSeverity(
        string? severity,
        string result,
        string action
    )
    {
        if (!string.IsNullOrWhiteSpace(severity))
        {
            return NormalizeSeverity(severity);
        }
        if (result.Equals("Failed", StringComparison.OrdinalIgnoreCase) || action.Contains("Failed", StringComparison.OrdinalIgnoreCase))
        {
            return "E";
        }
        if (action.Contains("Delete", StringComparison.OrdinalIgnoreCase) || action.Contains("Revoke", StringComparison.OrdinalIgnoreCase))
        {
            return "S";
        }
        return "I";
    }

    public static string ResolveEventType(
        string action
    )
    {
        if (action.StartsWith("Login", StringComparison.OrdinalIgnoreCase))
        {
            return "Security";
        }
        if (action.Contains("Import", StringComparison.OrdinalIgnoreCase) || action.Contains("Connector", StringComparison.OrdinalIgnoreCase))
        {
            return "DataLoad";
        }
        if (AuditActionCatalog.IsCoreCrudDataChangeAction(action))
        {
            return "DataChange";
        }
        if (action.Contains("Remediation", StringComparison.OrdinalIgnoreCase))
        {
            return "Remediation";
        }
        if (action.Contains("Certification", StringComparison.OrdinalIgnoreCase) || action.StartsWith("SoD", StringComparison.OrdinalIgnoreCase))
        {
            return "Certification";
        }
        if (action.Contains("Matrix", StringComparison.OrdinalIgnoreCase))
        {
            return "Matrix";
        }
        return "Application";
    }

    public static string BuildCode(
        string module,
        string action,
        string severity
    )
    {
        var number = StableNumbers.TryGetValue(action, out var stable) ? stable : Math.Abs(action.GetHashCode()) % 9999999;
        return $"{module}{number:0000000}{NormalizeSeverity(severity)}";
    }

    public static string BuildMessage(
        string action,
        string targetEntityType,
        string result
    )
    {
        var accion = action switch
        {
            "LoginSucceeded" => "Inicio de sesión correcto",
            "LoginFailed" => "Inicio de sesión fallido",
            "Create" => "Alta de registro",
            "Update" => "Modificación de registro",
            "Move" => "Traslado",
            "SoftDelete" => "Baja de registro",
            "Delete" => "Baja de registro",
            "MatrixImportUploaded" => "Matriz cargada",
            "MatrixImportCommitted" => "Matriz confirmada",
            "ReportGenerated" => "Reporte generado",
            "SoDExceptionApproved" => "Excepción SoD aprobada",
            "SoDConflictResolved" => "Conflicto SoD resuelto",
            "SoDConflictStatusChanged" => "Cambio de estado de conflicto SoD",
            "SoDExceptionRejected" => "Excepción SoD rechazada",
            "SoDConflictInReview" => "Conflicto SoD enviado a revisión",
            "HttpPostAction" => "Solicitud enviada",
            "HttpPutAction" => "Solicitud de actualización",
            "HttpPatchAction" => "Actualización parcial",
            "HttpDeleteAction" => "Solicitud de baja",
            "HttpReadAction" => "Consulta de información",
            _ => action
        };
        var resultado = result.Equals("Success", StringComparison.OrdinalIgnoreCase) ? "Correcto" : result.Equals("Failed", StringComparison.OrdinalIgnoreCase) ? "Error" : result;
        return $"{accion} sobre {targetEntityType}. Resultado: {resultado}.";
    }

    private static string NormalizeSeverity(
        string value
    )
    {
        var upper = value.Trim().ToUpperInvariant();
        return upper switch
        {
            "CRITICAL" or "CRITICO" or "C" => "C",
            "ERROR" or "ERR" or "E" => "E",
            "SEVERE" or "SEVERO" or "S" => "S",
            "WARNING" or "WARN" or "ADVERTENCIA" or "W" => "W",
            "INFO" or "INFORMATIVO" or "I" => "I",
            _ => "I"
        };
    }
}
