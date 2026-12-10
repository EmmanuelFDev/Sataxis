using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;

namespace SATAxis.Application.TechnicalAccess;

public interface ITechnicalAccessModelService
{
    Task<IReadOnlyList<TechnicalAccessResourceDefinitionModel>> GetEligibleResourcesAsync(
        Guid connectorId, Guid? businessApplicationId, string action, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> SaveApplicationDraftsAsync(Guid applicationId,
        IReadOnlyList<SATAxis.Application.Operations.ApplicationPermissionDraftChange> permissions,
        IReadOnlyList<SATAxis.Application.Operations.ApplicationRoleDraftChange> roles,
        string reason, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<long>> PrepareActivationPopulationCheckpointByInternalTaskIdAsync(
        long executionQueueItemId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<long>> ApplyProposedModelByInternalTaskIdAsync(long executionQueueItemId, CancellationToken cancellationToken = default);

    Task<BusinessApplicationTechnicalAccessModel?> GetBusinessApplicationModelAsync(
        Guid businessApplicationId,
        CancellationToken cancellationToken = default
    );

    Task<TechnicalRoleModelReadModel?> GetTechnicalRoleAsync(
        Guid technicalRoleId,
        CancellationToken cancellationToken = default
    );

    Task<TechnicalRoleModelReadModel> SaveTechnicalRoleAsync(
        Guid? technicalRoleId,
        SaveTechnicalRoleModelRequest request,
        CancellationToken cancellationToken = default
    );

    Task<TechnicalRoleResolutionPreviewModel> PreviewTechnicalRoleAsync(
        Guid? technicalRoleId,
        string operationType,
        SaveTechnicalRoleModelRequest request,
        CancellationToken cancellationToken = default
    );

    Task<ApprovalPreviewDto> PreviewRoleApprovalsAsync(Guid? id, SaveTechnicalRoleModelRequest request,
        Guid requester, CancellationToken cancellationToken);

    Task<ApprovalPreviewDto> PreviewPermissionApprovalsAsync(Guid? id, SaveTechnicalPermissionModelRequest request,
        Guid requester, CancellationToken cancellationToken);

    Task<TechnicalPermissionModelReadModel?> GetTechnicalPermissionAsync(
        Guid technicalPermissionId,
        CancellationToken cancellationToken = default
    );

    Task<TechnicalPermissionModelReadModel> SaveTechnicalPermissionAsync(
        Guid? technicalPermissionId,
        SaveTechnicalPermissionModelRequest request,
        CancellationToken cancellationToken = default
    );

}
