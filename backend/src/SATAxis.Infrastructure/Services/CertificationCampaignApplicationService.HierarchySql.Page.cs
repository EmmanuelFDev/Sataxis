using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task<CertificationHierarchyNodePage> ReadHierarchyNodePageAsync(HierarchyReadTables t, PersonQueryTables contexts,
        Guid runId, CertificationHierarchyQuery query, CancellationToken ct)
    {
        var parent = query.ParentKey?.Trim() ?? "";
        var lookupParent = parent.ToLowerInvariant();
        var size = Math.Clamp(query.PageSize, 1, 100);
        if (!await PrepareHierarchyNodesAsync(t, contexts, query, ct)) return new(runId, parent, 1, size, 0, false, []);
        int total;
        await using (var count = PersonQueryCommand($"SELECT COUNT_BIG(*) FROM {t.Nodes} WHERE ParentKey=@parent;", ("@parent", lookupParent)))
            total = checked((int)(long)(await count.ExecuteScalarAsync(ct))!);
        var page = Math.Clamp(query.Page, 1, Math.Max(1, (int)Math.Ceiling(total / (double)size)));
        await using (var select = PersonQueryCommand($"""
            INSERT INTO {t.Page} SELECT * FROM {t.Nodes} WHERE ParentKey=@parent
            ORDER BY Additional,NameOrder,Ordinal OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;
            """, ("@parent", lookupParent), ("@offset", (long)(page - 1) * size), ("@size", size)))
            await select.ExecuteNonQueryAsync(ct);
        await PrepareHierarchyPageStatisticsAsync(t, contexts, ct);
        return new(runId, parent, page, size, total, true, await ReadHierarchyPageViewsAsync(t, contexts, ct));
    }

    private async Task PrepareHierarchyPageStatisticsAsync(HierarchyReadTables t, PersonQueryTables contexts, CancellationToken ct)
    {
        var pageKeys=$"[#HierarchyPageKeys_{Guid.NewGuid():N}]";
        try
        {
        await using(var create=PersonQueryCommand($"CREATE TABLE {pageKeys}(NodeKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,PathKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL);"))
            await create.ExecuteNonQueryAsync(ct);
        using(var keys=new System.Data.DataTable())
        {
            keys.Columns.Add("NodeKey",typeof(string));keys.Columns.Add("PathKey",typeof(string));
            using(var budget=ReportReadBudget.Begin())
            await using(var command=PersonQueryCommand($"SELECT NodeKey,Suffix FROM {t.Page};"))
            await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
                while(await reader.ReadAsync(ct)) keys.Rows.Add(reader.GetString(0),CertificationHierarchyProjection.NodeKey(reader.GetString(1)));
            await WritePersonQueryBatchAsync(pageKeys,keys,ct);
        }
        // Miembros y accesos son conjuntos distintos. Sumar los hijos duplicaría
        // Personas con varios cargos y accesos compartidos entre Aplicaciones.
        await using (var members = PersonQueryCommand($"""
            WITH people AS(SELECT DISTINCT PersonId FROM {contexts.Keys})
            INSERT INTO {t.Members}(NodeKey,PersonId,StateRank)
            SELECT n.NodeKey,p.PersonId,COALESCE(MAX(s.StateRank),0) FROM {t.Page} n CROSS JOIN people p
            LEFT JOIN {t.States} s ON s.PersonId=p.PersonId
                AND EXISTS(SELECT 1 FROM {t.Branches} b WHERE b.AppKey=s.AppKey AND b.PlatformKey=n.PlatformKey)
            WHERE n.Type='TechnicalPlatform' GROUP BY n.NodeKey,p.PersonId;
            WITH people AS(SELECT DISTINCT PersonId FROM {contexts.Keys})
            INSERT INTO {t.Members}(NodeKey,PersonId,StateRank)
            SELECT n.NodeKey,p.PersonId,COALESCE(s.StateRank,0) FROM {t.Page} n CROSS JOIN people p
            LEFT JOIN {t.States} s ON s.PersonId=p.PersonId AND s.AppKey=n.AppKey
            WHERE n.Type<>'TechnicalPlatform' AND n.Suffix=N'';
            INSERT INTO {t.Members}(NodeKey,PersonId,StateRank)
            SELECT DISTINCT n.NodeKey,place.PersonId,COALESCE(s.StateRank,0)
            FROM {t.Page} n JOIN {pageKeys} keys ON keys.NodeKey=n.NodeKey
            JOIN {t.Placements} place ON place.PathKey=keys.PathKey
            LEFT JOIN {t.States} s ON s.PersonId=place.PersonId AND s.AppKey=n.AppKey
            WHERE n.Type<>'TechnicalPlatform' AND n.Suffix<>N''
                AND EXISTS(SELECT 1 FROM {contexts.Keys} p WHERE p.PersonId=place.PersonId);
            """)) await members.ExecuteNonQueryAsync(ct);
        await using var outcomes = PersonQueryCommand($"""
            WITH candidates AS(
                SELECT n.NodeKey,f.Outcome,ROW_NUMBER() OVER(PARTITION BY n.NodeKey,f.AccessKey
                    ORDER BY b.Ordinal DESC,s.FirstOrdinal DESC,f.Ordinal DESC) lastOutcome
                FROM {t.Page} n JOIN {t.Branches} b ON b.PlatformKey=n.PlatformKey AND (n.AppKey IS NULL OR n.AppKey=b.AppKey)
                JOIN {t.Facts} f ON f.AppKey=b.AppKey JOIN {t.Members} m ON m.NodeKey=n.NodeKey AND m.PersonId=f.PersonId
                JOIN {t.States} s ON s.AppKey=f.AppKey AND s.PersonId=f.PersonId
                WHERE f.IsAccess=1 AND f.Outcome<>'neutral'
            )
            INSERT INTO {t.Outcomes}(NodeKey,Outcome) SELECT NodeKey,Outcome FROM candidates WHERE lastOutcome=1;
            """);
        await outcomes.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            try {await using var drop=PersonQueryCommand("DROP TABLE IF EXISTS "+pageKeys);drop.CommandTimeout=5;await drop.ExecuteNonQueryAsync(CancellationToken.None);}
            catch(Exception error) when(error is System.Data.Common.DbException or InvalidOperationException){/* Conservar el error original. */}
        }
    }

    private async Task<IReadOnlyList<CertificationHierarchyNodeView>> ReadHierarchyPageViewsAsync(
        HierarchyReadTables t, PersonQueryTables contexts, CancellationToken ct)
    {
        var rows = new List<(string Key,string Type,string Code,string Name,bool Additional,bool Children,long? PersonId,
            string? AppKey,CertificationHierarchyStatistics Statistics,int Rank)>();
        using (var budget = ReportReadBudget.Begin())
        {
            await using var command = PersonQueryCommand($"""
                WITH people AS(SELECT NodeKey,CONVERT(int,COUNT_BIG(*)) People,
                    SUM(CASE WHEN StateRank<=1 THEN 1 ELSE 0 END) Ok,SUM(CASE WHEN StateRank=2 THEN 1 ELSE 0 END) Deviation,
                    SUM(CASE WHEN StateRank=3 THEN 1 ELSE 0 END) Incomplete,SUM(CASE WHEN StateRank=0 THEN 1 ELSE 0 END) NoApplicable,
                    MAX(StateRank) StateRank FROM {t.Members} GROUP BY NodeKey),
                accesses AS(SELECT NodeKey,CONVERT(int,COUNT_BIG(*)) Accesses,
                    SUM(CASE WHEN Outcome='compliant' THEN 1 ELSE 0 END) Compliant,
                    SUM(CASE WHEN Outcome='finding' THEN 1 ELSE 0 END) Findings,
                    SUM(CASE WHEN Outcome='notEvaluable' THEN 1 ELSE 0 END) NotEvaluable FROM {t.Outcomes} GROUP BY NodeKey)
                SELECT n.NodeKey,n.Type,n.Code,n.Name,n.Additional,n.HasChildren,n.PersonId,n.AppKey,
                    COALESCE(p.People,0),COALESCE(p.Ok,0),COALESCE(p.Deviation,0),COALESCE(p.Incomplete,0),COALESCE(p.NoApplicable,0),
                    COALESCE(a.Accesses,0),COALESCE(a.Compliant,0),COALESCE(a.Findings,0),COALESCE(a.NotEvaluable,0),COALESCE(p.StateRank,0)
                FROM {t.Page} n LEFT JOIN people p ON p.NodeKey=n.NodeKey LEFT JOIN accesses a ON a.NodeKey=n.NodeKey
                ORDER BY n.Additional,n.NameOrder,n.Ordinal;
                """);
            await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
            while (await reader.ReadAsync(ct)) rows.Add((reader.GetString(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),
                reader.GetBoolean(4),reader.GetBoolean(5),reader.IsDBNull(6)?null:reader.GetInt64(6),reader.IsDBNull(7)?null:reader.GetString(7),
                CertificationHierarchyProjection.StatisticsFromCounts(reader.GetInt32(8),reader.GetInt32(9),reader.GetInt32(10),
                    reader.GetInt32(11),reader.GetInt32(12),reader.GetInt32(13),reader.GetInt32(14),reader.GetInt32(15),reader.GetInt32(16)),reader.GetInt32(17)));
        }
        using var bodyBudget = ReportReadBudget.Begin();
        var people = (await ReadRunContextSubsetAsync(contexts, rows.Where(row => row.PersonId.HasValue)
            .Select(row => row.PersonId!.Value).Distinct().ToArray(), ct)).ToDictionary(person => person.PersonId);
        var accounts = new Dictionary<string,List<string>>(StringComparer.Ordinal);
        await using (var command = PersonQueryCommand($"""
            WITH candidates AS(
                SELECT n.NodeKey,f.Account,f.AccountOrder,ROW_NUMBER() OVER(PARTITION BY n.NodeKey,f.AccountOrder ORDER BY f.Ordinal) firstAccount
                FROM {t.Page} n JOIN {t.Facts} f ON f.PersonId=n.PersonId AND f.AppKey=n.AppKey
                WHERE n.Type='Person' AND DATALENGTH(f.Account)>0
            )
            SELECT NodeKey,Account FROM candidates WHERE firstAccount=1 ORDER BY NodeKey,AccountOrder;
            """))
        await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
            while (await reader.ReadAsync(ct))
            {
                var key = reader.GetString(0);
                if (!accounts.TryGetValue(key, out var values)) accounts.Add(key, values = []);
                values.Add(reader.GetString(1));
            }
        return rows.Select(row => new CertificationHierarchyNodeView(row.Key,row.Type,row.Code,row.Name,row.Additional,row.Statistics,row.Children,
            row.PersonId.HasValue && people.TryGetValue(row.PersonId.Value,out var person)
                ? new CertificationHierarchyPersonView(person.PersonPublicId,person.EmployeeNumber,
                    accounts.TryGetValue(row.Key,out var values)?values:[],HierarchyState(row.Rank)) : null)).ToArray();
    }
}
