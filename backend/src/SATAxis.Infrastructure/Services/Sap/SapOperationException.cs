using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.Services.Sap;

/// <summary>Transporta únicamente evidencia depurada; no conserva la solicitud ni la conexión.</summary>
internal sealed class SapOperationException(SapFailureDiagnostic diagnostic, string provider = "SapRoles", Guid? connectorId = null)
    : InvalidOperationException(diagnostic.Message)
{
    internal SapFailureDiagnostic Diagnostic { get; } = diagnostic;
    internal string Provider { get; } = provider;
    internal Guid? ConnectorId { get; } = connectorId;
}
