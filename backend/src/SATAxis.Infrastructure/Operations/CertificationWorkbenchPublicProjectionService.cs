using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchPublicProjectionService
{
    private readonly IApplicationDataSession _db;

    internal CertificationWorkbenchPublicProjectionService(
        IApplicationDataSession db
    )
    {
        _db = db;
    }

    internal IQueryable<AccessDeviationResponse> ProjectPublicAccessDeviations(
        IQueryable<AccessDeviation> query
    )
    {
        return query.Select(deviation => new AccessDeviationResponse(
            deviation.PublicId,
            deviation.DeviationNumber,
            deviation.AccessReconciliationRunId.HasValue
                ? _db.QueryAll<AccessReconciliationRun>()
                    .Where(entity => entity.Id == deviation.AccessReconciliationRunId.Value)
                    .Select(entity => (Guid?)entity.PublicId)
                    .FirstOrDefault()
                : null,
            deviation.CertificationCampaignId.HasValue
                ? _db.QueryAll<CertificationCampaign>()
                    .Where(entity => entity.Id == deviation.CertificationCampaignId.Value)
                    .Select(entity => (Guid?)entity.PublicId)
                    .FirstOrDefault()
                : null,
            deviation.CertificationItemId.HasValue
                ? _db.QueryAll<CertificationItem>()
                    .Where(entity => entity.Id == deviation.CertificationItemId.Value)
                    .Select(entity => (Guid?)entity.PublicId)
                    .FirstOrDefault()
                : null,
            deviation.DeviationType,
            deviation.Status,
            deviation.Severity,
            deviation.PersonId.HasValue
                ? _db.QueryAll<Person>()
                    .Where(entity => entity.Id == deviation.PersonId.Value)
                    .Select(entity => (Guid?)entity.PublicId)
                    .FirstOrDefault()
                : null,
            deviation.AccountId.HasValue
                ? _db.QueryAll<Account>()
                    .Where(entity => entity.Id == deviation.AccountId.Value)
                    .Select(entity => (Guid?)entity.PublicId)
                    .FirstOrDefault()
                : null,
            deviation.TechnicalPlatformId.HasValue
                ? _db.QueryAll<TechnicalPlatform>()
                    .Where(entity => entity.Id == deviation.TechnicalPlatformId.Value)
                    .Select(entity => (Guid?)entity.PublicId)
                    .FirstOrDefault()
                : null,
            deviation.BusinessApplicationId.HasValue
                ? _db.QueryAll<BusinessApplication>()
                    .Where(entity => entity.Id == deviation.BusinessApplicationId.Value)
                    .Select(entity => (Guid?)entity.PublicId)
                    .FirstOrDefault()
                : null,
            deviation.TechnicalRoleId.HasValue
                ? _db.QueryAll<TechnicalRole>()
                    .Where(entity => entity.Id == deviation.TechnicalRoleId.Value)
                    .Select(entity => (Guid?)entity.PublicId)
                    .FirstOrDefault()
                : null,
            deviation.TechnicalPermissionId.HasValue
                ? _db.QueryAll<TechnicalPermission>()
                    .Where(entity => entity.Id == deviation.TechnicalPermissionId.Value)
                    .Select(entity => (Guid?)entity.PublicId)
                    .FirstOrDefault()
                : null,
            deviation.AssignedSysUserId.HasValue
                ? _db.QueryAll<SysUser>()
                    .Where(entity => entity.Id == deviation.AssignedSysUserId.Value)
                    .Select(entity => (Guid?)entity.PublicId)
                    .FirstOrDefault()
                : null,
            deviation.DueDate,
            deviation.Description,
            deviation.RecommendedAction,
            deviation.ResolutionNotes,
            deviation.CreatedAt,
            deviation.CreatedBySysUserId.HasValue
                ? _db.QueryAll<SysUser>()
                    .Where(entity => entity.Id == deviation.CreatedBySysUserId.Value)
                    .Select(entity => (Guid?)entity.PublicId)
                    .FirstOrDefault()
                : null,
            deviation.UpdatedAt,
            deviation.UpdatedBySysUserId.HasValue
                ? _db.QueryAll<SysUser>()
                    .Where(entity => entity.Id == deviation.UpdatedBySysUserId.Value)
                    .Select(entity => (Guid?)entity.PublicId)
                    .FirstOrDefault()
                : null,
            deviation.DeletedAt,
            deviation.DeletedBySysUserId.HasValue
                ? _db.QueryAll<SysUser>()
                    .Where(entity => entity.Id == deviation.DeletedBySysUserId.Value)
                    .Select(entity => (Guid?)entity.PublicId)
                    .FirstOrDefault()
                : null,
            deviation.IsDeleted,
            deviation.RowVersion,
            deviation.BusinessApplicationConnectorId.HasValue
                ? _db.QueryAll<BusinessApplicationConnector>()
                    .Where(link => link.Id == deviation.BusinessApplicationConnectorId.Value)
                    .Select(link => _db.QueryAll<Connector>()
                        .Where(connector => connector.Id == link.ConnectorId)
                        .Select(connector => (Guid?)connector.PublicId)
                        .FirstOrDefault())
                    .FirstOrDefault()
                : null
        ));
    }
}
