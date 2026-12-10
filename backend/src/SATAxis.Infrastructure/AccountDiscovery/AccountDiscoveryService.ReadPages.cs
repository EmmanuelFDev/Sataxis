using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Diagnostics;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class AccountDiscoveryService
{
    private static readonly JsonSerializerOptions DiscoveryPageJson=new(JsonSerializerDefaults.Web);
    private sealed record DiscoveryCoverageStatistics(int Count,ExternalOperationErrorDiagnostic? Diagnostic);
    private SqlCommand DiscoveryCommand(string text)=>new(text,(SqlConnection)db.Database.GetDbConnection(),
        (SqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction()){CommandTimeout=db.Database.GetCommandTimeout()??120};

    public Task<AccountDiscoveryRunTablePage> ReadRunTableAsync(Guid runId,AccountDiscoveryRunTableQuery query,CancellationToken cancellationToken=default)
    {
        if(query.Page<1||query.PageSize is <1 or >100||query.Search.Length>512
            ||query.SortBy is not("" or "connectorName" or "policy" or "coverage" or "status" or "startedAt" or "finishedAt")
            ||query.SortDir is not("asc" or "desc")) throw new AccountNamePolicyException("La página, búsqueda u orden de Descubrimiento no son válidos.");
        return SataxisEfTransaction.ExecuteReadOnlyAsync(db,ct=>ReadDiscoveryRunTableCoreAsync(runId,query,ct),cancellationToken,
            db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??IsolationLevel.Snapshot);
    }

    private async Task<AccountDiscoveryRunTablePage> ReadDiscoveryRunTableCoreAsync(Guid runId,AccountDiscoveryRunTableQuery query,CancellationToken ct)
    {
        var table=$"[#DiscoveryTable_{Guid.NewGuid():N}]";
        var roots=from execution in db.AccountDiscoveryExecutions.AsNoTracking()
            join run in db.CertificationCampaignRuns.AsNoTracking() on execution.CertificationCampaignRunId equals run.Id
            join connector in db.Connectors.IgnoreQueryFilters().AsNoTracking() on execution.ConnectorId equals connector.Id
            where run.PublicId==runId
                &&(!query.ConnectorId.HasValue||connector.PublicId==query.ConnectorId||execution.PublicId==query.ContextId)
                &&(query.Status==""||query.Status=="all"||execution.Status.ToLower()==query.Status.ToLower()||execution.PublicId==query.ContextId)
            select new {execution.Id,ConnectorId=connector.PublicId,ConnectorName=connector.Name,ConnectorCode=connector.Code,
                execution.PublicId,execution.Status,execution.Error,execution.PolicySnapshotJson,execution.SourceRevision,
                execution.ExternalScope,execution.ExternalAccountIdType,execution.EnumeratedCount,execution.ComparedCount,
                execution.BatchCount,execution.ElapsedMilliseconds,execution.EnumerationComplete,execution.StartedAt,
                execution.FinishedAt,execution.InheritedExecutionId};
        try
        {
            await using(var create=DiscoveryCommand($"""
                CREATE TABLE {table}(Id bigint NOT NULL PRIMARY KEY,PublicId uniqueidentifier NOT NULL,Body nvarchar(max) NOT NULL,
                    Matches bit NOT NULL,SortText varbinary(max) NULL,SortNumber bigint NULL,ConnectorCode nvarchar(450) NOT NULL);
                """)) await create.ExecuteNonQueryAsync(ct);
            long cursor=0;var size=64;var search=query.Search.Trim().ToLower(System.Globalization.CultureInfo.GetCultureInfo("es"));
            while(true)
            {
                using var budget=ReportReadBudget.Begin();
                using var output=new DataTable();
                output.Columns.Add("Id",typeof(long));output.Columns.Add("PublicId",typeof(Guid));output.Columns.Add("Body",typeof(string));
                output.Columns.Add("Matches",typeof(bool));output.Columns.Add("SortText",typeof(byte[]));output.Columns.Add("SortNumber",typeof(long));
                output.Columns.Add("ConnectorCode",typeof(string));
                long next;
                try
                {
                    var selected=await roots.Where(row=>row.Id>cursor).OrderBy(row=>row.Id).Take(size).ToArrayAsync(ct);
                    if(selected.Length==0) break;
                    // Sólo ordenar por cobertura exige contarla antes de elegir la página.
                    // Los otros órdenes hidratan conteo/diagnóstico únicamente en las filas elegidas.
                    var stats=query.SortBy=="coverage"?await ReadDiscoveryCoverageStatisticsAsync(selected.Select(row=>row.Id).ToArray(),ct,false)
                        :new Dictionary<long,DiscoveryCoverageStatistics>();
                    foreach(var row in selected)
                    {
                        var policy=Deserialize<AccountPolicyView>(row.PolicySnapshotJson);
                        var coverageCount=stats.TryGetValue(row.Id,out var coverage)?coverage.Count:0;
                        var view=new AccountDiscoveryExecutionSummaryView(row.PublicId,row.ConnectorId,row.ConnectorName,row.Status,row.Error,
                            policy,row.SourceRevision,row.ExternalScope,row.ExternalAccountIdType,coverageCount,row.EnumeratedCount,
                            row.ComparedCount,row.BatchCount,row.ElapsedMilliseconds,row.EnumerationComplete,row.StartedAt,row.FinishedAt,
                            row.InheritedExecutionId,null);
                        var body=JsonSerializer.Serialize(view,DiscoveryPageJson);
                        if(body.Length*2L>ReportReadBudget.RowBytes) throw ReportReadBudget.Capacity();
                        budget.Charge(body.Length*2L);
                        var matches=(query.ConnectorId is null||query.ConnectorId==row.ConnectorId)
                            &&(query.Status is "" or "all"||string.Equals(query.Status,row.Status,StringComparison.OrdinalIgnoreCase))
                            &&(search.Length==0||new[]{row.ConnectorName,row.ConnectorId.ToString("D"),row.ExternalScope,row.ExternalAccountIdType,
                                DiscoveryExternalIdLabel(row.ExternalAccountIdType),DiscoveryPolicyLabel(policy.Source),policy.CoverageMessage}
                                .Any(text=>(text??"").ToLower(System.Globalization.CultureInfo.GetCultureInfo("es")).Contains(search,StringComparison.Ordinal)));
                        var text=query.SortBy switch{"connectorName"=>row.ConnectorName,"policy"=>DiscoveryPolicyLabel(policy.Source),
                            "status"=>DiscoveryStatusLabel(row.Status),_=>null};
                        long? number=query.SortBy switch{"coverage"=>coverageCount,"startedAt"=>row.StartedAt.ToUnixTimeMilliseconds(),
                            "finishedAt"=>row.FinishedAt?.ToUnixTimeMilliseconds()??0,_=>null};
                        output.Rows.Add(row.Id,row.PublicId,body,matches,text is null?DBNull.Value:CertificationSummaryOrdering.LabelKey(text),
                            (object?)number??DBNull.Value,row.ConnectorCode);
                    }
                    next=selected[^1].Id;
                }
                catch(InvalidOperationException) when(budget.WindowExceeded&&size>1){size=Math.Max(1,size/2);continue;}
                using(var copy=new SqlBulkCopy((SqlConnection)db.Database.GetDbConnection(),SqlBulkCopyOptions.Default,
                    (SqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction()){DestinationTableName=table,EnableStreaming=true,BulkCopyTimeout=120})
                {
                    foreach(DataColumn column in output.Columns) copy.ColumnMappings.Add(column.ColumnName,column.ColumnName);
                    await copy.WriteToServerAsync(output,ct);
                }
                cursor=next;
            }
            int total;
            await using(var count=DiscoveryCommand($"SELECT COUNT_BIG(*) FROM {table} WHERE Matches=1;")) total=checked((int)(long)(await count.ExecuteScalarAsync(ct))!);
            var page=Math.Min(query.Page,Math.Max(1,(int)Math.Ceiling(total/(double)query.PageSize)));
            var direction=query.SortDir=="desc"?"DESC":"ASC";
            var ordering=string.IsNullOrEmpty(query.SortBy)?"ConnectorCode,Id":$"SortText {direction},SortNumber {direction},ConnectorCode,Id";
            IReadOnlyList<AccountDiscoveryExecutionSummaryView> items;
            await using(var command=DiscoveryCommand($"SELECT Id,Body FROM {table} WHERE Matches=1 ORDER BY {ordering} OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;"))
            {
                command.Parameters.AddWithValue("@offset",checked((page-1)*query.PageSize));command.Parameters.AddWithValue("@size",query.PageSize);
                items=await ReadDiscoverySummaryBodiesAsync(command,ct);
            }
            IReadOnlyList<AccountDiscoveryExecutionSummaryView> context=[];
            if(query.ContextId.HasValue)
            {
                await using var command=DiscoveryCommand($"SELECT Id,Body FROM {table} WHERE PublicId=@id;");command.Parameters.AddWithValue("@id",query.ContextId.Value);
                context=await ReadDiscoverySummaryBodiesAsync(command,ct);
            }
            return new(items,context,total,page,query.PageSize);
        }
        finally
        {
            try{await using var drop=DiscoveryCommand("DROP TABLE IF EXISTS "+table);drop.CommandTimeout=5;await drop.ExecuteNonQueryAsync(CancellationToken.None);}
            catch(Exception error) when(error is System.Data.Common.DbException or InvalidOperationException){/* Conservar el error original. */}
        }
    }

    private async Task<Dictionary<long,DiscoveryCoverageStatistics>> ReadDiscoveryCoverageStatisticsAsync(long[] ids,CancellationToken ct,bool includeDiagnostic=true)
    {
        var diagnostic=includeDiagnostic?"""
              (SELECT TOP(1) d.value FROM OPENJSON(CASE WHEN ISJSON(e.PersonCoverageJson)=1 THEN e.PersonCoverageJson ELSE N'[]' END) c
               CROSS APPLY OPENJSON(c.value) d WHERE d.[key]=N'Diagnostic' AND d.[type]<>0 ORDER BY CONVERT(bigint,c.[key]))
            """:"CONVERT(nvarchar(max),NULL)";
        await using var command=DiscoveryCommand($"""
            SELECT e.Id,CONVERT(bit,CASE WHEN ISJSON(e.PersonCoverageJson)=1 AND LEFT(LTRIM(e.PersonCoverageJson),1)=N'[' THEN 1 ELSE 0 END),
              (SELECT COUNT_BIG(*) FROM OPENJSON(CASE WHEN ISJSON(e.PersonCoverageJson)=1 THEN e.PersonCoverageJson ELSE N'[]' END)),
              {diagnostic}
            FROM sataxis.AccountDiscoveryExecution e JOIN OPENJSON(@ids) WITH(Id bigint '$') selected ON selected.Id=e.Id;
            """);
        command.Parameters.AddWithValue("@ids",JsonSerializer.Serialize(ids));
        var result=new Dictionary<long,DiscoveryCoverageStatistics>();
        await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
        while(await reader.ReadAsync(ct))
        {
            if(!reader.GetBoolean(1)) throw new AccountNamePolicyException("La captura de cobertura del descubrimiento no contiene una lista válida.");
            result.Add(reader.GetInt64(0),new(checked((int)reader.GetInt64(2)),reader.IsDBNull(3)?null:Deserialize<ExternalOperationErrorDiagnostic>(reader.GetString(3))));
        }
        return result;
    }

    private async Task<IReadOnlyList<AccountDiscoveryExecutionSummaryView>> ReadDiscoverySummaryBodiesAsync(SqlCommand command,CancellationToken ct)
    {
        using var budget=ReportReadBudget.Begin();var rows=new List<(long Id,AccountDiscoveryExecutionSummaryView Row)>();
        await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
            while(await reader.ReadAsync(ct)) rows.Add((reader.GetInt64(0),JsonSerializer.Deserialize<AccountDiscoveryExecutionSummaryView>(reader.GetString(1),DiscoveryPageJson)!));
        if(rows.Count==0) return [];
        var stats=await ReadDiscoveryCoverageStatisticsAsync(rows.Select(row=>row.Id).ToArray(),ct);
        return rows.Select(row=>row.Row with{CoverageCount=stats[row.Id].Count,Diagnostic=stats[row.Id].Diagnostic}).ToArray();
    }

    private static string DiscoveryPolicyLabel(string source)=>source switch{"Global"=>"Global","Custom"=>"Personalizada",
        "Disabled"=>"Inferencia desactivada","GlobalAbsent"=>"Global no definida","Invalid"=>"Configuración inválida",_=>"Origen no disponible"};
    private static string DiscoveryStatusLabel(string status)=>status switch{"Complete"=>"Completo","Incomplete"=>"Incompleto",
        "KnownAccountsOnly"=>"Sólo cuentas conocidas","Preparing"=>"Preparando","Reading"=>"Leyendo identidades","Unavailable"=>"No disponible",_=>"Requiere atención"};
    private static string DiscoveryExternalIdLabel(string type)=>type switch{"SqlDatabasePrincipal"=>"Identidad de base de datos SQL",
        "SqlTableKey"=>"Clave de tabla SQL","ExternalId"=>"Identificador externo","Login"=>"Nombre de inicio de sesión",_=>string.IsNullOrEmpty(type)?"No informado":type};
}
