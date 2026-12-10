using SATAxis.Application.Connectors;

namespace SATAxis.Application.Operations;

public sealed record ConnectorRunWarningPublicResponse(
    Guid ConnectorRunId,
    string Code,
    string Message
)
{
    public string Title => ConnectorRunWarningPresentation.Title(Code);
}

public static class ConnectorRunWarningPresentation
{
    public static string Title(string code) => code switch
    {
        ConnectorCaptureWarningCodes.UnmappedAccess or "UnmappedAccess" => "Accesos sin correspondencia",
        ConnectorCaptureWarningCodes.AmbiguousAccess or "AmbiguousAccess" => "Accesos con correspondencia ambigua",
        ConnectorCaptureWarningCodes.UnresolvedAccount or "UnresolvedAccount" => "Cuentas sin resolver",
        ConnectorCaptureWarningCodes.IdentityResolutionError or "IdentityResolutionError" => "Error al identificar cuentas externas",
        ConnectorCaptureWarningCodes.IncompleteCoverage or "IncompleteCoverage" => "Cobertura incompleta",
        ConnectorCaptureWarningCodes.SapRoleCompositionInconsistent => "Composición de roles SAP inconsistente",
        ConnectorCaptureWarningCodes.SapUnrelatedMasterDataWarning => "Advertencias de datos maestros SAP",
        _ => "Advertencia del Conector"
    };
}
