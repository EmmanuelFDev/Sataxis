using System.Text.Json;
using System.Text.RegularExpressions;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task<CertificationRunFindingPage> ReadRunFindingPageAsync(string table,Guid runId,
        CertificationRunFindingQuery query,CancellationToken ct)
    {
        var terms=JsonSerializer.Serialize(Regex.Split(CertificationRunFindingPresenter.NormalizeSearch(query.Search??""),@"\s+")
            .Where(term=>term.Length>0));
        var statusGroup=query.Status=="open"?1:query.Status=="closed"?2:0;
        var predicate="""
            (@category=N'all' OR Category=@category) AND (@criticality=N'all' OR Criticality=@criticality)
            AND (@application IS NULL OR ApplicationId=@application) AND (@person IS NULL OR PersonId=@person)
            AND (@status=0 OR StatusGroup=@status)
            AND NOT EXISTS(SELECT 1 FROM OPENJSON(@terms) term WHERE CHARINDEX(term.[value] COLLATE Latin1_General_100_BIN2,SearchText)=0)
            """;
        (string Name,object? Value)[] parameters=[("@category",query.Category),("@criticality",query.Criticality),
            ("@application",query.ApplicationId),("@person",query.PersonId),("@status",statusGroup),("@terms",terms)];
        int total,unfiltered;
        await using(var count=PersonQueryCommand($"SELECT (SELECT COUNT_BIG(*) FROM {table}),(SELECT COUNT_BIG(*) FROM {table} WHERE {predicate});",parameters))
        await using(var reader=await count.ExecuteReaderAsync(ct))
        { await reader.ReadAsync(ct);unfiltered=checked((int)reader.GetInt64(0));total=checked((int)reader.GetInt64(1)); }
        var size=Math.Clamp(query.PageSize,1,100);
        var page=Math.Clamp(query.Page,1,Math.Max(1,(int)Math.Ceiling(total/(double)size)));
        var groups=new List<CertificationRunFindingGroupCount>();
        if(query.Grouping!="none")
        {
            var groupSelection=query.Grouping switch
            {
                "type"=>"Category,Category",
                "criticality"=>"CriticalityLabel,CriticalityLabel",
                "person"=>"CONVERT(varchar(36),PersonId),MAX(PersonLabel)",
                _=>throw new ArgumentException("La agrupación de Desvíos no es válida.")
            };
            var groupField=query.Grouping switch {"type"=>"Category","criticality"=>"CriticalityLabel",_=>"PersonId"};
            await using var command=PersonQueryCommand($"SELECT {groupSelection},COUNT_BIG(*) FROM {table} WHERE {predicate} AND ({groupField} IS NOT NULL) GROUP BY {groupField};",parameters);
            await using var reader=await command.ExecuteReaderAsync(ct);
            while(await reader.ReadAsync(ct)) groups.Add(new(reader.GetString(0),reader.GetString(1),checked((int)reader.GetInt64(2))));
        }
        var people=new List<CertificationRunFindingPersonOption>();
        await using(var command=PersonQueryCommand($"SELECT PersonId,MAX(PersonLabel),MAX(PersonEmployeeNumber) FROM {table} WHERE PersonId IS NOT NULL GROUP BY PersonId ORDER BY MAX(PersonOrder);"))
        await using(var reader=await command.ExecuteReaderAsync(ct))
            while(await reader.ReadAsync(ct)) people.Add(new(reader.GetGuid(0),reader.GetString(1),reader.GetString(2)));
        var groupingOrder=query.Grouping switch { "type"=>"CategoryOrder","criticality"=>"CriticalityOrder","person"=>"PersonOrder",_=>"" };
        var field=query.SortBy switch { "person"=>"PersonOrder","application"=>"ApplicationOrder","result"=>"ResultOrder",
            "recommendation"=>"RecommendationOrder","criticality"=>"CriticalityOrder","status"=>"StatusOrder",
            "createdAt"=>"CreatedOrder","updatedAt"=>"UpdatedOrder","dueDate"=>"DueOrder",_=>"" };
        var direction=query.SortDir?.Equals("desc",StringComparison.OrdinalIgnoreCase)==true?"DESC":"ASC";
        var order=groupingOrder.Length==0
            ? field.Length==0?"Ordinal":$"{field} {direction},Id"
            : field.Length==0||field==groupingOrder?$"{groupingOrder},Id":$"{groupingOrder},{field} {direction},Id";
        var items=new List<CertificationRunFinding>(size);
        var pageParameters=parameters.Concat(new (string,object?)[]{("@offset",(long)(page-1)*size),("@size",size)}).ToArray();
        using var budget=ReportReadBudget.Begin();
        await using(var command=PersonQueryCommand($"SELECT Body FROM {table} WHERE {predicate} ORDER BY {order} OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;",pageParameters))
        await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
            while(await reader.ReadAsync(ct)) items.Add(JsonSerializer.Deserialize<CertificationRunFinding>(reader.GetString(0),PersonQueryJson)
                ??throw new InvalidOperationException("No se pudo leer el Desvío de la ejecución."));
        return new(runId,page,size,total,unfiltered,groups,people,items);
    }
}
