using SATAxis.Application.Certification;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Connectors;

/// <summary>
/// Puerto de Application para capturar evidencia de plataformas. La capa HTTP y
/// el Worker no conocen LDAP, ADO.NET ni el modelo de Entity Framework.
/// </summary>
public interface IConnectorCaptureService
{
    Task<ConnectorTestResultDto> TestAsync(
        Guid connectorId,
        CancellationToken cancellationToken = default
    );

    Task<ConnectorPreviewResultDto> PreviewAsync(
        Guid connectorId,
        int limit = 20,
        CancellationToken cancellationToken = default
    );

    Task<ConnectorRunSummaryDto?> CaptureAsync(
        Guid connectorId,
        RunConnectorRequest request,
        CancellationToken cancellationToken = default
    );

    Task<CertificationEvidencePreparationResult> PrepareCertificationEvidenceAsync(
        CertificationScope scope,
        CancellationToken cancellationToken = default,
        bool populationResolved = false,
        Func<int, int, CancellationToken, Task>? progressCallback = null
    );
    Task<CertificationEvidencePreparationResult> PrepareCertificationEvidenceAsync(
        CertificationScope scope,
        IReadOnlySet<Guid> connectorIds,
        CancellationToken cancellationToken = default,
        bool populationResolved = false,
        Func<int, int, CancellationToken, Task>? progressCallback = null
    );
}
