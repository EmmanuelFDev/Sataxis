using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public interface IConnectorOperationConfigurationService
{
    Task<UseCaseResponse> ReplaceAsync(Guid connectorPublicId, PutConnectorOperationsRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConnectorOperationConfigurationModel>> GetAsync(
        Guid connectorPublicId,
        CancellationToken cancellationToken = default
    );

    Task<ConnectorTechnicalCapabilitiesModel> GetCapabilitiesAsync(
        Guid connectorPublicId,
        CancellationToken cancellationToken = default
    );

    Task ApplyModelChangeByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);

}
