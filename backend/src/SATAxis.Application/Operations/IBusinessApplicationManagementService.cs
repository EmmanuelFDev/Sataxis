using SATAxis.Domain.Entities;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public interface IBusinessApplicationManagementService
{
    Task<IReadOnlyList<long>> PrepareModelPopulationAsync(long taskId, CancellationToken cancellationToken = default);
    Task<BusinessApplicationModelApplicationResult> ApplyDefinitionModelAsync(long taskId, CancellationToken cancellationToken = default);
    Task ValidateModelResultAsync(long taskId, BusinessApplicationModelApplicationResult result, CancellationToken cancellationToken = default);
    Task<PagedResult<BusinessApplication>> ListAsync(
        PagedRequest request,
        CancellationToken cancellationToken = default
    );

    Task HydratePublicIdentifiersAsync(
        IReadOnlyCollection<BusinessApplication> applications,
        CancellationToken cancellationToken = default
    );

    Task<BusinessApplication?> GetAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<GovernedEntityStateDto>> GetGovernedStatesAsync(
        CancellationToken cancellationToken = default
    );

    Task<BusinessApplicationGovernedDetailStateDto?> GetGovernedDetailStateAsync(
        Guid id,
        string scope,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<BusinessApplicationConnectorResponse>?> GetConnectorsAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<BusinessApplicationConnectorResponse>> GetAllConnectorsAsync(
        CancellationToken cancellationToken = default
    );
    Task<BusinessApplicationEffectiveAccessResponse?> GetEffectiveAccessAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<BusinessApplicationConnectorResponse?> CreateConnectorAsync(
        Guid id,
        SaveBusinessApplicationConnectorRequest request,
        CancellationToken cancellationToken = default
    );

    Task<long?> ResolveConnectorLinkInternalIdAsync(
        Guid id,
        Guid connectorId,
        CancellationToken cancellationToken = default
    );

    Task ConfigureConnectorAsync(Guid id, ApplicationConnectorConfigurationChange change,
        bool newAssociation, CancellationToken cancellationToken = default);

    Task<BusinessApplication> CreateAsync(
        SaveBusinessApplicationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<BusinessApplication?> UpdateAsync(
        Guid id,
        PutBusinessApplicationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<BusinessApplicationStateImpactPreview?> PreviewStateChangeAsync(
        Guid id,
        string operation,
        CancellationToken cancellationToken = default
    );

    Task ApplyStateChangeByInternalIdAsync(
        long internalBusinessApplicationId,
        string afterJson,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );


}
