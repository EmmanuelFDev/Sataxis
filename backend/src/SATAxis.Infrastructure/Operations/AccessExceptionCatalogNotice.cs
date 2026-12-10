using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal static class AccessExceptionCatalogNotice
{
    internal static async Task CaptureAsync(SataxisDbContext db, AccessPolicyException exception,
        IReadOnlyCollection<string> operations, long? modelTaskId, Guid? reconciliationId, CancellationToken ct,
        AccessPolicyExceptionChangeSnapshot? before = null, AccessPolicyExceptionChangeSnapshot? after = null)
    {
        var reconciliation = reconciliationId.HasValue
            ? await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().SingleAsync(x => x.PublicId == reconciliationId, ct) : null;
        var taskId = modelTaskId ?? reconciliation?.Id;
        var people = reconciliation is null ? [] : PolicyAccessReconciliationCheckpoint.Read(reconciliation.ResultJson)?.PersonScopes.Keys.ToArray() ?? [];
        await FormalCatalogNotice.CaptureAsync(db, exception, operations, people, ct, taskId,
            contextualRecipients: await RecipientsAsync(db, exception, ct), beforeValues: before, afterValues: after);
    }

    internal static async Task<Dictionary<long, string>> RecipientsAsync(SataxisDbContext db, AccessPolicyException exception, CancellationToken ct)
    {
        var target = exception.AccessDeviationId.HasValue
            ? await db.AccessDeviations.IgnoreQueryFilters().Where(x => x.Id == exception.AccessDeviationId)
                .Select(x => new { x.TechnicalRoleId, x.TechnicalPermissionId }).SingleOrDefaultAsync(ct)
            : await db.CertificationItems.IgnoreQueryFilters().Where(x => x.Id == exception.CertificationItemId)
                .Select(x => new { x.TechnicalRoleId, x.TechnicalPermissionId }).SingleOrDefaultAsync(ct);
        return await TargetRecipientsAsync(db, target?.TechnicalRoleId, target?.TechnicalPermissionId, ct);
    }

    internal static async Task<Dictionary<long, string>> TargetRecipientsAsync(SataxisDbContext db, long? technicalRoleId, long? technicalPermissionId, CancellationToken ct)
    {
        var destinations = new List<(Guid ApplicationId, Guid ConnectorId)>();
        if (technicalRoleId is { } roleId)
        {
            var roles = await new TechnicalAccessCatalogService(db).ReadRoleDestinationsAsync([roleId], ct);
            destinations.AddRange(roles[roleId].Select(x => (x.BusinessApplicationId, x.ConnectorId)));
        }
        if (technicalPermissionId is { } permissionId)
        {
            var permission = await db.TechnicalPermissions.IgnoreQueryFilters().Where(x => x.Id == permissionId)
                .Select(x => new { Application = x.BusinessApplication!.PublicId, Connector = x.Connector!.PublicId }).SingleAsync(ct);
            destinations.Add((permission.Application, permission.Connector));
        }
        return await TechnicalCatalogNotice.RecipientsAsync(db, destinations, ct);
    }
}
