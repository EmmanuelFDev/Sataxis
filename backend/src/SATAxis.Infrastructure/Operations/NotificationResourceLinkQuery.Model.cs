using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Domain.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using static SATAxis.Infrastructure.Operations.NotificationEventResources;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class NotificationResourceLinkQuery
{
    private async Task AddModelResourcesAsync(ExecutionQueueItem item, CancellationToken ct)
    {
        if (!GovernedExecutionQueueJobTypes.Contains(item.JobType)) return;
        var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleOrDefaultAsync(x => x.ExecutionQueueItemId == item.Id, ct);
        var before = snapshot?.BeforeJson ?? ReadText(item.PayloadJson, "beforeJson");
        var after = snapshot?.AfterJson ?? ReadText(item.PayloadJson, "afterJson");
        await AddModelResourcesAsync(item.EntityType, item.PayloadJson, before, after, ct);
    }

    private async Task AddModelResourcesAsync(string? entityType, string payload, string? before, string? after, CancellationToken ct)
    {
        foreach (var json in new[] { before, after })
        {
            foreach (var (field, type) in new[]
            {
                ("personId", nameof(Person)), ("positionId", nameof(Position)), ("organizationUnitId", nameof(OrganizationUnit)),
                ("laborRoleId", nameof(LaborRole)), ("agileRoleId", nameof(AgileRole)), ("businessApplicationId", nameof(BusinessApplication)),
                ("connectorId", nameof(Connector)), ("tribeId", nameof(AgileTribe)), ("squadId", nameof(AgileSquad)),
                ("chapterId", nameof(AgileChapter)), ("guildId", nameof(AgileGuild))
            }) await AddCatalogAsync(type, ReadLong(json, field), ct);
            await AddPositionResourcesAsync(ReadLong(json, "organizationUnitPositionId"), ct);
            if (ReadText(payload, "operationVariant") == ManualBusinessActionService.Variant)
            {
                using var manual = ModelDocument(json);
                await AddCatalogAsync(nameof(Person), await PublicInternalIdAsync<Person>(manual.RootElement, "personId", ct), ct);
                await AddCatalogAsync(nameof(Account), await PublicInternalIdAsync<Account>(manual.RootElement, "accountId", ct), ct);
                await AddCatalogAsync(nameof(BusinessApplication), await PublicInternalIdAsync<BusinessApplication>(manual.RootElement, "businessApplicationId", ct), ct);
                await AddCatalogAsync(nameof(Connector), await PublicInternalIdAsync<Connector>(manual.RootElement, "connectorId", ct), ct);
                await AddCatalogAsync(nameof(TechnicalRole), await PublicInternalIdAsync<TechnicalRole>(manual.RootElement, "technicalRoleId", ct), ct);
                await AddCatalogAsync(nameof(TechnicalPermission), await PublicInternalIdAsync<TechnicalPermission>(manual.RootElement, "technicalPermissionId", ct), ct);
            }
            if (entityType == nameof(Account))
            {
                using var document = ModelDocument(json);
                await AddCatalogAsync(nameof(Person), await PublicInternalIdAsync<Person>(document.RootElement, "personId", ct), ct);
            }
        }
        var definition = ReadText(payload, "modelDefinitionJson");
        await AddPositionResourcesAsync(ReadLong(definition, "TargetOrganizationUnitPositionId"), ct);
        var variant = ReadText(payload, "operationVariant");
        if (variant == PersonDefinitionModelCommand.OrganizationalAssignment)
        {
            using var document = ModelDocument(after);
            var assignment = ModelChangeReviewProjection.Property(document.RootElement, "assignment");
            var pairId = await PublicInternalIdAsync<OrganizationUnitPosition>(assignment, "organizationUnitPositionId", ct);
            await AddPositionResourcesAsync(pairId, ct);
        }
        if (variant == PersonDefinitionModelCommand.AdditionalRole)
        {
            using var document = ModelDocument(after);
            await AddCatalogAsync(nameof(LaborRole), await PublicInternalIdAsync<LaborRole>(document.RootElement, "laborRoleId", ct), ct);
        }
        if (variant == OrganizationalPlanOperations.CompensateMovement && ReadLong(definition, "MovementId") is { } movementId)
        {
            var personId = ReadLong(before, "personId") ?? ReadLong(after, "personId");
            var pairId = await (from movement in db.PersonOrganizationalMovements.IgnoreQueryFilters().AsNoTracking()
                                join assignment in db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
                                    on movement.SourceAssignmentId equals assignment.Id
                                where movement.Id == movementId && movement.PersonId == personId
                                select (long?)assignment.OrganizationUnitPositionId).SingleOrDefaultAsync(ct);
            await AddPositionResourcesAsync(pairId, ct);
        }
    }

    private async Task<long?> PublicInternalIdAsync<T>(JsonElement root, string property, CancellationToken ct) where T : PublicEntity
    {
        if (!Guid.TryParse(ModelChangeReviewProjection.Text(ModelChangeReviewProjection.Property(root, property)), out var id)) return null;
        return await db.Set<T>().AsNoTracking().Where(x => x.PublicId == id).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
    }

    private static JsonDocument ModelDocument(string? json)
    {
        try { return JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json); }
        catch (JsonException) { return JsonDocument.Parse("{}"); }
    }

    private async Task AddPositionResourcesAsync(long? id, CancellationToken ct)
    {
        if (!id.HasValue) return;
        var position = await db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (position is null) return;
        await AddCatalogAsync(nameof(OrganizationUnit), position.OrganizationUnitId, ct);
        await AddCatalogAsync(nameof(Position), position.PositionId, ct);
    }
}
