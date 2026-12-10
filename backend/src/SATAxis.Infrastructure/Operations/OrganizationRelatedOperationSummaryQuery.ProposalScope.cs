using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class OrganizationRelatedOperationSummaryQuery
{
    private sealed record ProposalReference(string EntityType, string ArrayPath, string? NestedPath, string ValuePath,
        string[] Values, string? ScopePath, string[]? ScopeValues);

    private static async Task<IQueryable<ExecutionQueueItem>> ScopedProposalQueueAsync(SataxisDbContext db, string ownerType,
        IReadOnlyDictionary<long, Guid> owners, IReadOnlyCollection<RelatedOperationSubject> subjects, string[] families, CancellationToken ct)
    {
        if (!db.Database.IsSqlServer()) return ExecutionQueueDependencyQuery.ReadCommitted(db).Where(task => families.Contains(task.EntityType));
        var references = new List<ProposalReference>();
        var ids = owners.Keys.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray();
        var publicIds = owners.Values.Select(id => id.ToString("D")).ToArray();
        void Add(string entity, string array, string path, IEnumerable<string> values, string? nested = null,
            string? scope = null, string[]? scopeValues = null)
        {
            var requested = values.Distinct().ToArray(); if (requested.Length == 0) return;
            // Los productores versionados usan PascalCase o camelCase sobre los mismos contratos tipados.
            static string Camel(string value) => Regex.Replace(value, "[A-Za-z][A-Za-z0-9]*", match => JsonNamingPolicy.CamelCase.ConvertName(match.Value));
            references.Add(new(entity, array, nested, path, requested, scope, scopeValues));
            references.Add(new(entity, Camel(array), nested is null ? null : Camel(nested), Camel(path), requested,
                scope is null ? null : Camel(scope), scopeValues));
        }
        if (ownerType is nameof(OrganizationUnit) or nameof(Position))
        {
            var pairs = subjects.Where(subject => subject.EntityType == nameof(OrganizationUnitPosition)).ToArray();
            var pairIds = pairs.Select(pair => pair.EntityId.ToString(CultureInfo.InvariantCulture)).ToArray();
            var pairPublic = pairs.Where(pair => pair.PublicId.HasValue).Select(pair => pair.PublicId!.Value.ToString("D")).ToArray();
            Add(nameof(Person), "$[0].OrganizationalAssignments", "$.OrganizationUnitPositionId", pairPublic);
            foreach (var entity in new[] { nameof(Person), nameof(PersonOrganizationalAssignment) })
                Add(entity, "$", "$.Assignment.OrganizationUnitPositionId", pairPublic);
            Add(nameof(PersonOrganizationalAssignment), "$[0].Periods", "$.OrganizationUnitPositionId", pairPublic);
            Add(nameof(PersonOrganizationalAssignment), "$", "$.TargetOrganizationUnitPositionId", pairIds);
            Add(nameof(PersonOrganizationalAssignment), "$", "$.MovementId", subjects.Where(subject => subject.EntityType == nameof(PersonOrganizationalMovement))
                .Select(subject => subject.EntityId.ToString(CultureInfo.InvariantCulture)));
            Add(nameof(PersonOrganizationalAssignment), "$", "$.ClosureMovementPlan.MovementId", subjects.Where(subject => subject.EntityType == nameof(PersonOrganizationalMovement))
                .Select(subject => subject.EntityId.ToString(CultureInfo.InvariantCulture)));
            if (ownerType == nameof(Position)) Add(nameof(OrganizationUnit), "$[0].Positions", "$.PositionId", publicIds);
            else
            {
                Add(nameof(OrganizationUnit), "$", "$.ParentId", publicIds);
                Add(nameof(OrganizationUnit), "$", "$.ParentOrganizationUnitId", ids);
            }
        }
        if (ownerType == nameof(LaborRole))
        {
            Add(nameof(OrganizationUnit), "$[0].Positions", "$", publicIds, "$.LaborRoleIds");
            Add(nameof(Position), "$[0].LaborRoleIds", "$", publicIds);
            Add(nameof(Position), "$[0].LaborRoles", "$.LaborRoleId", ids);
            Add(nameof(Person), "$[0].LaborRoleIds", "$", publicIds);
            foreach (var entity in new[] { nameof(Person), nameof(PersonAdditionalLaborRoleAssignment) }) Add(entity, "$", "$.LaborRoleId", publicIds);
        }
        if (ownerType == nameof(OrganizationUnitType)) Add(nameof(OrganizationUnit), "$", "$.OrganizationUnitTypeId", ids.Concat(publicIds));
        if (ownerType == nameof(CostCenter))
        {
            Add(nameof(Person), "$", "$.CostCenterId", ids);
            Add(nameof(Person), "$", "$.Person.CostCenterId", publicIds);
        }
        if (ownerType == nameof(BusinessProcess))
        {
            Add(nameof(AgileTribe), "$[0].BusinessProcessIds", "$", ids);
            Add(nameof(BusinessApplication), "$[0].Baseline.Profile.BusinessProcessIds", "$", publicIds);
            Add(nameof(BusinessApplication), "$[0].Definition.Application.BusinessProcessIds", "$", publicIds);
            Add(nameof(BusinessApplication), "$[0].BusinessProcessLinkIds", "$", subjects
                .Where(subject => subject.EntityType == nameof(BusinessApplicationBusinessProcess))
                .Select(subject => subject.EntityId.ToString(CultureInfo.InvariantCulture)));
        }
        var kind = ownerType switch { nameof(AgileTribe) => "Tribe", nameof(AgileSquad) => "Squad",
            nameof(AgileChapter) => "Chapter", nameof(AgileGuild) => "Guild", _ => null };
        if (kind is not null)
        {
            foreach (var entity in new[] { nameof(AgileStructureRoleConfiguration), nameof(PersonAgileRoleAssignment) }) Add(entity, "$", "$." + kind + "Id", ids);
            Add(nameof(Person), "$[0].AgileRoleAssignments", "$.StructureId", publicIds, scope: "$.StructureType", scopeValues: [kind]);
            if (kind == "Tribe") Add(nameof(AgileSquad), "$", "$.TribeId", ids);
        }
        if (ownerType == nameof(AgileRole))
        {
            foreach (var entity in new[] { nameof(AgileStructureRoleConfiguration), nameof(PersonAgileRoleAssignment) }) Add(entity, "$", "$.AgileRoleId", ids);
            Add(nameof(Person), "$[0].AgileRoleAssignments", "$.AgileRoleId", publicIds);
        }
        if (ownerType == nameof(AgileStructureRoleConfiguration))
        {
            var configurations = await (from configuration in db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AsNoTracking()
                join role in db.AgileRoles.IgnoreQueryFilters() on configuration.AgileRoleId equals role.Id
                where owners.Keys.Contains(configuration.Id)
                select new { configuration.StructureType, configuration.StructureId, configuration.AgileRoleId, RolePublicId = role.PublicId }).ToArrayAsync(ct);
            foreach (var family in configurations.GroupBy(item => item.StructureType))
            {
                var structureIds = family.Select(item => item.StructureId).ToArray();
                var structurePublicIds = family.Key switch
                {
                    "Tribe" => await db.AgileTribes.IgnoreQueryFilters().Where(item => structureIds.Contains(item.Id)).Select(item => item.PublicId).ToArrayAsync(ct),
                    "Squad" => await db.AgileSquads.IgnoreQueryFilters().Where(item => structureIds.Contains(item.Id)).Select(item => item.PublicId).ToArrayAsync(ct),
                    "Chapter" => await db.AgileChapters.IgnoreQueryFilters().Where(item => structureIds.Contains(item.Id)).Select(item => item.PublicId).ToArrayAsync(ct),
                    "Guild" => await db.AgileGuilds.IgnoreQueryFilters().Where(item => structureIds.Contains(item.Id)).Select(item => item.PublicId).ToArrayAsync(ct),
                    _ => []
                };
                foreach (var configuration in family)
                    Add(nameof(PersonAgileRoleAssignment), "$", "$.AgileRoleId", [configuration.AgileRoleId.ToString(CultureInfo.InvariantCulture)],
                        scope: "$." + family.Key + "Id", scopeValues: [configuration.StructureId.ToString(CultureInfo.InvariantCulture)]);
                Add(nameof(Person), "$[0].AgileRoleAssignments", "$.AgileRoleId", family.Select(item => item.RolePublicId.ToString("D")),
                    scope: "$.StructureId", scopeValues: structurePublicIds.Select(id => id.ToString("D")).ToArray());
            }
        }
        var probes = JsonSerializer.Serialize(references.DistinctBy(reference => JsonSerializer.Serialize(reference)), ProposalJson);
        var types = JsonSerializer.Serialize(families);
        var empty = "{}";
        return ExecutionQueueDependencyQuery.ReadCommittedProposalReferences(db, $"""
            SELECT q.* FROM [sataxis].[ExecutionQueueItem] q WITH (READCOMMITTED, FORCESEEK, INDEX(IX_ExecutionQueueItem_EntityIdentity))
            WHERE q.EntityType IN (SELECT value FROM OPENJSON({types}) WITH (value nvarchar(200) '$'))
            AND EXISTS (
                SELECT 1 FROM [sataxis].[AccessChangeEntitySnapshot] s
                CROSS APPLY OPENJSON({probes}) WITH (EntityType nvarchar(200) '$.entityType', ArrayPath nvarchar(400) '$.arrayPath',
                    NestedPath nvarchar(400) '$.nestedPath', ValuePath nvarchar(400) '$.valuePath', [Values] nvarchar(max) '$.values' AS JSON,
                    ScopePath nvarchar(400) '$.scopePath', ScopeValues nvarchar(max) '$.scopeValues' AS JSON) p
                OUTER APPLY OPENJSON(CASE WHEN ISJSON(q.PayloadJson)=1 THEN q.PayloadJson ELSE {empty} END)
                    WITH (ModelDefinition nvarchar(max) '$.modelDefinitionJson') model
                CROSS APPLY (VALUES (s.BeforeJson),(s.AfterJson),(model.ModelDefinition)) document(Json)
                CROSS APPLY OPENJSON('[' + CASE WHEN ISJSON(document.Json)=1 THEN document.Json ELSE {empty} END + ']',p.ArrayPath) firstRef
                OUTER APPLY OPENJSON(CASE WHEN p.NestedPath IS NOT NULL AND ISJSON(firstRef.value)=1 THEN firstRef.value ELSE '[]' END,
                    COALESCE(p.NestedPath,'$')) nestedRef
                CROSS APPLY (SELECT CASE WHEN p.NestedPath IS NULL THEN firstRef.value ELSE nestedRef.value END AS Json) element
                CROSS APPLY (SELECT CASE WHEN p.ValuePath='$' THEN element.Json ELSE JSON_VALUE(
                    CASE WHEN ISJSON(element.Json)=1 THEN element.Json ELSE {empty} END,p.ValuePath) END AS Id) reference
                CROSS APPLY OPENJSON(p.[Values]) requested
                WHERE s.ExecutionQueueItemId=q.Id AND s.EntityType=q.EntityType AND s.EntityId=q.EntityId AND s.IsDeleted=0 AND p.EntityType=q.EntityType
                    AND reference.Id COLLATE Latin1_General_100_CI_AS = requested.value COLLATE Latin1_General_100_CI_AS
                    AND (p.ScopePath IS NULL OR EXISTS (SELECT 1 FROM OPENJSON(p.ScopeValues) scopeValue WHERE scopeValue.value COLLATE Latin1_General_100_CI_AS
                        = JSON_VALUE(CASE WHEN ISJSON(element.Json)=1 THEN element.Json ELSE {empty} END,p.ScopePath) COLLATE Latin1_General_100_CI_AS))
            )
            """);
    }
}
