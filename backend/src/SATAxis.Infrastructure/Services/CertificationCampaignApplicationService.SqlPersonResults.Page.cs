using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private static readonly string[] PersonQueryStatuses=[CertificationPersonResultStatuses.CertifiedWithoutFindings,
        CertificationPersonResultStatuses.WithFindings,CertificationPersonResultStatuses.CoverageIncomplete,
        CertificationPersonResultStatuses.NoApplicableAccess];

    private async Task<CertificationPersonResultPage> ReadPersonQueryPageAsync(PersonQueryTables tables,Guid runId,
        CertificationPersonResultQuery query,bool historical,CancellationToken ct)
    {
        var requestedStatus=query.Status?.Trim()??"";
        var status=PersonQueryStatuses.FirstOrDefault(x=>x.Equals(requestedStatus,StringComparison.OrdinalIgnoreCase));
        var statusClause=requestedStatus.Length==0 ? "1=1" : status is null ? "1=0" : "k.Status=@status";
        if(query.ExcludeIncomplete) statusClause=$"({statusClause}) AND k.Status<>@incomplete";
        var maximum=query.ExcludeIncomplete
            ? $"COALESCE(MAX(CASE WHEN {statusClause} THEN TRY_CONVERT(int,JSON_VALUE(m.Body,'$.TotalDeviationCount')) END),0)"
            : "0";
        var metricsJoin=query.ExcludeIncomplete?$"LEFT JOIN {tables.Metrics} m ON m.PersonId=k.PersonId":"";
        var parameters=new (string Name,object? Value)[] { ("@status",status??""),
            ("@clean",PersonQueryStatuses[0]),("@findings",PersonQueryStatuses[1]),
            ("@incomplete",PersonQueryStatuses[2]),("@noAccess",PersonQueryStatuses[3]) };
        CertificationPersonResultCounts counts; int total; int maximumDeviationCount;
        await using(var command=PersonQueryCommand($"""
            SELECT COUNT_BIG(*),COUNT_BIG(CASE WHEN k.Status=@clean THEN 1 END),
                COUNT_BIG(CASE WHEN k.Status=@findings THEN 1 END),COUNT_BIG(CASE WHEN k.Status=@incomplete THEN 1 END),
                COUNT_BIG(CASE WHEN k.Status=@noAccess THEN 1 END),COUNT_BIG(CASE WHEN {statusClause} THEN 1 END),{maximum}
            FROM {tables.Keys} k {metricsJoin} WHERE k.Matches=1;
            """,parameters))
        await using(var reader=await command.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct);
            counts=new(checked((int)reader.GetInt64(0)),checked((int)reader.GetInt64(1)),checked((int)reader.GetInt64(2)),
                checked((int)reader.GetInt64(3)),checked((int)reader.GetInt64(4)));
            total=checked((int)reader.GetInt64(5));
            maximumDeviationCount=reader.GetInt32(6);
        }
        var size=Math.Clamp(query.PageSize,1,100);
        var page=Math.Clamp(query.Page,1,Math.Max(1,(int)Math.Ceiling(total/(double)size)));
        var direction=query.SortDir?.Equals("desc",StringComparison.OrdinalIgnoreCase)==true ? "DESC" : "ASC";
        var order=$"k.Rank,k.MissingA,k.A {direction},k.MissingB,k.B {direction},k.Instant {direction},k.PersonId,k.Ordinal";
        var items=new List<CertificationPersonResult>(size);
        using var budget=ReportReadBudget.Begin();
        var pageSql=query.SortBy?.Equals("statusMap",StringComparison.OrdinalIgnoreCase)==true
            ? $"""
                WITH StatusMap AS (
                    SELECT c.Body AS PersonBody,m.Body AS MetricsBody,
                        CASE WHEN COALESCE(TRY_CONVERT(int,JSON_VALUE(m.Body,'$.TotalDeviationCount')),0)>0 THEN 1 ELSE 0 END AS HasDeviation,
                        ROW_NUMBER() OVER(PARTITION BY CASE WHEN COALESCE(TRY_CONVERT(int,JSON_VALUE(m.Body,'$.TotalDeviationCount')),0)>0 THEN 1 ELSE 0 END
                            ORDER BY k.MissingA,k.A,k.MissingB,k.B,k.PersonId,k.Ordinal) AS GroupOrdinal,
                        COUNT_BIG(*) OVER(PARTITION BY CASE WHEN COALESCE(TRY_CONVERT(int,JSON_VALUE(m.Body,'$.TotalDeviationCount')),0)>0 THEN 1 ELSE 0 END) AS GroupCount,
                        k.PersonId,k.Ordinal
                    FROM {tables.Keys} k JOIN {tables.Contexts} c ON c.Ordinal=k.Ordinal
                    LEFT JOIN {tables.Metrics} m ON m.PersonId=k.PersonId
                    WHERE k.Matches=1 AND {statusClause}
                )
                SELECT PersonBody,MetricsBody FROM StatusMap
                ORDER BY CONVERT(float,GroupOrdinal-1)/NULLIF(GroupCount,0),HasDeviation DESC,PersonId,Ordinal
                OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;
                """
            : $"""
                SELECT c.Body,m.Body FROM {tables.Keys} k JOIN {tables.Contexts} c ON c.Ordinal=k.Ordinal
                LEFT JOIN {tables.Metrics} m ON m.PersonId=k.PersonId
                WHERE k.Matches=1 AND {statusClause} ORDER BY {order} OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;
                """;
        await using(var command=PersonQueryCommand(pageSql,
            ("@status",status??""),("@incomplete",PersonQueryStatuses[2]),("@offset",(long)(page-1)*size),("@size",size)))
        await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
        {
            while(await reader.ReadAsync(ct)) items.Add(new(
                JsonSerializer.Deserialize<CertificationPersonContextSnapshot>(reader.GetString(0),PersonQueryJson)
                    ??throw new InvalidOperationException("No se pudo leer el contexto de Persona de certificación."),
                reader.IsDBNull(1)?EmptyPersonMetrics:JsonSerializer.Deserialize<CertificationPersonResultMetrics>(reader.GetString(1),PersonQueryJson)
                    ??throw new InvalidOperationException("No se pudieron leer los indicadores de certificación."),historical));
        }
        return new(runId,page,size,total,counts,items,maximumDeviationCount);
    }
}
