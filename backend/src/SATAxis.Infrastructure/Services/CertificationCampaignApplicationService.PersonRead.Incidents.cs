using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<CertificationPersonIncidentPage?> GetPersonIncidentsPageAsync(Guid runId,Guid personId,
        CertificationPersonIncidentQuery query,string? nodeKey=null,CancellationToken cancellationToken=default)
        =>SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationPersonIncidentPage?>(_db,async ct=>
        {
            if(query.Severity is not("all" or "error" or "warning")) throw new ArgumentException("El filtro de incidencias no es válido.");
            if(query.SortBy is not("" or "title" or "accountName" or "message")) throw new ArgumentException("La columna de orden de incidencias no es válida.");
            if(query.SortDir is not("asc" or "desc")) throw new ArgumentException("El sentido de orden de incidencias no es válido.");
            var scope=await PreparePersonReadScopeAsync(runId,personId,nodeKey,ct);
            if(scope is null) return null;
            IncidentReadTables? index=null;
            try
            {
                index=await PrepareIncidentReadIndexAsync(scope.Run.Id,scope.Sources,ct,restrictPerson:true,
                    personId:scope.Person.PersonId,selectedItemsTable:scope.Tables.Items);
                await CreateRunIncidentRowsAsync(scope.Tables.Rows,ct,personRows:true);
                await PrepareRunIncidentRowsAsync(scope.Tables.Rows,index,scope.Run,scope.Contexts,scope.Sources,scope.Applications,ct,scope);
                return await ReadPersonIncidentPageAsync(scope,query,ct);
            }
            finally
            {
                if(index is not null) await DropIncidentReadIndexAsync(index);
                await DropPersonReadScopeAsync(scope);
            }
        },cancellationToken,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??IsolationLevel.Snapshot);

    private async Task<CertificationPersonIncidentPage> ReadPersonIncidentPageAsync(PersonReadScope scope,
        CertificationPersonIncidentQuery query,CancellationToken ct)
    {
        const string predicate="""
            (@severity=N'all' OR @severity=N'error' AND Severity=N'Error' OR @severity=N'warning' AND Severity<>N'Error')
            AND (@search=N'' OR EXISTS(SELECT 1 FROM OPENJSON(PersonSearch) s WHERE CHARINDEX(@search,s.[value] COLLATE Latin1_General_100_BIN2)>0))
            """;
        var search=(query.Search??"").Trim().ToLower(CultureInfo.GetCultureInfo("es-AR"));
        int total,unfiltered;
        await using(var count=PersonQueryCommand($"SELECT (SELECT COUNT_BIG(*) FROM {scope.Tables.Rows}),(SELECT COUNT_BIG(*) FROM {scope.Tables.Rows} WHERE {predicate});",
            ("@severity",query.Severity),("@search",search)))
        await using(var reader=await count.ExecuteReaderAsync(ct))
        {await reader.ReadAsync(ct);unfiltered=checked((int)reader.GetInt64(0));total=checked((int)reader.GetInt64(1));}
        var size=Math.Clamp(query.PageSize,1,100);var page=Math.Clamp(query.Page,1,Math.Max(1,(int)Math.Ceiling(total/(double)size)));
        var field=query.SortBy switch{"title"=>"PersonTitleOrder","accountName"=>"PersonAccountOrder","message"=>"PersonMessageOrder",_=>""};
        var direction=query.SortDir=="desc"?"DESC":"ASC";
        var order=(field.Length==0?"":$"{field} {direction},")+"CASE WHEN Id=@selected THEN 0 ELSE 1 END,CauseConnectorOrder,CauseAccountOrder,CauseIdOrder";
        var result=new List<CertificationPersonIncident>(size);using var budget=ReportReadBudget.Begin();
        await using(var command=PersonQueryCommand($"SELECT Body FROM {scope.Tables.Rows} WHERE {predicate} ORDER BY {order} OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;",
            ("@severity",query.Severity),("@search",search),("@selected",query.SelectedIncidentId),("@offset",(long)(page-1)*size),("@size",size)))
        await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
            while(await reader.ReadAsync(ct)) result.Add((JsonSerializer.Deserialize<CertificationRunIncidentSummary>(reader.GetString(0),PersonQueryJson)
                ??throw new InvalidOperationException("No se pudo leer la incidencia de la Identidad.")).Incident);
        return new(scope.RunPublicId,scope.NodeKey,scope.Person.PersonPublicId,page,size,total,unfiltered,result);
    }
}
