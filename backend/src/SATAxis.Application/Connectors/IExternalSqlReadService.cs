namespace SATAxis.Application.Connectors;

/// <summary>
/// Puerto de solo lectura para plataformas SQL externas. Toda construcción de
/// cadenas de conexión, validación de consultas y ejecución ADO.NET vive en
/// Infrastructure; Presentación y Application nunca dependen de SqlClient.
/// </summary>
public interface IExternalSqlReadService
{
    Task<ExternalSqlPreviewResult> PreviewAsync(
        IReadOnlyDictionary<string, object?> configuration,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesAsync(
        string configurationJson,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesForExternalAccountIdsAsync(
        string configurationJson,
        IReadOnlyCollection<string> externalAccountIds,
        CancellationToken cancellationToken = default
    );

}
