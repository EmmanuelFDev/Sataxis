using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ScheduledJobService
{
    private static readonly (string Code, string Label)[] QueueStatusLabels =
    [
        ("Idle","En espera"),("Queued","En cola"),("Scheduled","Programado"),("Ready","Listo para ejecutar"),
        ("Running","En ejecución"),("Completed","Completado"),("CompletedWithWarnings","Completado con advertencias"),
        ("Failed","Fallido"),("Paused","Pausado"),("Disabled","Deshabilitado"),("Cancelled","Cancelado"),("Retry","En reintento")
    ];
    private static readonly (string Code, string Label)[] QueueScheduleLabels =
    [
        ("Manual","Manual"),("Once","Una vez"),("Hourly","Por hora"),("Daily","Diaria"),("Weekly","Semanal"),
        ("Monthly","Mensual"),("Quarterly","Trimestral"),("Cron","Programación avanzada"),("Programada","Programada")
    ];

    public async Task<ScheduledQueueOverviewDto> GetQueueOverviewAsync(bool paused, ScheduledQueueQueryRequest query, CancellationToken cancellationToken = default)
    {
        var sort = (query.SortBy ?? "name").Trim().ToLowerInvariant();
        if (sort is not ("name" or "module" or "scheduletype" or "nextrunat" or "lastrunat" or "lastresultmessage" or "status" or "queuestate"))
            throw new ValidationException("La columna de ordenamiento de la cola no es válida.");
        var filter = (query.Filter ?? "all").Trim().ToLowerInvariant();
        if (filter is not ("all" or "waiting" or "running" or "paused" or "disabled" or "completed"))
            throw new ValidationException("El filtro de estado de la cola no es válido.");
        if (query.Source is not (null or "" or "ScheduledJob" or "ExecutionQueue"))
            throw new ValidationException("La fuente de la cola no es válida.");
        query = query with { SortBy = sort, Filter = filter, PageSize = Math.Clamp(query.PageSize,1,200), Page = Math.Max(1,query.Page) };
        if (!_db.Database.IsSqlServer()) return PageLegacyQueue(await GetLegacyQueueOverviewAsync(paused,cancellationToken), query);
        return await SataxisEfTransaction.ExecuteReadOnlyAsync(_db, async ct =>
        {
            using var readScope = new ReportReadScope();
            string? deletionMap = null;
            try
            {
                if (!query.ItemId.HasValue && sort is "status" or "queuestate") deletionMap = await CreateQueueDeletionMapAsync(query,paused,ct);
                var cte = QueueSourceSql(deletionMap);
                var parameters = new Dictionary<string,object?>
                {
                    ["@paused"] = paused, ["@now"] = ReportReadScope.EffectiveAt!.Value,
                    ["@itemId"] = query.ItemId, ["@source"] = query.Source ?? "", ["@search"] = query.Search?.Trim() ?? "",
                    ["@details"] = query.ItemId.HasValue
                };
                var predicate = QueueFilterSql(query);
                var selected = cte + ", SelectedRows AS (SELECT * FROM QueueRows WHERE " + predicate + ") ";
                int total;
                await using (var count = QueueCommand(selected + "SELECT COUNT_BIG(*) FROM SelectedRows",parameters))
                    total = checked((int)Convert.ToInt64(await count.ExecuteScalarAsync(ct),CultureInfo.InvariantCulture));
                var page = Math.Clamp(query.Page,1,Math.Max(1,(int)Math.Ceiling(total/(double)query.PageSize)));
                parameters["@offset"] = (long)(page-1)*query.PageSize; parameters["@take"] = query.PageSize;
                var order = query.ItemId.HasValue ? "CASE WHEN Source=N'ScheduledJob' THEN 0 ELSE 1 END,InternalId" : QueueOrderSql(query);
                var keys=new List<(string Source,long Id)>(query.PageSize);
                using (ReportReadBudget.Begin())
                await using (var command=QueueCommand(selected+"SELECT Source,InternalId FROM SelectedRows ORDER BY "+order+" OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY",parameters))
                await using (var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
                    while(await reader.ReadAsync(ct)) keys.Add((reader.GetString(0),reader.GetInt64(1)));
                parameters["@keys"]=JsonSerializer.Serialize(keys.Select(key=>new {source=key.Source,id=key.Id}));
                var rows = new List<(long InternalId,ScheduledQueueItemDto Item)>(query.PageSize);
                using (ReportReadBudget.Begin())
                await using (var command = QueueCommand(selected + """
                    SELECT r.InternalId,r.PublicId,r.Source,r.Name,r.Module,r.ScheduleType,r.IsEnabled,r.NextRunAt,r.LastRunAt,
                      CASE WHEN @details=1 THEN r.LastResultMessage ELSE LEFT(r.LastResultMessage,2000) END LastResultMessage,
                      r.Status,r.QueueState FROM QueueRows r
                    JOIN OPENJSON(@keys) WITH(Source nvarchar(32) '$.source',Id bigint '$.id') k ON k.Source=r.Source AND k.Id=r.InternalId
                    """,parameters))
                await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command,ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        var source = reader.GetString(2); var enabled = reader.GetBoolean(6); var status = reader.GetString(10);
                        rows.Add((reader.GetInt64(0),new(reader.GetGuid(1),reader.GetString(3),reader.GetString(4),reader.GetString(5),enabled,
                            reader.IsDBNull(7)?null:reader.GetFieldValue<DateTimeOffset>(7),reader.IsDBNull(8)?null:reader.GetFieldValue<DateTimeOffset>(8),
                            reader.GetString(9),status,reader.GetString(11),status==ExecutionQueueStatuses.Running,
                            source=="ScheduledJob",source=="ScheduledJob" && enabled && !paused,source)));
                    }
                }
                var byKey=rows.ToDictionary(row=>(row.Item.Source,row.InternalId));
                rows=keys.Select(key=>byKey[(key.Source,key.Id)]).ToList();
                var jobs = rows.Where(row => row.Item.Source=="ScheduledJob").ToDictionary(row=>row.InternalId,row=>row.Item.Id);
                var restrictedReports = new HashSet<long>();
                if (_permissions is not null && jobs.Count > 0)
                {
                    var ids = jobs.Keys.ToArray();
                    var reportJobs = await _db.ScheduledJobs.AsNoTracking().Where(job => ids.Contains(job.Id) && job.JobType == "Report")
                        .Select(job => new ScheduledJob { Id = job.Id, Code = job.Code, JobType = job.JobType, ParametersJson = job.ParametersJson })
                        .ToListAsync(ct);
                    if (reportJobs.Count > 0)
                    {
                        var grants = (await _permissions.ReadCurrentAsync(ct)).ToHashSet(StringComparer.Ordinal);
                        restrictedReports = reportJobs.Where(job => !ReportService.CanConfigureScheduledReport(job, grants))
                            .Select(job => job.Id).ToHashSet();
                    }
                }
                using (ReportReadBudget.Begin())
                {
                    var operations = await GovernedOperationSummaryQuery.LatestByEntityAsync(_db,ModelActionExecutionPolicies.ScheduledJobEntityType,jobs,ct);
                    for (var i=0;i<rows.Count;i++)
                    {
                        var row=rows[i]; if(row.Item.Source!="ScheduledJob") continue;
                        var own=operations.GetValueOrDefault(row.InternalId) ?? [];
                        var deleting=own.Any(IsActiveDeletion);
                        var canConfigureReport = !restrictedReports.Contains(row.InternalId);
                        rows[i]=(row.InternalId,row.Item with { DeletionPending=deleting,CanPause=!deleting,
                            CanRunNow=row.Item.IsEnabled && !paused && !deleting && canConfigureReport,
                            CanConfigureReport=canConfigureReport, GovernedOperations=own });
                    }
                }
                return new ScheduledQueueOverviewDto(total,rows.Select(row=>row.Item).ToArray(),[],paused,
                    paused?"Cola pausada: no se tomarán nuevas ejecuciones hasta reactivar.":"Cola operativa unificada: procesos programados y trabajos reales del Worker.",page,query.PageSize);
            }
            finally
            {
                if(deletionMap is not null)
                {
                    try { await using var drop=QueueCommand("DROP TABLE IF EXISTS ["+deletionMap+"]",new Dictionary<string,object?>()); drop.CommandTimeout=5; await drop.ExecuteNonQueryAsync(CancellationToken.None); }
                    catch { /* El cierre de conexión también retira la temporal; conservar el fallo original. */ }
                }
            }
        },cancellationToken,IsolationLevel.Snapshot);
    }

    private static string QueueLabelSql(string field, IEnumerable<(string Code,string Label)> labels) =>
        "CASE "+field+" COLLATE Latin1_General_100_BIN2 "+string.Join(' ',labels.Select(pair=>"WHEN N'"+pair.Code+"' THEN N'"+pair.Label+"'"))+" ELSE "+field+" END";

    private static string QueueSourceSql(string? deletionMap)
    {
        var errorBlank=ReportService.ReportSqlTrim("q.ErrorMessage"); var progressBlank=ReportService.ReportSqlTrim("q.ProgressMessage");
        return $$"""
            WITH QueueSource AS (
              SELECT e.Id InternalId,e.PublicId,N'ScheduledJob' Source,COALESCE(e.Name,N'') Name,COALESCE(e.JobType,N'') Module,
                COALESCE(e.ScheduleType,N'Manual') ScheduleType,e.IsEnabled,e.NextRunAt,e.LastRunAt,COALESCE(e.LastResultMessage,N'') LastResultMessage,
                COALESCE(e.Status,N'Idle') Status,
                CASE WHEN @paused=1 THEN N'Cola pausada' WHEN e.IsEnabled=0 THEN N'Deshabilitado'
                  WHEN e.NextRunAt<=@now THEN N'Listo para ejecutar' ELSE N'En espera' END QueueState
              FROM sataxis.ScheduledJob e WHERE e.IsDeleted=0
              UNION ALL
              SELECT q.Id,q.PublicId,N'ExecutionQueue',
                COALESCE(c.Name,CASE WHEN NULLIF({{progressBlank}},N'') IS NULL THEN N'Certificación' ELSE q.ProgressMessage END),
                N'Certification',CASE WHEN q.Status=N'Scheduled' OR q.AvailableAt>@now THEN N'Programada' ELSE N'Manual' END,
                CONVERT(bit,CASE WHEN q.CancelRequested=1 THEN 0 ELSE 1 END),q.AvailableAt,q.StartedAt,
                CASE WHEN NULLIF({{errorBlank}},N'') IS NULL THEN COALESCE(q.ProgressMessage,N'') ELSE q.ErrorMessage END,q.Status,
                CASE WHEN @paused=1 THEN N'Cola pausada' WHEN q.Status=N'Running' THEN N'En ejecución' WHEN q.Status=N'Paused' THEN N'Pausado'
                  WHEN q.Status=N'Scheduled' OR q.AvailableAt>@now THEN N'En espera' ELSE N'Listo para ejecutar' END
              FROM sataxis.ExecutionQueueItem q
              LEFT JOIN sataxis.CertificationCampaignRun run ON q.EntityType=N'CertificationCampaignRun' AND run.Id=q.EntityId AND run.IsDeleted=0
              LEFT JOIN sataxis.CertificationCampaign c ON c.Id=CASE WHEN q.EntityType=N'CertificationCampaignRun' THEN run.CertificationCampaignId ELSE q.EntityId END
              WHERE q.IsDeleted=0 AND q.QueueName=N'certification'
                AND (q.Status IN(N'Queued',N'Scheduled',N'Running',N'Retry',N'Paused') OR q.PublicId=@itemId)
            ), QueueRows AS (
              SELECT s.*,CONVERT(bit,{{(deletionMap is null ? "0" : "CASE WHEN g.Id IS NULL THEN 0 ELSE 1 END")}}) DeletionPending
              FROM QueueSource s {{(deletionMap is null ? "" : "LEFT JOIN ["+deletionMap+"] g ON s.Source=N'ScheduledJob' AND g.Id=s.InternalId")}}
            )
            """;
    }

    private static string QueueFilterSql(ScheduledQueueQueryRequest request)
    {
        var where="(@itemId IS NULL OR PublicId=@itemId) AND (@source=N'' OR Source=@source)";
        if(request.ItemId.HasValue) return where;
        where+=" AND (@search=N'' OR CHARINDEX(UPPER(@search) COLLATE Latin1_General_100_BIN2,UPPER(Name) COLLATE Latin1_General_100_BIN2)>0"
            +" OR CHARINDEX(UPPER(@search) COLLATE Latin1_General_100_BIN2,UPPER(Module) COLLATE Latin1_General_100_BIN2)>0"
            +" OR CHARINDEX(UPPER(@search) COLLATE Latin1_General_100_BIN2,UPPER(QueueState) COLLATE Latin1_General_100_BIN2)>0)";
        return where+" AND "+(request.Filter switch
        {
            "waiting"=>"(QueueState IN(N'En espera',N'Listo para ejecutar') OR Status IN(N'Idle',N'Queued',N'Scheduled',N'Ready'))",
            "running"=>"(QueueState=N'En ejecución' OR Status=N'Running')",
            "paused"=>"(QueueState IN(N'Pausado',N'Cola pausada') OR Status=N'Paused')",
            "disabled"=>"(QueueState=N'Deshabilitado' OR Status=N'Disabled' OR IsEnabled=0)",
            "completed"=>"Status IN(N'Completed',N'CompletedWithWarnings',N'Failed')", _=>"1=1"
        });
    }

    private static string QueueOrderSql(ScheduledQueueQueryRequest request)
    {
        var field=request.SortBy switch
        {
            "module"=>"Module", "scheduletype"=>QueueLabelSql("ScheduleType",QueueScheduleLabels),
            "nextrunat"=>"NextRunAt", "lastrunat"=>"LastRunAt", "lastresultmessage"=>"LastResultMessage",
            "queuestate"=>"CASE WHEN DeletionPending=1 THEN N'Eliminación pendiente' ELSE QueueState END",
            "status"=>"CASE WHEN DeletionPending=1 THEN N'Eliminación pendiente' WHEN IsEnabled=0 THEN N'Deshabilitado' ELSE "+QueueLabelSql("Status",QueueStatusLabels)+" END", _=>"Name"
        };
        var dates=request.SortBy is "nextrunat" or "lastrunat";
        var key=dates?field:ReportService.ReportSqlTrim(field);
        return "CASE WHEN "+key+" IS NULL"+(dates?"":" OR "+key+"=N''")+" THEN 1 ELSE 0 END,"+key
            +(dates?"":" COLLATE Modern_Spanish_100_CI_AI")+(string.Equals(request.SortDir,"desc",StringComparison.OrdinalIgnoreCase)?" DESC":" ASC")
            +",LOWER(CONVERT(nvarchar(36),PublicId)) COLLATE Latin1_General_100_BIN2,Source";
    }

    private DbCommand QueueCommand(string sql,IReadOnlyDictionary<string,object?> parameters)
    {
        var command=_db.Database.GetDbConnection().CreateCommand(); command.CommandText=sql;
        command.CommandTimeout=_db.Database.GetCommandTimeout() ?? 120; command.Transaction=_db.Database.CurrentTransaction?.GetDbTransaction();
        foreach(var pair in parameters)
        {
            var parameter=command.CreateParameter(); parameter.ParameterName=pair.Key; parameter.Value=pair.Value ?? DBNull.Value;
            parameter.DbType=pair.Key=="@itemId"?DbType.Guid:pair.Value is DateTimeOffset?DbType.DateTimeOffset:pair.Value is bool?DbType.Boolean
                :pair.Value is int?DbType.Int32:pair.Value is long?DbType.Int64:DbType.String;
            command.Parameters.Add(parameter);
        }
        return command;
    }

    private async Task<string> CreateQueueDeletionMapAsync(ScheduledQueueQueryRequest query,bool paused,CancellationToken ct)
    {
        var name="#QueueDeletion_"+Guid.NewGuid().ToString("N");
        await using(var create=QueueCommand("CREATE TABLE ["+name+"] (Id bigint NOT NULL PRIMARY KEY)",new Dictionary<string,object?>())) await create.ExecuteNonQueryAsync(ct);
        using var batch=new DataTable(); batch.Columns.Add("Id",typeof(long));
        using var bulk=new SqlBulkCopy((SqlConnection)_db.Database.GetDbConnection(),SqlBulkCopyOptions.Default,
            (SqlTransaction?)_db.Database.CurrentTransaction?.GetDbTransaction()) {DestinationTableName=name,EnableStreaming=true,BatchSize=512};
        bulk.ColumnMappings.Add("Id","Id");
        var parameters=new Dictionary<string,object?> { ["@paused"]=paused,["@now"]=ReportReadScope.EffectiveAt!.Value,
            ["@itemId"]=null,["@source"]=query.Source ?? "",["@search"]=query.Search?.Trim() ?? "" };
        var source=QueueSourceSql(null);
        long cursor=0;
        while(true)
        {
            using var budget=ReportReadBudget.Begin();
            parameters["@scanCursor"]=cursor;
            var roots=new List<(long Id,Guid PublicId)>(512);
            await using(var command=QueueCommand(source+"SELECT TOP(512) InternalId,PublicId FROM QueueRows WHERE Source=N'ScheduledJob' AND InternalId>@scanCursor AND "+QueueFilterSql(query)+" ORDER BY InternalId",parameters))
            await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
                while(await reader.ReadAsync(ct)) roots.Add((reader.GetInt64(0),reader.GetGuid(1)));
            if(roots.Count==0) break;
            var own=await GovernedOperationSummaryQuery.LatestByEntityAsync(_db,ModelActionExecutionPolicies.ScheduledJobEntityType,
                roots.ToDictionary(root=>root.Id,root=>root.PublicId),ct);
            foreach(var root in roots) if(own.GetValueOrDefault(root.Id)?.Any(IsActiveDeletion)==true) batch.Rows.Add(root.Id);
            if(batch.Rows.Count>0) { await bulk.WriteToServerAsync(batch,ct); batch.Clear(); }
            cursor=roots[^1].Id;
        }
        return name;
    }

    private static ScheduledQueueOverviewDto PageLegacyQueue(ScheduledQueueOverviewDto data,ScheduledQueueQueryRequest request)
    {
        var term=request.Search?.Trim() ?? "";
        var source=data.Items.Where(row=>(!request.ItemId.HasValue || row.Id==request.ItemId) && (string.IsNullOrEmpty(request.Source) || row.Source==request.Source));
        if(!request.ItemId.HasValue) source=source.Where(row=>
            (term.Length==0 || row.Name.Contains(term,StringComparison.OrdinalIgnoreCase) || row.Module.Contains(term,StringComparison.OrdinalIgnoreCase) || row.QueueState.Contains(term,StringComparison.OrdinalIgnoreCase))
            && (request.Filter switch
            {
                "waiting"=>row.QueueState is "En espera" or "Listo para ejecutar" || row.Status is "Idle" or "Queued" or "Scheduled" or "Ready",
                "running"=>row.QueueState=="En ejecución" || row.Status=="Running", "paused"=>row.QueueState is "Pausado" or "Cola pausada" || row.Status=="Paused",
                "disabled"=>row.QueueState=="Deshabilitado" || row.Status=="Disabled" || !row.IsEnabled,
                "completed"=>row.Status is "Completed" or "CompletedWithWarnings" or "Failed", _=>true
            }));
        var rows=source.ToArray(); var descending=string.Equals(request.SortDir,"desc",StringComparison.OrdinalIgnoreCase);
        static string Label(string code,IEnumerable<(string Code,string Label)> labels)=>labels.FirstOrDefault(pair=>pair.Code==code).Label ?? code;
        string Text(ScheduledQueueItemDto row)=>request.SortBy switch
        {
            "module"=>row.Module,"scheduletype"=>Label(row.ScheduleType,QueueScheduleLabels),"lastresultmessage"=>row.LastResultMessage,
            "queuestate"=>row.DeletionPending?"Eliminación pendiente":row.QueueState,
            "status"=>row.DeletionPending?"Eliminación pendiente":Label(row.IsEnabled?row.Status:"Disabled",QueueStatusLabels),_=>row.Name
        };
        IOrderedEnumerable<ScheduledQueueItemDto> ordered;
        if(request.SortBy is "nextrunat" or "lastrunat")
        {
            DateTimeOffset? Date(ScheduledQueueItemDto row)=>request.SortBy=="nextrunat"?row.NextRunAt:row.LastRunAt;
            var present=rows.OrderBy(row=>Date(row) is null);
            ordered=descending?present.ThenByDescending(Date):present.ThenBy(Date);
        }
        else
        {
            var compare=Comparer<string>.Create((left,right)=>CultureInfo.GetCultureInfo("es").CompareInfo.Compare(left,right,CompareOptions.IgnoreCase|CompareOptions.IgnoreNonSpace));
            var present=rows.OrderBy(row=>string.IsNullOrWhiteSpace(Text(row)));
            ordered=descending?present.ThenByDescending(row=>Text(row).Trim(),compare):present.ThenBy(row=>Text(row).Trim(),compare);
        }
        var page=Math.Clamp(request.Page,1,Math.Max(1,(int)Math.Ceiling(rows.Length/(double)request.PageSize)));
        return data with {Total=rows.Length,Items=ordered.ThenBy(row=>row.Id.ToString(),StringComparer.Ordinal).ThenBy(row=>row.Source,StringComparer.Ordinal)
            .Skip((page-1)*request.PageSize).Take(request.PageSize).ToArray(),Page=page,PageSize=request.PageSize};
    }
}
