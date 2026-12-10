using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class PositionLaborRoleModelService
{
    public async Task<ApprovalPreviewDto> PreviewApprovalsAsync(Guid? positionId, SavePositionLaborRoleModelRequest request,
        Guid requesterId, CancellationToken cancellationToken = default)
    {
        var normalized = Normalize(request);
        var current = positionId.HasValue ? await GetAsync(positionId.Value, cancellationToken) : null;
        if (positionId.HasValue && current is null)
            throw new InvalidOperationException("No se encontró la Posición Laboral.");
        var rowId = current?.InternalId ?? 0;
        if (current is not null)
            await ValidateProposalRegistrationAsync(rowId, current, normalized.RowVersion, cancellationToken);
        await ValidatePositionDefinitionAsync(normalized, current, cancellationToken);

        var creating = current is null || current.Status == "Pending";
        var after = ProposedPositionSnapshot(positionId ?? Guid.Empty, normalized);
        var before = creating ? null : new PositionLaborRoleModelSnapshot(current!.Id, current.Code, current.Name,
            current.Description, current.Criticality, current.Status, current.LaborRoles.Select(role => role.Id).ToArray(), current.ResponsiblePersonId);
        var intent = creating ? null : DescribePositionUpdate(current!, normalized);
        var scopes = PositionPolicyScopes(before, after, intent);
        await RequirePositionPermissionsAsync(scopes, after, creating, cancellationToken);
        var requester = await _db.SysUsers.AsNoTracking().Where(x => x.PublicId == requesterId && x.IsActive)
            .Select(x => (long?)x.Id).SingleOrDefaultAsync(cancellationToken);
        var item = new ExecutionQueueItem
        {
            EntityType = nameof(Position), EntityId = rowId, JobType = ExecutionQueueTypes.PositionModelApplication,
            RequestedBySysUserId = requester,
            PayloadJson = JsonSerializer.Serialize(new
            {
                beforeJson = AccessChangeSnapshotJson.Serialize(before),
                afterJson = AccessChangeSnapshotJson.Serialize(after),
                operationVariant = FormalOrganizationModelProposalVariants.Position
            })
        };
        return await new ModelApprovalPreview(_db).ReadAsync(item, scopes, cancellationToken);
    }

    private static PositionLaborRoleModelSnapshot ProposedPositionSnapshot(Guid id, SavePositionLaborRoleModelRequest normalized) =>
        new(id, normalized.Code, normalized.Name, normalized.Description ?? string.Empty,
            normalized.Criticality ?? "Medium", normalized.Status ?? "Active", normalized.LaborRoleIds!, normalized.ResponsiblePersonId);

    private static UpdateIntent DescribePositionUpdate(PositionLaborRoleModelReadModel current, SavePositionLaborRoleModelRequest normalized) =>
        PartialUpdateContract<PutPositionLaborRoleModelRequest>.Describe(
            PutPositionLaborRoleModelRequest.From(current), PutPositionLaborRoleModelRequest.From(normalized),
            new JsonSerializerOptions(JsonSerializerDefaults.Web), normalized.RequestedProperties);
}
