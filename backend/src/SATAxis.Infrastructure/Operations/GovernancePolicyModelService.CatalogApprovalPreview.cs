using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class GovernancePolicyModelService
{
    public async Task<UseCaseResponse> PreviewCatalogApprovalAsync(CatalogApprovalPreviewRequest request, Guid requesterId, CancellationToken ct)
    {
        if (request.Operation is not (ExecutionOperationTypes.Delete or ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate)
            || ModelBusinessActionCatalog.Find(request.EntityType, request.Operation) is null)
            return UseCaseResponse.BadRequest("La operación no admite una vista previa de catálogo.");

        var query = request.EntityType switch
        {
            nameof(BusinessApplication) => CatalogRecord(db.BusinessApplications, request.EntityId, ct),
            nameof(TechnicalRole) => CatalogRecord(db.TechnicalRoles, request.EntityId, ct),
            nameof(TechnicalPermission) => CatalogRecord(db.TechnicalPermissions, request.EntityId, ct),
            nameof(TechnicalPlatform) => CatalogRecord(db.TechnicalPlatforms, request.EntityId, ct),
            nameof(TechnicalConnection) => CatalogRecord(db.TechnicalConnections, request.EntityId, ct),
            nameof(Connector) => CatalogRecord(db.Connectors, request.EntityId, ct),
            nameof(Account) => CatalogRecord(db.Accounts, request.EntityId, ct),
            nameof(Person) => CatalogRecord(db.Persons, request.EntityId, ct),
            nameof(Position) => CatalogRecord(db.Positions, request.EntityId, ct),
            nameof(LaborRole) => CatalogRecord(db.LaborRoles, request.EntityId, ct),
            nameof(OrganizationUnit) => CatalogRecord(db.OrganizationUnits, request.EntityId, ct),
            nameof(OrganizationUnitType) => CatalogRecord(db.OrganizationUnitTypes, request.EntityId, ct),
            nameof(BusinessProcess) => CatalogRecord(db.BusinessProcesses, request.EntityId, ct),
            nameof(CostCenter) => CatalogRecord(db.CostCenters, request.EntityId, ct),
            _ => null
        };
        if (query is null) return UseCaseResponse.BadRequest("La entidad no admite una vista previa de catálogo.");
        var entity = await query;
        if (entity is null) return UseCaseResponse.NotFound("No se encontró el registro de la operación.");
        if (request.RowVersion is not null && request.RowVersion != Convert.ToBase64String(entity.RowVersion))
            return UseCaseResponse.Conflict("El registro cambió. Recargue los datos antes de confirmar la operación.");
        var requester = await db.SysUsers.AsNoTracking().Where(user => user.PublicId == requesterId && user.IsActive)
            .Select(user => (long?)user.Id).SingleOrDefaultAsync(ct);
        if (requester is null) return UseCaseResponse.Forbidden("Se necesita un Usuario del Sistema activo para consultar la aprobación.");

        var item = new ExecutionQueueItem
        {
            EntityType = request.EntityType,
            EntityId = entity.Id,
            OperationType = request.Operation,
            RequestedBySysUserId = requester,
            PayloadJson = "{}"
        };
        return UseCaseResponse.Ok(await new ModelApprovalPreview(db).ReadAsync(item, [new(request.EntityType, request.Operation)], ct));
    }

    private static Task<CatalogApprovalRecord?> CatalogRecord<TEntity>(DbSet<TEntity> table, Guid publicId, CancellationToken ct)
        where TEntity : PublicEntity
        => table.AsNoTracking().Where(x => x.PublicId == publicId)
            .Select(x => new CatalogApprovalRecord(x.Id, x.RowVersion)).SingleOrDefaultAsync(ct);

    private sealed record CatalogApprovalRecord(long Id, byte[] RowVersion);
}
