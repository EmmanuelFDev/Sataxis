using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<CertificationIncidentAccessPage?> GetRunIncidentAccessesAsync(Guid runId,Guid rootItemId,
        string incidentId,CertificationIncidentAccessQuery query,CancellationToken cancellationToken=default)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationIncidentAccessPage?>(_db,async ct=>
        {
            if(query.ResultFilter is not("all" or "compliant" or "deviation" or "not-evaluable"))
                throw new ArgumentException("El filtro de resultado del acceso no es válido.");
            var scope=await FindIncidentItemScopeAsync(runId,rootItemId,ct);
            if(scope is null) return null;
            var sources=await ReadOverviewEvidenceSourcesAsync(scope.Run.Id,ct);
            var index=await PrepareIncidentReadIndexAsync(scope.Run.Id,sources,ct,true,scope.PersonId);
            PersonQueryTables? contexts=null;
            var rows=$"[#IncidentAccessRows_{Guid.NewGuid():N}]";
            try
            {
                await using(var exists=PersonQueryCommand($"SELECT COUNT_BIG(*) FROM {index.Headers} WHERE IncidentId=@incident;",("@incident",incidentId)))
                    if((long)(await exists.ExecuteScalarAsync(ct))! == 0) return null;
                contexts=await PrepareRunContextLookupAsync(scope.Run,ct);
                var applications=await ReadRunTechnicalApplicationsAsync(scope.Run.Id,ct);
                await using(var create=PersonQueryCommand($"""
                    CREATE TABLE {rows}(Ordinal bigint NOT NULL PRIMARY KEY,Body nvarchar(max) NOT NULL,
                        SearchValues nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,FilterGroup int NOT NULL,
                        AccessOrder varbinary(max) NOT NULL,AccountOrder varbinary(max) NOT NULL,
                        ApplicationOrder varbinary(max) NOT NULL,ResultOrder varbinary(max) NOT NULL,Evidence bit NOT NULL);
                    """)) await create.ExecuteNonQueryAsync(ct);
                await PrepareIncidentAccessRowsAsync(rows,index,incidentId,scope.Run,contexts,sources,applications,ct);
                return await ReadIncidentAccessPageAsync(rows,runId,incidentId,query,ct);
            }
            finally
            {
                try
                {
                    await using var drop=PersonQueryCommand("DROP TABLE IF EXISTS "+rows);
                    drop.CommandTimeout=5; await drop.ExecuteNonQueryAsync(CancellationToken.None);
                }
                catch(Exception error) when(error is DbException or InvalidOperationException)
                { /* Conservar el error original; el cierre o rollback retira la temporal. */ }
                if(contexts is not null) await DropPersonQueryTablesAsync(contexts);
                await DropIncidentReadIndexAsync(index);
            }
        },cancellationToken,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??IsolationLevel.Snapshot);

    private async Task<CertificationIncidentAccessPage> ReadIncidentAccessPageAsync(string rows,Guid runId,
        string incidentId,CertificationIncidentAccessQuery query,CancellationToken ct)
    {
        var group=query.ResultFilter switch { "compliant"=>1,"deviation"=>2,"not-evaluable"=>3,_=>0 };
        var search=(query.Search??"").Trim().ToLower(CultureInfo.GetCultureInfo("es-AR"));
        var predicate="(@group=0 OR FilterGroup=@group) AND (@search=N'' OR EXISTS(SELECT 1 FROM OPENJSON(SearchValues) term WHERE CHARINDEX(@search,term.[value] COLLATE Latin1_General_100_BIN2)>0))";
        int total,unfiltered;
        // El predicado incluye EXISTS: SQL Server no permite envolverlo en COUNT/SUM.
        // Contar ambos conjuntos por separado mantiene el filtro en SQL y no transfiere filas.
        await using(var count=PersonQueryCommand($"SELECT (SELECT COUNT_BIG(*) FROM {rows}),(SELECT COUNT_BIG(*) FROM {rows} WHERE {predicate});",("@group",group),("@search",search)))
        await using(var reader=await count.ExecuteReaderAsync(ct))
        { await reader.ReadAsync(ct); unfiltered=checked((int)reader.GetInt64(0)); total=checked((int)reader.GetInt64(1)); }
        var size=Math.Clamp(query.PageSize,1,100);
        var page=Math.Clamp(query.Page,1,Math.Max(1,(int)Math.Ceiling(total/(double)size)));
        var field=query.SortBy switch {
            "accessDisplayName"=>"AccessOrder","accountName"=>"AccountOrder","applicationName"=>"ApplicationOrder",
            "accessComparisonResult"=>"ResultOrder","evidenceAvailable"=>"Evidence",_=>"" };
        var direction=query.SortDir?.Equals("desc",StringComparison.OrdinalIgnoreCase)==true?"DESC":"ASC";
        var order=field.Length==0?"Ordinal":$"{field} {direction},Ordinal";
        var items=new List<CertificationEvaluation>(size);
        using var budget=ReportReadBudget.Begin();
        await using(var command=PersonQueryCommand($"""
            SELECT Body FROM {rows} WHERE {predicate} ORDER BY {order} OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;
            """,("@group",group),("@search",search),("@offset",(long)(page-1)*size),("@size",size)))
        await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
            while(await reader.ReadAsync(ct)) items.Add(JsonSerializer.Deserialize<CertificationEvaluation>(reader.GetString(0),PersonQueryJson)
                ??throw new InvalidOperationException("No se pudo leer el acceso relacionado con la incidencia."));
        return new(runId,incidentId,page,size,total,unfiltered,items);
    }
}
