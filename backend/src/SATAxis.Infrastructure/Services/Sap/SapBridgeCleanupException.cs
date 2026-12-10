namespace SATAxis.Infrastructure.Services.Sap;

internal sealed class SapBridgeCleanupException(Exception innerException)
    : InvalidOperationException("No se confirmó el cierre de los recursos del auxiliar SAP.", innerException);
