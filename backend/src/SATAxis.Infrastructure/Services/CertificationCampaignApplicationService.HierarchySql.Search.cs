using System.Data;
using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private sealed record HierarchyRouteNode(string Key,string ParentKey,string? AppKey,string PlatformKey,string Suffix,
        string Type,string Code,string Name,bool Additional,bool Children,long? PersonId,long Ordinal);
    private sealed record HierarchyRouteSeed(Guid PersonPublicId,IReadOnlyList<HierarchyRouteNode> Path);
    private sealed record HierarchyRouteTables(string Paths,string Pairs,string Rows,string Orders,string Ancestors)
    {
        internal IEnumerable<string> All => [Rows,Pairs,Ancestors,Orders,Paths];
        internal static HierarchyRouteTables Create()
        {
            var id=Guid.NewGuid().ToString("N");
            return new($"[#HierarchyRoutePaths_{id}]",$"[#HierarchyRoutePairs_{id}]",$"[#HierarchyRouteRows_{id}]",
                $"[#HierarchyRouteOrders_{id}]",$"[#HierarchyRouteAncestors_{id}]");
        }
    }

    private Task<CertificationHierarchyPersonSearchPage?> SearchHierarchyRoutesSqlAsync(Guid runId,string query,
        int requestedPage,int requestedSize,CancellationToken ct)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationHierarchyPersonSearchPage?>(_db,async token=>
        {
            var header=await FindReadRunHeaderAsync(runId,token);
            if(header is null) return null;
            var search=query?.Trim()??"";var size=Math.Clamp(requestedSize,1,50);
            if(search.Length==0) return new(runId,search,1,size,0,[]);
            var contexts=await PrepareRunContextLookupAsync(header,token);
            var t=HierarchyReadTables.Create();var routes=HierarchyRouteTables.Create();
            try
            {
                await CreateHierarchyTablesAsync(t,token);
                var scope=await ReadRunTechnicalApplicationsAsync(header.Id,token);
                await WriteHierarchyFactsAsync(t,header.Id,scope,token,search);
                await ConsolidateHierarchyFactsAsync(t,contexts,token);
                await WriteHierarchyPlacementsAsync(t,contexts,token,search);
                await CreateHierarchyRoutePairsAsync(t,routes,token);
                int total;
                await using(var count=PersonQueryCommand($"SELECT COUNT_BIG(*) FROM {routes.Pairs};"))
                    total=checked((int)(long)(await count.ExecuteScalarAsync(token))!);
                var page=Math.Clamp(requestedPage,1,Math.Max(1,(int)Math.Ceiling(total/(double)size)));
                await WriteHierarchyRouteOrderKeysAsync(t,routes,token);
                var groupBefore=await SelectHierarchyRouteNameGroupsAsync(routes,(long)(page-1)*size,size,token);
                await WriteHierarchyRouteRowsAsync(t,routes,contexts,token);
                var selected=new List<HierarchyRouteSeed>(size);
                using(var budget=ReportReadBudget.Begin())
                {
                    await using var command=PersonQueryCommand($"""
                        SELECT Body FROM {routes.Rows} ORDER BY NameOrder,EmployeeOrder,PathOrder,TraversalOrder
                        OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;
                        """,("@offset",(long)(page-1)*size-groupBefore),("@size",size));
                    await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,token);
                    while(await reader.ReadAsync(token)) selected.Add(JsonSerializer.Deserialize<HierarchyRouteSeed>(reader.GetString(0),PersonQueryJson)
                        ??throw new InvalidOperationException("No se pudo leer la ruta de la Persona."));
                }
                await WriteHierarchyRoutePageNodesAsync(t,selected,token);
                await PrepareHierarchyPageStatisticsAsync(t,contexts,token);
                var nodes=(await ReadHierarchyPageViewsAsync(t,contexts,token)).ToDictionary(node=>node.Key,StringComparer.Ordinal);
                return new(runId,search,page,size,total,selected.Select(route=>
                {
                    var leaf=nodes[route.Path[^1].Key];
                    var person=leaf.Person??throw new InvalidOperationException("La ruta no contiene la Persona histórica.");
                    return new CertificationHierarchyPersonRouteView(leaf.Key,route.PersonPublicId,leaf.Name,person.EmployeeNumber,
                        person.Accounts,person.State,route.Path.Select(part=>nodes[part.Key]).ToArray());
                }).ToArray());
            }
            finally
            {
                foreach(var table in routes.All)
                    try
                    {
                        await using var drop=PersonQueryCommand("DROP TABLE IF EXISTS "+table);drop.CommandTimeout=5;
                        await drop.ExecuteNonQueryAsync(CancellationToken.None);
                    }
                    catch(Exception error) when(error is DbException or InvalidOperationException)
                    { /* Conservar el error original. */ }
                await DropHierarchyTablesAsync(t);await DropPersonQueryTablesAsync(contexts);
            }
        },ct,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??IsolationLevel.Snapshot);

    private async Task CreateHierarchyRoutePairsAsync(HierarchyReadTables t,HierarchyRouteTables routes,CancellationToken ct)
    {
        await using var command=PersonQueryCommand($"""
            CREATE TABLE {routes.Paths}(PathKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,
                Path nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL);
            WITH paths AS(SELECT *,ROW_NUMBER() OVER(PARTITION BY PathKey ORDER BY Ordinal) firstPath FROM {t.Placements})
            INSERT INTO {routes.Paths}(PathKey,Path) SELECT PathKey,Path FROM paths WHERE firstPath=1;
            CREATE TABLE {routes.Pairs}(Id bigint IDENTITY NOT NULL PRIMARY KEY,
                AppKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,PersonId bigint NOT NULL,
                LeafKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL);
            WITH people AS(SELECT *,ROW_NUMBER() OVER(PARTITION BY PersonId,PathKey ORDER BY Ordinal) firstPerson
                FROM {t.Placements} WHERE Type='Person')
            INSERT INTO {routes.Pairs}(AppKey,PersonId,LeafKey)
            SELECT b.AppKey,p.PersonId,p.PathKey FROM {t.Branches} b CROSS JOIN people p
            WHERE p.firstPerson=1 AND p.PersonMatches=1
            UNION ALL
            SELECT b.AppKey,p.PersonId,p.PathKey
            FROM(SELECT AppKey,PersonId FROM {t.Facts} WHERE AccountMatches=1 AND PersonId IS NOT NULL GROUP BY AppKey,PersonId) f
            JOIN {t.Branches} b ON b.AppKey=f.AppKey JOIN people p ON p.PersonId=f.PersonId
            WHERE p.firstPerson=1 AND p.PersonMatches=0;
            CREATE TABLE {routes.Rows}(Id bigint NOT NULL PRIMARY KEY,Body nvarchar(max) NOT NULL,
                NameOrder varbinary(max) NOT NULL,EmployeeOrder varbinary(max) NOT NULL,PathOrder varbinary(max) NOT NULL,
                TraversalOrder varchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL);
            CREATE TABLE {routes.Orders}(PathKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,
                ParentKey varchar(64) COLLATE Latin1_General_100_BIN2 NULL,NameOrder varbinary(max) NULL,EmployeeOrder varbinary(max) NULL);
            CREATE TABLE {routes.Ancestors}(LeafKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
                PathKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,PRIMARY KEY(LeafKey,PathKey));
            """);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task WriteHierarchyRoutePageNodesAsync(HierarchyReadTables t,IReadOnlyList<HierarchyRouteSeed> routes,CancellationToken ct)
    {
        using var output=new DataTable();
        foreach(var name in new[]{"NodeKey","ParentKey","AppKey","PlatformKey","Suffix","Type","Code","Name"}) output.Columns.Add(name,typeof(string));
        output.Columns.Add("Additional",typeof(bool));output.Columns.Add("HasChildren",typeof(bool));
        output.Columns.Add("PersonId",typeof(long));output.Columns.Add("NameOrder",typeof(byte[]));output.Columns.Add("Ordinal",typeof(long));
        var seen=new HashSet<string>(StringComparer.Ordinal);long ordinal=0;
        foreach(var route in routes)
            foreach(var part in route.Path)
            {
                if(!seen.Add(part.Key)) continue;
                output.Rows.Add(part.Key,part.ParentKey,(object?)part.AppKey??DBNull.Value,part.PlatformKey,part.Suffix,part.Type,
                    part.Code,part.Name,part.Additional,part.Children,(object?)part.PersonId??DBNull.Value,HierarchyOrder(part.Name),++ordinal);
                if(output.Rows.Count>=100) await WritePersonQueryBatchAsync(t.Page,output,ct);
            }
        await WritePersonQueryBatchAsync(t.Page,output,ct);
    }
}
