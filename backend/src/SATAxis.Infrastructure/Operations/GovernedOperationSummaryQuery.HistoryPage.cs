using System.Data;
using System.Data.Common;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public static partial class GovernedOperationSummaryQuery
{
    internal static async Task<GovernedOperationHistoryPage> HistoryPageAsync(SataxisDbContext db,string entityType,
        IReadOnlyDictionary<long,Guid> entities,IReadOnlyCollection<long> completeEntities,Guid? sourceTask,
        bool movementOrder,GovernedOperationHistoryQuery query,CancellationToken ct)
    {
        if(!db.Database.IsSqlServer())
        {
            // El proveedor de pruebas conserva el oráculo canónico. Producción
            // usa exclusivamente la proyección por ventanas y el paginado SQL.
            var history=await HistoryByEntityAsync(db,entityType,entities,ct);
            var selected=entities.Keys.SelectMany(id=>(history.GetValueOrDefault(id)??[])
                .Where(value=>completeEntities.Contains(id)||value.TaskId==sourceTask)
                .OrderBy(value=>GovernedOperationSummaryFactory.ShouldExpose(value)?0:1));
            if(movementOrder) selected=selected.OrderByDescending(value=>value.ChildSummary.Failed>0||value.Status=="Failed"?2:value.BlocksEntityOperations?1:0);
            var all=selected.DistinctBy(value=>value.TaskId).ToArray();
            var fallbackSize=Math.Clamp(query.PageSize,1,100);
            var fallbackPage=Math.Clamp(query.Page,1,Math.Max(1,(int)Math.Ceiling(all.Length/(double)fallbackSize)));
            return new(fallbackPage,fallbackSize,all.Length,all.Any(value=>value.BlocksEntityOperations),all.FirstOrDefault(),
                all.Skip((fallbackPage-1)*fallbackSize).Take(fallbackSize).ToArray());
        }
        if(entities.Count==0) return new(1,Math.Clamp(query.PageSize,1,100),0,false,null,[]);
        var table=$"[#GovernedHistory_{Guid.NewGuid():N}]";
        try
        {
            await using(var create=HistoryCommand(db,$"""
                CREATE TABLE {table}(RootId bigint NOT NULL PRIMARY KEY,TaskId uniqueidentifier NOT NULL,Body nvarchar(max) NOT NULL,
                    UiPriority int NOT NULL,EntityOrder int NOT NULL,VisibilityGroup int NOT NULL,Priority int NOT NULL,
                    EntitySequence bigint NULL,RequestedTicks bigint NOT NULL,TaskOrder char(36) COLLATE Latin1_General_100_BIN2 NOT NULL,
                    Active bit NOT NULL);
                """)) await create.ExecuteNonQueryAsync(ct);
            var order=entities.Keys.Select((id,index)=>(id,index)).ToDictionary(pair=>pair.id,pair=>pair.index);
            var ids=entities.Keys.ToArray();var complete=completeEntities.ToArray();
            var types=GovernedExecutionQueueJobTypes.All.ToArray();
            var candidates=ExecutionQueueDependencyQuery.ReadCommittedForEntities(db,entityType,ids).AsNoTracking().IgnoreQueryFilters()
                .Where(item=>!item.IsDeleted&&EF.Constant(types).Contains(item.JobType)
                    &&(complete.Contains(item.EntityId!.Value)||sourceTask.HasValue&&item.PublicId==sourceTask.Value))
                .Where(item=>!db.ModelChangeRequests.Any(request=>request.ExecutionQueueItemId==item.Id));
            async Task WriteAsync(IReadOnlyList<HistoryRow> snapshots, CancellationToken token)
                {
                    using var rows=new DataTable();
                    rows.Columns.Add("RootId",typeof(long));rows.Columns.Add("TaskId",typeof(Guid));rows.Columns.Add("Body",typeof(string));
                    foreach(var name in new[]{"UiPriority","EntityOrder","VisibilityGroup","Priority"}) rows.Columns.Add(name,typeof(int));
                    rows.Columns.Add("EntitySequence",typeof(long));rows.Columns.Add("RequestedTicks",typeof(long));
                    rows.Columns.Add("TaskOrder",typeof(string));rows.Columns.Add("Active",typeof(bool));
                    foreach(var snapshot in snapshots)
                    {
                        var value=snapshot.Summary;var body=JsonSerializer.Serialize(value);
                        if(body.Length*2L>ReportReadBudget.RowBytes) throw ReportReadBudget.Capacity();
                        ReportReadBudget.Current?.Charge(body.Length*2L);
                        rows.Rows.Add(snapshot.RootId,value.TaskId,body,value.ChildSummary.Failed>0||value.Status=="Failed"?2:value.BlocksEntityOperations?1:0,
                            order[snapshot.EntityId],GovernedOperationSummaryFactory.ShouldExpose(value)?0:1,
                            GovernedOperationPresentation.Priority(value),(object?)value.EntitySequence??DBNull.Value,
                            value.RequestedAt.UtcTicks,value.TaskId.ToString("D"),value.BlocksEntityOperations);
                    }
                    // Validar el lote completo antes de escribir: una reducción de
                    // ventana por presupuesto no puede insertar una mitad duplicada.
                    using var copy=new SqlBulkCopy((SqlConnection)db.Database.GetDbConnection(),SqlBulkCopyOptions.Default,
                        (SqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction()) {DestinationTableName=table,EnableStreaming=true,BulkCopyTimeout=120};
                    foreach(DataColumn column in rows.Columns) copy.ColumnMappings.Add(column.ColumnName,column.ColumnName);
                    await copy.WriteToServerAsync(rows,token);
            }
            await VisitSummaryWindowsAsync(candidates,ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
                AccessRemediationDependencyQuery.ReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
                AccessRemediationDependencyQuery.SapAttemptsReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),
                ExecutionQueueDependencyQuery.ResourcesReadCommitted(db).AsNoTracking().IgnoreQueryFilters(),entities,db,
                (snapshots,token)=>WriteAsync(snapshots.Select(x=>new HistoryRow(x.Task.Id,x.Task.EntityId!.Value,x.Summary)).ToArray(),token),ct);
            await VisitRequestWindowsAsync(db,entityType,entities,true,WriteAsync,ct,complete,sourceTask);
            var ordering=(movementOrder?"UiPriority DESC,":"")+"EntityOrder,VisibilityGroup,Priority,EntitySequence DESC,RequestedTicks DESC,TaskOrder,RootId DESC";
            var ranked=$"WITH ranked AS(SELECT *,ROW_NUMBER() OVER(PARTITION BY TaskId ORDER BY {ordering}) DuplicateOrder FROM {table})";
            int total;bool active;
            await using(var count=HistoryCommand(db,$"{ranked} SELECT COUNT_BIG(*),COALESCE(MAX(CONVERT(int,Active)),0) FROM ranked WHERE DuplicateOrder=1;"))
            await using(var reader=await count.ExecuteReaderAsync(ct))
            {await reader.ReadAsync(ct);total=checked((int)reader.GetInt64(0));active=reader.GetInt32(1)!=0;}
            var size=Math.Clamp(query.PageSize,1,100);var page=Math.Clamp(query.Page,1,Math.Max(1,(int)Math.Ceiling(total/(double)size)));
            var values=new List<GovernedOperationSummaryDto>(size);GovernedOperationSummaryDto? representative=null;
            using var budget=ReportReadBudget.Begin();
            var json=new JsonSerializerOptions{PropertyNameCaseInsensitive=true};
            await using(var first=HistoryCommand(db,$"{ranked} SELECT TOP(1) Body FROM ranked WHERE DuplicateOrder=1 ORDER BY {ordering};"))
            await using(var reader=await ReportReadBudget.ExecuteReaderAsync(first,ct))
                if(await reader.ReadAsync(ct)) representative=JsonSerializer.Deserialize<GovernedOperationSummaryDto>(reader.GetString(0),json);
            await using(var command=HistoryCommand(db,$"{ranked} SELECT Body FROM ranked WHERE DuplicateOrder=1 ORDER BY {ordering} OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;",
                ("@offset",(long)(page-1)*size),("@size",size)))
            await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
                while(await reader.ReadAsync(ct)) values.Add(JsonSerializer.Deserialize<GovernedOperationSummaryDto>(reader.GetString(0),json)
                    ??throw new InvalidOperationException("No se pudo leer el historial de operaciones."));
            return new(page,size,total,active,representative,values);
        }
        finally
        {
            try{await using var drop=HistoryCommand(db,"DROP TABLE IF EXISTS "+table);drop.CommandTimeout=5;await drop.ExecuteNonQueryAsync(CancellationToken.None);}
            catch(Exception error) when(error is DbException or InvalidOperationException) { }
        }
    }

    private static DbCommand HistoryCommand(SataxisDbContext db,string sql,params(string Name,object? Value)[] parameters)
    {
        var command=db.Database.GetDbConnection().CreateCommand();command.CommandText=sql;command.CommandTimeout=120;
        command.Transaction=db.Database.CurrentTransaction?.GetDbTransaction();
        foreach(var (name,value) in parameters){var parameter=command.CreateParameter();parameter.ParameterName=name;parameter.Value=value??DBNull.Value;command.Parameters.Add(parameter);}
        return command;
    }
}
