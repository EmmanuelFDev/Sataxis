using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    public async Task<ApprovalPreviewDto> PreviewRoleApprovalsAsync(Guid? id, SaveTechnicalRoleModelRequest request,
        Guid requester, CancellationToken ct)
    {
        var requesterId = await ApprovalPreviewPresentation.RequireRequesterAsync(_db, requester, ct);
        var current = id is Guid roleId ? await GetTechnicalRoleAsync(roleId, ct)
            ?? throw new InvalidOperationException("No se encontró el Rol Técnico.") : null;
        var definition = await ResolveRoleRequestAsync(request, ct, current);
        if (id is null)
        {
            await CatalogResourcePermissions.RequireAsync(_permissions, nameof(TechnicalRole),
                TechnicalCreationActions(HasCustomOperations(definition.Operations), definition.InternalTechnicalPermissionIds.Count > 0
                    || ResolveRoleRelations(definition).Length > 0), ct);
            await ValidateRoleCompositionAsync(null, definition, ct);
            var after = JsonSerializer.Serialize(new
            {
                BusinessApplicationId = definition.InternalBusinessApplicationId,
                ConnectorId = definition.InternalConnectorId,
                MaterializationMode = TechnicalRoleMaterializationModes.Normalize(definition.MaterializationMode),
                TechnicalPermissionIds = definition.InternalTechnicalPermissionIds,
                RoleRelations = ResolveRoleRelations(definition).Select(relation => new
                {
                    ContributingTechnicalRoleId = relation.InternalContributingTechnicalRoleId
                })
            });
            return await PreviewTechnicalChangeAsync(nameof(TechnicalRole), null, requesterId,
                [ExecutionOperationTypes.Create], "{}", after, ct);
        }
        ApprovalPreviewDto result = new([]);
        await ProposeTechnicalRoleAsync(current!, definition, current!.Status == "Pending", ct,
            async (operations, before, after, token) =>
            {
                result = await PreviewTechnicalChangeAsync(nameof(TechnicalRole), current.InternalId, requesterId, operations, before, after, token);
            });
        return result;
    }

    public async Task<ApprovalPreviewDto> PreviewPermissionApprovalsAsync(Guid? id, SaveTechnicalPermissionModelRequest request,
        Guid requester, CancellationToken ct)
    {
        var requesterId = await ApprovalPreviewPresentation.RequireRequesterAsync(_db, requester, ct);
        var definition = await ResolvePermissionRequestAsync(request, ct);
        if (id is null)
        {
            await CatalogResourcePermissions.RequireAsync(_permissions, nameof(TechnicalPermission),
                TechnicalCreationActions(HasCustomOperations(definition.Operations)), ct);
            var scope = await ResolveTechnicalAccessScopeAsync(definition.InternalBusinessApplicationId, definition.InternalConnectorId, ct);
            return await PreviewTechnicalChangeAsync(nameof(TechnicalPermission), null, requesterId, [ExecutionOperationTypes.Create], "{}",
                JsonSerializer.Serialize(new { scope.BusinessApplicationId, scope.ConnectorId }), ct);
        }
        var current = await GetTechnicalPermissionAsync(id.Value, ct)
            ?? throw new InvalidOperationException("No se encontró el Permiso Técnico.");
        ApprovalPreviewDto result = new([]);
        await ProposeTechnicalPermissionAsync(current, definition, current.Status == "Pending", ct,
            async (operations, before, after, token) =>
            {
                result = await PreviewTechnicalChangeAsync(nameof(TechnicalPermission), current.InternalId, requesterId, operations, before, after, token);
            });
        return result;
    }

    private Task<ApprovalPreviewDto> PreviewTechnicalChangeAsync(string entityType, long? entityId, long requester,
        IReadOnlyList<string> operations, string beforeJson, string afterJson, CancellationToken ct)
    {
        var item = new ExecutionQueueItem
        {
            EntityType = entityType, EntityId = entityId, RequestedBySysUserId = requester,
            JobType = entityType == nameof(TechnicalRole) ? ExecutionQueueTypes.RoleModelApplication : ExecutionQueueTypes.PermissionModelApplication,
            OperationType = operations[0], PayloadJson = JsonSerializer.Serialize(new { beforeJson, afterJson })
        };
        return new ModelApprovalPreview(_db).ReadAsync(item, operations.Select(operation => new ModelChangePolicyScope(entityType, operation)).ToArray(), ct);
    }
}
