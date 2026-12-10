using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class AccessRemediationRequesterResolver
{
    private static async Task<long?> ScheduledRequesterAsync(SataxisDbContext db, ExecutionQueueItem origin, CancellationToken ct)
    {
        if (origin.RequestSource == TechnicalAccessExpirationRegistration.Source)
        {
            using var payload = JsonDocument.Parse(origin.PayloadJson);
            var roleIds = payload.RootElement.GetProperty("roleSourceIds").Deserialize<long[]>() ?? [];
            var permissionIds = payload.RootElement.GetProperty("permissionSourceIds").Deserialize<long[]>() ?? [];
            var sources = await db.AccountTechnicalRoleAssignmentSources.AsNoTracking().IgnoreQueryFilters()
                .Where(x => roleIds.Contains(x.Id)).Select(x => new ExpiringSource(x.SourceType, x.SourceReference, x.ValidUntil,
                    x.AccountTechnicalRoleAssignment.TechnicalRoleId, null, x.RequestedTechnicalRoleId))
                .ToListAsync(ct);
            sources.AddRange(await db.AccountTechnicalPermissionAssignmentSources.AsNoTracking().IgnoreQueryFilters()
                .Where(x => permissionIds.Contains(x.Id)).Select(x => new ExpiringSource(x.SourceType, x.SourceReference, x.ValidUntil,
                    null, x.AccountTechnicalPermissionAssignment.TechnicalPermissionId, x.RequestedTechnicalRoleId)).ToListAsync(ct));
            foreach (var source in sources.OrderByDescending(x => x.End).ThenBy(x => x.Type, StringComparer.Ordinal).ThenBy(x => x.Reference, StringComparer.Ordinal))
            {
                if (!long.TryParse(source.Reference, NumberStyles.None, CultureInfo.InvariantCulture, out var sourceId)) continue;
                var owner = await BoundaryRequesterAsync(db, payload.RootElement.GetProperty("personId").GetInt64(), source, sourceId, ct);
                if (owner.Found) return owner.Requester;
                if (await SourceRequesterAsync(db, source.Type, sourceId, source.End ?? origin.AvailableAt, ct) is long requester)
                    return requester;
            }
            return null;
        }
        var sourceType = origin.EntityType;
        if (origin.RequestSource == "SATAxis.AgileExpiration") sourceType = sourceType.Split(':').ElementAtOrDefault(1) ?? sourceType;
        if (sourceType.StartsWith("AccessPolicyExceptionExpiration:", StringComparison.Ordinal)) sourceType = nameof(AccessPolicyException);
        if (origin.EntityId is not long entityId) return null;
        using var definition = JsonDocument.Parse(origin.PayloadJson);
        var end = origin.AvailableAt;
        if (definition.RootElement.TryGetProperty("expirationAt", out var boundary) && boundary.TryGetDateTimeOffset(out var date)) end = date;
        else if (definition.RootElement.TryGetProperty("afterJson", out var after) && after.ValueKind == JsonValueKind.String
            && TemporalValidityAuthorization.TryEnd(after.GetString()!, out var plannedEnd) && plannedEnd.HasValue) end = plannedEnd.Value;
        return await SourceRequesterAsync(db, sourceType, entityId, end, ct);
    }

    private static async Task<long?> SourceRequesterAsync(SataxisDbContext db, string type, long id, DateTimeOffset boundary, CancellationToken ct)
    {
        if (type == TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow)
        {
            var version = await (from row in db.SecurityMatrixRows.AsNoTracking().IgnoreQueryFilters()
                join current in db.SecurityMatrixVersions.AsNoTracking().IgnoreQueryFilters() on row.SecurityMatrixVersionId equals current.Id
                where row.Id == id select new { current.SecurityMatrixId, current.PublicId }).SingleOrDefaultAsync(ct);
            if (version is not null)
            {
                var publications = await db.AccessChangeEntitySnapshots.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => x.EntityType == nameof(SecurityMatrix) && x.EntityId == version.SecurityMatrixId && x.AppliedAt != null && x.RevertedAt == null)
                    .OrderByDescending(x => x.AppliedAt).ThenByDescending(x => x.Id).ToArrayAsync(ct);
                foreach (var publication in publications)
                {
                    using var published = JsonDocument.Parse(publication.AfterJson);
                    if (published.RootElement.TryGetProperty("VersionId", out var versionId) && versionId.TryGetGuid(out var publicId) && publicId == version.PublicId)
                        return await RegisteredRequesterAsync(db, publication.ExecutionQueueItemId, ct);
                }
            }
        }
        var snapshots = await db.AccessChangeEntitySnapshots.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.EntityType == type && x.EntityId == id && x.AppliedAt != null && x.RevertedAt == null)
            .OrderByDescending(x => x.AppliedAt).ThenByDescending(x => x.Id).ToArrayAsync(ct);
        foreach (var snapshot in snapshots)
        {
            if (!TemporalValidityAuthorization.TryEnd(snapshot.AfterJson, out var end) || end != boundary) continue;
            if (TemporalValidityAuthorization.TryEnd(snapshot.BeforeJson, out var before) && before == end) continue;
            return await RegisteredRequesterAsync(db, snapshot.ExecutionQueueItemId, ct);
        }
        // Las altas integrales de Identidad guardan la fotografía en la Identidad;
        // su continuación conserva la asignación concreta y el padre que la solicitó.
        var continuation = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.EntityType == type && x.EntityId == id && x.ParentExecutionQueueItemId != null
                && x.RequestSource == "SATAxis.PersonDefinition")
            .OrderBy(x => x.Id).Select(x => x.ParentExecutionQueueItemId).FirstOrDefaultAsync(ct);
        if (continuation.HasValue) return await ForOriginAsync(db, continuation.Value, ct);
        var clocks = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.EntityId == id && (x.EntityType == type || x.EntityType.StartsWith("AgileExpiration:" + type + ":"))
                && (x.RequestSource == "SATAxis.AgileExpiration" || x.RequestSource == "SATAxis.FormalOrganizationExpiration"
                    || x.RequestSource == AdditionalLaborRoleRemovalRegistration.ExpirationSource))
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).ToArrayAsync(ct);
        foreach (var clock in clocks)
        {
            using var clockPayload = JsonDocument.Parse(clock.PayloadJson);
            if (!clockPayload.RootElement.TryGetProperty("expirationAt", out var due) || !due.TryGetDateTimeOffset(out var planned) || planned != boundary) continue;
            if (clockPayload.RootElement.TryGetProperty("authorizingTaskPublicId", out var authorization) && authorization.ValueKind != JsonValueKind.Null)
            {
                if (!authorization.TryGetGuid(out var publicId)) throw new InvalidOperationException("El vencimiento no conserva una autorización de origen válida.");
                return await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
                    .Where(x => x.PublicId == publicId).Select(x => x.RequestedBySysUserId ?? x.CreatedBySysUserId).SingleAsync(ct);
            }
            if ((clock.RequestedBySysUserId ?? clock.CreatedBySysUserId) is long owner) return owner;
        }
        return type switch
        {
            nameof(PersonOrganizationalAssignment) => await CreatorAsync<PersonOrganizationalAssignment>(db, id, ct),
            nameof(PersonAdditionalLaborRoleAssignment) => await CreatorAsync<PersonAdditionalLaborRoleAssignment>(db, id, ct),
            nameof(PersonAgileRoleAssignment) => await CreatorAsync<PersonAgileRoleAssignment>(db, id, ct),
            nameof(AgileTribe) => await CreatorAsync<AgileTribe>(db, id, ct),
            nameof(AgileSquad) => await CreatorAsync<AgileSquad>(db, id, ct),
            nameof(AgileRole) => await CreatorAsync<AgileRole>(db, id, ct),
            nameof(AgileStructureRoleConfiguration) => await CreatorAsync<AgileStructureRoleConfiguration>(db, id, ct),
            nameof(PositionLaborRole) => await CreatorAsync<PositionLaborRole>(db, id, ct),
            nameof(OrganizationUnitPositionLaborRole) => await CreatorAsync<OrganizationUnitPositionLaborRole>(db, id, ct),
            nameof(SecurityMatrixRow) => await CreatorAsync<SecurityMatrixRow>(db, id, ct),
            nameof(AccessPolicyException) => await CreatorAsync<AccessPolicyException>(db, id, ct),
            _ => null
        };
    }

    private static async Task<long?> RegisteredRequesterAsync(SataxisDbContext db, long id, CancellationToken ct)
        => await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == id).Select(x => x.RequestedBySysUserId ?? x.CreatedBySysUserId).SingleOrDefaultAsync(ct);

    private static Task<long?> CreatorAsync<TEntity>(SataxisDbContext db, long id, CancellationToken ct) where TEntity : BaseEntity
        => db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters().Where(x => x.Id == id).Select(x => x.CreatedBySysUserId).SingleOrDefaultAsync(ct);

    private sealed record ExpiringSource(string Type, string Reference, DateTimeOffset? End, long? RoleId, long? PermissionId, long? RequestedRoleId);
}
