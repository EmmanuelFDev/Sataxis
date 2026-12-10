using System.Data;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task PreparePersonOutcomeGroupsAsync(PersonQueryTables tables,long runId,CancellationToken ct,
        bool includeUnattributed=false,string? selectedItemsTable=null)
    {
        // Se agrupan valores originales, no etiquetas ni reglas de cobertura.
        // BIN2 y longitud evitan juntar referencias distintas por case o espacios.
        await using var command=PersonQueryCommand($"""
            WITH raw AS (
                SELECT {(includeUnattributed ? "COALESCE(i.PersonId,CONVERT(bigint,0))" : "i.PersonId")} PersonId,i.AccessComparisonResult COLLATE Latin1_General_100_BIN2 ComparisonResult,
                    i.AccessKind COLLATE Latin1_General_100_BIN2 AccessKind,
                    reason.[value] COLLATE Latin1_General_100_BIN2 Reason,COALESCE(reason.[type],0) ReasonType
                FROM sataxis.CertificationItem i
                OUTER APPLY(SELECT TOP(1) j.[value],j.[type]
                    FROM OPENJSON(CASE WHEN ISJSON(i.AccessEvaluationEvidenceJson)=1 THEN i.AccessEvaluationEvidenceJson ELSE NCHAR(123)+NCHAR(125) END) j
                    WHERE UPPER(j.[key]) COLLATE Latin1_General_100_BIN2=N'EVALUATIONREASONCODE') reason
                WHERE i.CertificationCampaignRunId=@runId AND i.IsDeleted=0{(includeUnattributed ? "" : " AND i.PersonId IS NOT NULL")}
                    {(selectedItemsTable is null ? "" : $"AND EXISTS(SELECT 1 FROM {selectedItemsTable} selected WHERE selected.Id=i.Id)")}
            ), grouped AS (
                SELECT PersonId,ComparisonResult,AccessKind,Reason,ReasonType,COUNT_BIG(*) Amount FROM raw
                GROUP BY PersonId,ComparisonResult,DATALENGTH(ComparisonResult),AccessKind,DATALENGTH(AccessKind),
                    Reason,DATALENGTH(Reason),ReasonType
            )
            INSERT INTO {tables.Groups}(Ordinal,PersonId,ComparisonResult,AccessKind,Reason,ReasonType,Amount)
            SELECT ROW_NUMBER() OVER(ORDER BY PersonId),PersonId,ComparisonResult,AccessKind,Reason,ReasonType,Amount FROM grouped;
            """,("@runId",runId));
        await command.ExecuteNonQueryAsync(ct);
    }

    private sealed record PersonOutcomeGroup(long Ordinal,long PersonId,string? Result,string Kind,string Reason,int ReasonType,long Amount);

    private async Task PreparePersonMetricRowsAsync(PersonQueryTables tables,CancellationToken ct)
    {
        using var output=new DataTable();
        output.Columns.Add("PersonId",typeof(long)); output.Columns.Add("Body",typeof(string));
        long cursor=0; long? person=null;
        var accumulator=new CertificationPersonResultSemantics.Accumulator();
        var size=4096;
        while(true)
        {
            var groups=new List<PersonOutcomeGroup>(size);
            using var budget=ReportReadBudget.Begin();
            try
            {
                await using var command=PersonQueryCommand($"SELECT TOP(@size) Ordinal,PersonId,ComparisonResult,AccessKind,Reason,ReasonType,Amount FROM {tables.Groups} WHERE Ordinal>@cursor ORDER BY Ordinal;",
                    ("@size",size),("@cursor",cursor));
                await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
                while(await reader.ReadAsync(ct)) groups.Add(new(reader.GetInt64(0),reader.GetInt64(1),
                    reader.IsDBNull(2)?null:reader.GetString(2),reader.IsDBNull(3)?"":reader.GetString(3),
                    reader.IsDBNull(4)?"":reader.GetString(4),reader.GetInt32(5),reader.GetInt64(6)));
            }
            catch(InvalidOperationException) when(budget.WindowExceeded && size>1)
            {
                size=Math.Max(1,Math.Min(size,Math.Max(1,groups.Count))/2);
                continue;
            }
            if(groups.Count==0) break;
            // El lector está cerrado antes de escribir la siguiente tanda.
            foreach(var group in groups)
            {
                if(person.HasValue && person.Value!=group.PersonId)
                {
                    output.Rows.Add(person.Value,JsonSerializer.Serialize(accumulator.Build()));
                    if(output.Rows.Count>=512) await WritePersonQueryBatchAsync(tables.Metrics,output,ct);
                    accumulator=new();
                }
                person=group.PersonId;
                if(group.ReasonType is not (0 or 1))
                    throw new InvalidOperationException("La evidencia de certificación contiene un motivo que no es texto.");
                accumulator.Add(new(group.Result,group.Reason,group.Kind),checked((int)group.Amount));
            }
            cursor=groups[^1].Ordinal;
        }
        if(person.HasValue) output.Rows.Add(person.Value,JsonSerializer.Serialize(accumulator.Build()));
        await WritePersonQueryBatchAsync(tables.Metrics,output,ct);
    }
}
