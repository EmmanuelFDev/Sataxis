using System.Data;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    // SQL Server debe usar los mismos bytes UTF-8 que SHA256 en el proyector canónico.
    private static string HierarchySqlKey(string path)
        => $"LOWER(CONVERT(varchar(64),HASHBYTES('SHA2_256',CONVERT(varchar(max),({path}) COLLATE Latin1_General_100_BIN2_UTF8)),2))";

    private async Task WriteHierarchyPlacementsAsync(HierarchyReadTables t, PersonQueryTables contexts, CancellationToken ct, string search = "")
    {
        using var output = new DataTable();
        output.Columns.Add("Ordinal", typeof(long)); output.Columns.Add("PersonId", typeof(long));
        output.Columns.Add("PersonPublicId",typeof(Guid)); output.Columns.Add("PersonMatches",typeof(bool));
        output.Columns.Add("PathKey",typeof(string)); output.Columns.Add("ParentPathKey",typeof(string));
        foreach (var name in new[] { "Path", "ParentPath", "Type", "Code", "Name" }) output.Columns.Add(name, typeof(string));
        output.Columns.Add("Additional", typeof(bool)); output.Columns.Add("HasChildren", typeof(bool));
        output.Columns.Add("NameOrder", typeof(byte[]));
        long cursor = 0, ordinal = 0; var size = 256;
        while (true)
        {
            var rows = new List<(long Ordinal, CertificationPersonContextSnapshot Person)>(size);
            using var budget = ReportReadBudget.Begin();
            try
            {
                await using var command = PersonQueryCommand($"""
                    SELECT TOP(@size) c.Ordinal,c.Body FROM {contexts.Contexts} c
                    JOIN(SELECT PersonId,MIN(Ordinal) Ordinal FROM {contexts.Keys} GROUP BY PersonId) p ON p.Ordinal=c.Ordinal
                    WHERE c.Ordinal>@cursor ORDER BY c.Ordinal;
                    """, ("@size", size), ("@cursor", cursor));
                await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
                while (await reader.ReadAsync(ct)) rows.Add((reader.GetInt64(0),
                    JsonSerializer.Deserialize<CertificationPersonContextSnapshot>(reader.GetString(1), PersonQueryJson)
                        ?? throw new InvalidOperationException("No se pudo leer la ubicación histórica de la Persona.")));
            }
            catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
            { size = Math.Max(1, size / 2); continue; }
            if (rows.Count == 0) break;
            long characters = 0;
            foreach (var (_, person) in rows)
                foreach (var node in CertificationHierarchyProjection.DescribePlacementNodes(person))
                {
                    output.Rows.Add(++ordinal, person.PersonId, person.PersonPublicId,
                        search.Length > 0 && (PersonNameSearch.ContainsEitherOrder(
                            string.IsNullOrWhiteSpace(person.PersonName)?"Identidad sin nombre":person.PersonName.Trim(),search)
                            || HierarchyContains(person.EmployeeNumber,search)),
                        CertificationHierarchyProjection.NodeKey(node.Path),
                        node.ParentPath.Length == 0 ? "" : CertificationHierarchyProjection.NodeKey(node.ParentPath),
                        node.Path, node.ParentPath, node.Type, node.Code, node.Name,
                        node.Additional, node.HasChildren, HierarchyOrder(node.Name));
                    characters += node.Path.Length + node.ParentPath.Length + node.Name.Length + node.Code.Length;
                    if (output.Rows.Count >= 512 || characters >= 1_048_576)
                    { await WritePersonQueryBatchAsync(t.Placements, output, ct); characters = 0; }
                }
            await WritePersonQueryBatchAsync(t.Placements, output, ct);
            cursor = rows[^1].Ordinal;
        }
    }

    private async Task<CertificationHierarchyBranch?> ReadHierarchyBranchAsync(HierarchyReadTables t, string key, CancellationToken ct)
    {
        using var budget = ReportReadBudget.Begin();
        await using var command = PersonQueryCommand($"SELECT Body FROM {t.Branches} WHERE AppKey=@key;", ("@key", key.Trim().ToLowerInvariant()));
        await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
        return await reader.ReadAsync(ct) ? JsonSerializer.Deserialize<CertificationHierarchyBranch>(reader.GetString(0), PersonQueryJson) : null;
    }

    private async Task<bool> PrepareHierarchyNodesAsync(HierarchyReadTables t, PersonQueryTables contexts,
        CertificationHierarchyQuery query, CancellationToken ct)
    {
        var parent = query.ParentKey?.Trim().ToLowerInvariant() ?? "";
        // Las dos primeras alturas no necesitan construir ninguna ubicación organizativa.
        if (parent.Length == 0)
        {
            await using var root = PersonQueryCommand($"""
                WITH platforms AS(SELECT *,ROW_NUMBER() OVER(PARTITION BY PlatformKey ORDER BY Ordinal) firstPlatform FROM {t.Branches})
                INSERT INTO {t.Nodes}
                SELECT PlatformKey,'',NULL,PlatformKey,N'','TechnicalPlatform',
                    labels.Code,labels.Name,0,1,NULL,PlatformOrder,PlatformOrdinal
                FROM platforms CROSS APPLY OPENJSON(PlatformBody) WITH(
                    Code nvarchar(max) '$.TechnicalPlatformCode',Name nvarchar(max) '$.TechnicalPlatformName') labels WHERE firstPlatform=1;
                """);
            await root.ExecuteNonQueryAsync(ct);
            return true;
        }
        await using (var platform = PersonQueryCommand($"SELECT COUNT_BIG(*) FROM {t.Branches} WHERE PlatformKey=@key;", ("@key", parent)))
            if ((long)(await platform.ExecuteScalarAsync(ct))! > 0)
            {
                await using var applications = PersonQueryCommand($"""
                    INSERT INTO {t.Nodes}
                    SELECT AppKey,PlatformKey,AppKey,PlatformKey,N'','Application',
                        labels.Code,labels.Name,0,
                        CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM {contexts.Keys}) THEN 1 ELSE 0 END),NULL,AppOrder,Ordinal
                    FROM {t.Branches} CROSS APPLY OPENJSON(Body) WITH(
                        Code nvarchar(max) '$.ApplicationCode',Name nvarchar(max) '$.ApplicationName') labels WHERE PlatformKey=@parent;
                    """, ("@parent", parent));
                await applications.ExecuteNonQueryAsync(ct);
                return true;
            }
        var branch = await ReadHierarchyBranchAsync(t, parent, ct);
        if (branch is null && !string.IsNullOrWhiteSpace(query.ApplicationKey))
            branch = await ReadHierarchyBranchAsync(t, query.ApplicationKey, ct);
        if (branch is null && !string.IsNullOrWhiteSpace(query.ApplicationKey)) return false;
        await WriteHierarchyPlacementsAsync(t, contexts, ct);
        if (branch is null && string.IsNullOrWhiteSpace(query.ApplicationKey))
        {
            // Compatibilidad con clientes sin pista de Aplicación. Sólo SQL explora
            // las claves posibles; no se crea el producto Aplicaciones x Personas en .NET.
            await using var resolve = PersonQueryCommand($"""
                SELECT TOP(1) b.Body FROM {t.Branches} b
                CROSS APPLY OPENJSON(b.Body) WITH(ApplicationPath nvarchar(max) '$.ApplicationPath') a
                WHERE EXISTS(SELECT 1 FROM {t.Placements} p
                    WHERE {HierarchySqlKey("a.ApplicationPath+N'/'+p.Path") }=@parent) ORDER BY b.Ordinal;
                """, ("@parent", parent));
            using var budget = ReportReadBudget.Begin();
            await using var reader = await ReportReadBudget.ExecuteReaderAsync(resolve, ct);
            if (await reader.ReadAsync(ct)) branch = JsonSerializer.Deserialize<CertificationHierarchyBranch>(reader.GetString(0), PersonQueryJson);
        }
        if (branch is null) return false;
        await using (var nodes = PersonQueryCommand($"""
            WITH people AS(SELECT PersonId,MIN(Ordinal) Ordinal FROM {contexts.Keys} GROUP BY PersonId), candidates AS(
                SELECT p.*,ROW_NUMBER() OVER(ORDER BY
                    CASE WHEN s.FirstOrdinal IS NULL THEN 1 ELSE 0 END,s.FirstOrdinal,people.Ordinal,p.Ordinal) NodeOrdinal,
                    ROW_NUMBER() OVER(PARTITION BY p.Path ORDER BY
                    CASE WHEN s.FirstOrdinal IS NULL THEN 1 ELSE 0 END,s.FirstOrdinal,people.Ordinal,p.Ordinal) firstNode
                FROM {t.Placements} p JOIN people ON people.PersonId=p.PersonId
                LEFT JOIN {t.States} s ON s.AppKey=@app AND s.PersonId=p.PersonId
            )
            INSERT INTO {t.Nodes}
            SELECT {HierarchySqlKey("@path+N'/'+p.Path")},
                CASE WHEN p.ParentPath=N'' THEN @app ELSE {HierarchySqlKey("@path+N'/'+p.ParentPath")} END,
                @app,@platform,p.Path,p.Type,p.Code,p.Name,p.Additional,p.HasChildren,
                CASE WHEN p.Type='Person' THEN p.PersonId END,p.NameOrder,p.NodeOrdinal
            FROM candidates p WHERE firstNode=1;
            """, ("@app", branch.ApplicationKey), ("@platform", branch.PlatformKey), ("@path", branch.ApplicationPath)))
            await nodes.ExecuteNonQueryAsync(ct);
        if (parent == branch.ApplicationKey) return true;
        await using var found = PersonQueryCommand($"SELECT COUNT_BIG(*) FROM {t.Nodes} WHERE NodeKey=@parent;", ("@parent", parent));
        return (long)(await found.ExecuteScalarAsync(ct))! > 0;
    }
}
