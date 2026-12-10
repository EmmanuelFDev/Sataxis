using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class TechnicalRelatedOperationSummaryQuery
{
    private sealed record Probe(string EntityType, string ArrayPath, string? NestedPath, string ValuePath, string[] Values);

    private static IQueryable<ExecutionQueueItem> ScopeProposals(SataxisDbContext db, string type, string[] direct,
        string[] applicationRoles, string[] applicationPermissions, out string[] families)
    {
        var probes = new List<Probe>();
        void Add(string entity, string array, string path, string[] values, string? nested = null)
        {
            if (values.Length == 0) return;
            static string Camel(string value) => Regex.Replace(value, "[A-Za-z][A-Za-z0-9]*", match => JsonNamingPolicy.CamelCase.ConvertName(match.Value));
            probes.Add(new(entity, array, nested, path, values));
            probes.Add(new(entity, Camel(array), nested is null ? null : Camel(nested), Camel(path), values));
        }
        if (type == nameof(BusinessApplication))
        {
            Add(nameof(TechnicalRole), "$[0].RoleRelations", "$.ContributingTechnicalRoleId", applicationRoles);
            Add(nameof(TechnicalRole), "$[0].TechnicalPermissionIds", "$", applicationPermissions);
        }
        foreach (var entity in new[] { nameof(TechnicalRole), nameof(TechnicalPermission) })
        {
            if (type == nameof(BusinessApplication)) Add(entity, "$", "$.BusinessApplicationId", direct);
            if (type == nameof(TechnicalAccessResource)) Add(entity, "$", "$.TechnicalAccessResourceId", direct);
        }
        if (type == nameof(TechnicalRole)) Add(nameof(BusinessApplication), "$[0].Definition.Roles", "$.Id", direct);
        if (type == nameof(TechnicalPermission)) Add(nameof(BusinessApplication), "$[0].Definition.Permissions", "$.Id", direct);
        if (type == nameof(TechnicalAccessResource))
            foreach (var family in new[] { "Roles", "Permissions" })
            {
                Add(nameof(BusinessApplication), "$[0].Definition." + family, "$.Definition.TechnicalAccessResourceId", direct);
                Add(nameof(BusinessApplication), "$[0].Baseline." + family, "$.TechnicalAccessResourceId", direct);
            }
        families = probes.Select(probe => probe.EntityType).Distinct().ToArray();
        if (families.Length == 0) return ExecutionQueueDependencyQuery.ReadCommitted(db).Where(task => false);
        if (!db.Database.IsSqlServer())
        {
            var selectedFamilies = families;
            return ExecutionQueueDependencyQuery.ReadCommitted(db).Where(task => selectedFamilies.Contains(task.EntityType));
        }
        var references = JsonSerializer.Serialize(probes.DistinctBy(probe => JsonSerializer.Serialize(probe)), ProposalJson);
        var entityTypes = JsonSerializer.Serialize(families);
        var empty = "{}";
        return ExecutionQueueDependencyQuery.ReadCommittedProposalReferences(db, $"""
            SELECT q.* FROM [sataxis].[ExecutionQueueItem] q WITH (READCOMMITTED, FORCESEEK, INDEX(IX_ExecutionQueueItem_EntityIdentity))
            WHERE q.EntityType IN (SELECT value FROM OPENJSON({entityTypes}) WITH (value nvarchar(200) '$'))
              AND EXISTS (
                SELECT 1 FROM [sataxis].[AccessChangeEntitySnapshot] s
                CROSS APPLY OPENJSON({references}) WITH (EntityType nvarchar(200) '$.entityType', ArrayPath nvarchar(400) '$.arrayPath',
                    NestedPath nvarchar(400) '$.nestedPath', ValuePath nvarchar(400) '$.valuePath', [Values] nvarchar(max) '$.values' AS JSON) p
                CROSS APPLY (VALUES (s.BeforeJson),(s.AfterJson)) document(Json)
                CROSS APPLY OPENJSON('[' + CASE WHEN ISJSON(document.Json)=1 THEN document.Json ELSE {empty} END + ']',p.ArrayPath) firstRef
                OUTER APPLY OPENJSON(CASE WHEN p.NestedPath IS NOT NULL AND ISJSON(firstRef.value)=1 THEN firstRef.value ELSE '[]' END,
                    COALESCE(p.NestedPath,'$')) nestedRef
                CROSS APPLY (SELECT CASE WHEN p.NestedPath IS NULL THEN firstRef.value ELSE nestedRef.value END AS Json) element
                CROSS APPLY (SELECT CASE WHEN p.ValuePath='$' THEN element.Json ELSE JSON_VALUE(
                    CASE WHEN ISJSON(element.Json)=1 THEN element.Json ELSE {empty} END,p.ValuePath) END AS Id) reference
                CROSS APPLY OPENJSON(p.[Values]) requested
                WHERE s.ExecutionQueueItemId=q.Id AND s.EntityType=q.EntityType AND s.EntityId=q.EntityId AND s.IsDeleted=0 AND p.EntityType=q.EntityType
                    AND reference.Id COLLATE Latin1_General_100_CI_AS = requested.value COLLATE Latin1_General_100_CI_AS
              )
            """);
    }
}
