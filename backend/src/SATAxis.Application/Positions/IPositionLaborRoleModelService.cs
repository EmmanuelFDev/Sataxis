using SATAxis.Application.Lookups;

using System.Text.Json.Serialization;

namespace SATAxis.Application.Positions;

public interface IPositionLaborRoleModelService
{
    Task<SATAxis.Application.Operations.ApprovalPreviewDto> PreviewApprovalsAsync(
        Guid? positionId, SavePositionLaborRoleModelRequest request, Guid requesterId, CancellationToken cancellationToken = default);

    Task<PositionLaborRoleModelReadModel?> GetAsync(
        Guid positionId,
        CancellationToken cancellationToken = default
    );

    Task<PositionLaborRoleModelReadModel> SaveAsync(
        Guid? positionId,
        SavePositionLaborRoleModelRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<long>> ApplyProposedModelByInternalTaskIdAsync(
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    );
}
