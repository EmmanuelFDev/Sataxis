using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class CertificationWorkbenchCampaignQueryService
{
    private static readonly JsonSerializerOptions TableJson=new(JsonSerializerDefaults.Web);
    private static readonly CompareInfo TableSpanish=CultureInfo.GetCultureInfo("es").CompareInfo;
    private static string CampaignVisibleStatus(CertificationCampaignTableRow row,IReadOnlySet<Guid> launching)
    {
        if(launching.Contains(row.Id)) return "PendingExecution";
        if(row.ActiveRunProgress is {IsTerminal:false} progress)
            return row.ActiveRunId.HasValue&&progress.Status is "Running" or "Paused"
                ?progress.Status:"PendingExecution";
        return row.ActiveRunId.HasValue?"Running":row.Status;
    }
    private static string CampaignStatusLabel(string status)=>status switch
    {
        "Draft"=>"Borrador","Scheduled"=>"Programada","PendingExecution"=>"En espera","Running"=>"En ejecución",
        "Paused"=>"Pausada","PendingVerification"=>"Pendiente de verificación","Completed"=>"Finalizada",
        "Cancelled"=>"Cancelada","Failed"=>"Fallida",_=>status
    };
    private static int CampaignModeOrder(CertificationCampaignTableRow row)=>row.ExecutionMode switch
        {"RunNow"=>0,"ScheduleOnce"=>1,"Recurring"=>2,_=>int.MaxValue};
    private static bool CampaignMatches(CertificationCampaignTableRow row,CertificationCampaignTableQuery query,IReadOnlySet<Guid> launching)
    {
        var status=CampaignVisibleStatus(row,launching);
        if(!string.IsNullOrEmpty(query.Status)&&query.Status!="all"&&query.Status!=status) return false;
        var search=query.Search?.Trim().ToLowerInvariant()??"";
        return search.Length==0||new[]{row.Name,row.Code,row.Status,CampaignStatusLabel(status)}
            .Any(value=>value.ToLowerInvariant().Contains(search,StringComparison.Ordinal));
    }
    private static (byte[]? Text,long? Instant,bool Missing) CampaignSort(CertificationCampaignTableRow row,
        CertificationCampaignTableQuery query,IReadOnlySet<Guid> launching)
    {
        if(query.SortBy is "endDate" or "nextExecutionAt")
        {
            var date=query.SortBy=="endDate"?row.EndDate:row.NextExecutionAt;
            return(null,date?.ToUnixTimeMilliseconds(),!date.HasValue);
        }
        var value=query.SortBy switch{"name"=>row.Name,"code"=>row.Code,"status"=>CampaignStatusLabel(CampaignVisibleStatus(row,launching)),_=>null};
        return(string.IsNullOrWhiteSpace(value)?null:TableSpanish.GetSortKey(value.Trim(),CompareOptions.IgnoreCase|CompareOptions.IgnoreNonSpace).KeyData,
            null,string.IsNullOrWhiteSpace(value));
    }

    internal Task<CertificationCampaignTablePage> GetCampaignTableAsync(IQueryable<CertificationCampaign> roots,bool canDelete,
        CertificationCampaignTableQuery query,CancellationToken ct,Func<CertificationCampaign,bool>? canManageCampaign = null)
    {
        if(_db is EfApplicationDataSession ef&&ef.Context.Database.IsSqlServer())
            return SataxisEfTransaction.ExecuteReadOnlyAsync(ef.Context,token=>ReadCampaignTableSqlAsync(ef.Context,roots,canDelete,query,token,canManageCampaign),ct,
                ef.Context.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??IsolationLevel.Snapshot);
        return ReadCampaignTableFallbackAsync(roots,canDelete,query,ct,canManageCampaign);
    }

    private async Task<CertificationCampaignTablePage> ReadCampaignTableSqlAsync(SataxisDbContext context,
        IQueryable<CertificationCampaign> roots,bool canDelete,CertificationCampaignTableQuery query,CancellationToken ct,Func<CertificationCampaign,bool>? canManageCampaign = null)
    {
        var table=$"[#CampaignTable_{Guid.NewGuid():N}]";
        var payload=$"[#CampaignPayload_{Guid.NewGuid():N}]";
        var launching=(query.LaunchingIds??[]).ToHashSet();
        SqlCommand Command(string sql)
            =>new(sql,(SqlConnection)context.Database.GetDbConnection(),(SqlTransaction?)context.Database.CurrentTransaction?.GetDbTransaction())
                {CommandTimeout=context.Database.GetCommandTimeout()??120};
        try
        {
            await using(var create=Command($"""
                CREATE TABLE {table}(Id bigint NOT NULL PRIMARY KEY,PublicId uniqueidentifier NOT NULL,Body nvarchar(max) NOT NULL,
                    Matches bit NOT NULL,ModeOrder int NOT NULL,MissingSort bit NOT NULL,SortText varbinary(max) NULL,
                    SortInstant bigint NULL,CreatedTicks bigint NOT NULL,PublicOrder char(36) COLLATE Latin1_General_100_BIN2 NOT NULL);
                CREATE TABLE {payload}(Id bigint NOT NULL,Part int NOT NULL,Body nvarchar(max) NOT NULL,PRIMARY KEY(Id,Part));
                """)) await create.ExecuteNonQueryAsync(ct);
            long cursor=0;var size=64;
            while(true)
            {
                var selected=await roots.Where(item=>item.Id>cursor).OrderBy(item=>item.Id).Select(item=>new{item.Id,item.PublicId,item.CreatedAt})
                    .Take(size).ToArrayAsync(ct);
                if(selected.Length==0) break;
                using var budget=ReportReadBudget.Begin();
                using var retained=ReportProjectionRetentionBudget.Begin();
                using var output=new DataTable();
                using var parts=new DataTable();
                parts.Columns.Add("Id",typeof(long));parts.Columns.Add("Part",typeof(int));parts.Columns.Add("Body",typeof(string));
                output.Columns.Add("Id",typeof(long));output.Columns.Add("PublicId",typeof(Guid));output.Columns.Add("Body",typeof(string));
                output.Columns.Add("Matches",typeof(bool));output.Columns.Add("ModeOrder",typeof(int));output.Columns.Add("MissingSort",typeof(bool));
                output.Columns.Add("SortText",typeof(byte[]));output.Columns.Add("SortInstant",typeof(long));
                output.Columns.Add("CreatedTicks",typeof(long));output.Columns.Add("PublicOrder",typeof(string));
                try
                {
                    var ids=selected.Select(item=>item.Id).ToArray();
                    var byPublic=selected.ToDictionary(item=>item.PublicId);
                    var rows=await GetCampaignsAsync(roots.Where(item=>ids.Contains(item.Id)),canDelete,ct,canManageCampaign);
                    foreach(var row in rows)
                    {
                        var body=JsonSerializer.Serialize(row,TableJson);
                        retained.ChargeBytes(body.Length*2L);
                        var sort=CampaignSort(row,query,launching);var source=byPublic[row.Id];
                        const int partCharacters=524288;
                        var first=body.Length<=partCharacters?body:body[..partCharacters];
                        for(var offset=partCharacters;offset<body.Length;offset+=partCharacters)
                            parts.Rows.Add(source.Id,offset/partCharacters,body.Substring(offset,Math.Min(partCharacters,body.Length-offset)));
                        output.Rows.Add(source.Id,row.Id,first,CampaignMatches(row,query,launching),CampaignModeOrder(row),sort.Missing,
                            (object?)sort.Text??DBNull.Value,(object?)sort.Instant??DBNull.Value,source.CreatedAt.UtcTicks,row.Id.ToString("D"));
                    }
                }
                catch(InvalidOperationException) when((budget.WindowExceeded||retained.Exceeded)&&size>1)
                {size=Math.Max(1,size/2);continue;}
                // No escribir ninguna parte antes de validar el lote completo.
                using(var copy=new SqlBulkCopy((SqlConnection)context.Database.GetDbConnection(),SqlBulkCopyOptions.Default,
                    (SqlTransaction?)context.Database.CurrentTransaction?.GetDbTransaction()){DestinationTableName=table,EnableStreaming=true,BulkCopyTimeout=120})
                {
                    foreach(DataColumn column in output.Columns) copy.ColumnMappings.Add(column.ColumnName,column.ColumnName);
                    await copy.WriteToServerAsync(output,ct);
                }
                using(var copy=new SqlBulkCopy((SqlConnection)context.Database.GetDbConnection(),SqlBulkCopyOptions.Default,
                    (SqlTransaction?)context.Database.CurrentTransaction?.GetDbTransaction()){DestinationTableName=payload,EnableStreaming=true,BulkCopyTimeout=120})
                {
                    foreach(DataColumn column in parts.Columns) copy.ColumnMappings.Add(column.ColumnName,column.ColumnName);
                    await copy.WriteToServerAsync(parts,ct);
                }
                cursor=selected[^1].Id;
            }
            int total;
            await using(var count=Command($"SELECT COUNT_BIG(*) FROM {table} WHERE Matches=1;"))
                total=checked((int)(long)(await count.ExecuteScalarAsync(ct))!);
            var pageSize=Math.Clamp(query.PageSize,1,100);var page=Math.Clamp(query.Page,1,Math.Max(1,(int)Math.Ceiling(total/(double)pageSize)));
            var direction=query.SortDir=="desc"?"DESC":"ASC";
            var ordering=string.IsNullOrEmpty(query.SortBy)?"ModeOrder,CreatedTicks DESC,Id":
                (query.SortBy=="nextExecutionAt"?"":"ModeOrder,")+"MissingSort,SortText "+direction+",SortInstant "+direction+",PublicOrder";
            IReadOnlyList<CertificationCampaignTableRow> items;
            await using(var command=Command($"SELECT Id,Body FROM {table} WHERE Matches=1 ORDER BY {ordering} OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;"))
            {
                command.Parameters.AddWithValue("@offset",(page-1)*pageSize);command.Parameters.AddWithValue("@size",pageSize);
                items=await ReadCampaignTablePayloadsAsync(context,payload,command,ct);
            }
            IReadOnlyList<CertificationCampaignTableRow> contextItems=[];
            if(query.ContextIds is {Length:>0})
            {
                await using var command=Command($"SELECT Id,Body FROM {table} WHERE PublicId IN(SELECT Id FROM OPENJSON(@ids) WITH(Id uniqueidentifier '$')) ORDER BY Id;");
                command.Parameters.AddWithValue("@ids",JsonSerializer.Serialize(query.ContextIds.Distinct()));
                contextItems=await ReadCampaignTablePayloadsAsync(context,payload,command,ct);
            }
            return new(items,contextItems,total,page,pageSize);
        }
        finally
        {
            try {await using var drop=Command("DROP TABLE IF EXISTS "+payload+"; DROP TABLE IF EXISTS "+table);drop.CommandTimeout=5;await drop.ExecuteNonQueryAsync(CancellationToken.None);}
            catch(Exception error) when(error is System.Data.Common.DbException or InvalidOperationException){/* Conservar el error original. */}
        }
    }

    private async Task<CertificationCampaignTablePage> ReadCampaignTableFallbackAsync(IQueryable<CertificationCampaign> roots,
        bool canDelete,CertificationCampaignTableQuery query,CancellationToken ct,Func<CertificationCampaign,bool>? canManageCampaign = null)
    {
        var rows=await GetCampaignsAsync(roots,canDelete,ct,canManageCampaign);var launching=(query.LaunchingIds??[]).ToHashSet();
        var matched=rows.Where(row=>CampaignMatches(row,query,launching)).ToArray();
        var ordered=matched.Select((row,index)=>(Row:row,Index:index)).ToArray();
        Array.Sort(ordered,Comparer<(CertificationCampaignTableRow Row,int Index)>.Create((a,b)=>
        {
            if(query.SortBy!="nextExecutionAt") {var group=CampaignModeOrder(a.Row).CompareTo(CampaignModeOrder(b.Row));if(group!=0)return group;}
            if(string.IsNullOrEmpty(query.SortBy)) return a.Index.CompareTo(b.Index);
            var left=CampaignSort(a.Row,query,launching);var right=CampaignSort(b.Row,query,launching);
            if(left.Missing!=right.Missing) return left.Missing?1:-1;
            var order=left.Instant.HasValue?left.Instant.Value.CompareTo(right.Instant.GetValueOrDefault()):
                (left.Text??[]).AsSpan().SequenceCompareTo(right.Text??[]);
            if(order!=0) return query.SortDir=="desc"?-order:order;
            return string.CompareOrdinal(a.Row.Id.ToString("D"),b.Row.Id.ToString("D"));
        }));
        var size=Math.Clamp(query.PageSize,1,100);var page=Math.Clamp(query.Page,1,Math.Max(1,(int)Math.Ceiling(ordered.Length/(double)size)));
        return new(ordered.Skip((page-1)*size).Take(size).Select(item=>item.Row).ToArray(),
            rows.Where(row=>query.ContextIds?.Contains(row.Id)==true).ToArray(),ordered.Length,page,size);
    }
}
