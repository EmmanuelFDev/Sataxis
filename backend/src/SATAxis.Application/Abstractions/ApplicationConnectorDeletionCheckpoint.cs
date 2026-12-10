namespace SATAxis.Application.Abstractions;

/// <summary>Transición persistida junto con una baja del mismo lote de Conectores.</summary>
public sealed record ApplicationConnectorDeletionCheckpoint(
    Guid BatchId,
    long BusinessApplicationId,
    byte[] BeforeVersion,
    byte[] AfterVersion)
{
    public const string ResultProperty = "applicationConnectorDeletionCheckpoint";
}
