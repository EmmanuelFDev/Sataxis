using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task<bool> PreparePersonContextsAsync(PersonQueryTables tables,PersonRunHeader header,CancellationToken ct)
    {
        await using var command=PersonQueryCommand($"""
            DECLARE @contexts nvarchar(max);
            SELECT TOP(1) @contexts=j.[value]
            FROM sataxis.CertificationCampaignRun r
            CROSS APPLY OPENJSON(CASE WHEN ISJSON(r.ScopeSnapshotJson)=1 THEN r.ScopeSnapshotJson ELSE NCHAR(123)+NCHAR(125) END) j
            WHERE r.Id=@runId AND UPPER(j.[key]) COLLATE Latin1_General_100_BIN2=N'PERSONCONTEXTS' AND j.[type]=4;
            INSERT INTO {tables.Contexts}(Ordinal,Body)
            SELECT CONVERT(bigint,j.[key])+1,COALESCE(j.[value],N'null') FROM OPENJSON(COALESCE(@contexts,N'[]')) j;
            SELECT CONVERT(bit,CASE WHEN @contexts IS NULL THEN 0 ELSE 1 END);
            """,("@runId",header.Id));
        var historical=(bool)(await command.ExecuteScalarAsync(ct))!;
        if(!historical) await PrepareFallbackPersonContextsAsync(tables,header,ct);
        return historical;
    }

    private async Task PrepareFallbackPersonContextsAsync(PersonQueryTables tables,PersonRunHeader header,CancellationToken ct)
    {
        var json=await _db.CertificationCampaignRuns.AsNoTracking().Where(x=>x.Id==header.Id)
            .Select(x=>x.ScopeSnapshotJson).SingleAsync(ct);
        var scope=CertificationScope.Parse(json);
        var ids=scope.PersonIds.Count>0 ? scope.PersonIds.ToArray()
            : await _db.CertificationItems.AsNoTracking().Where(x=>x.CertificationCampaignRunId==header.Id && x.PersonId.HasValue)
                .Select(x=>x.PersonId!.Value).Distinct().ToArrayAsync(ct);
        if(ids.Length==0) return;
        var orderedIds=await _db.Persons.AsNoTracking().Where(x=>ids.Contains(x.Id)
                && (!header.CompanyId.HasValue || x.CompanyId==header.CompanyId))
            .OrderBy(x=>x.LastName).ThenBy(x=>x.FirstName).ThenBy(x=>x.Id).Select(x=>x.Id).ToArrayAsync(ct);
        using var output=new DataTable(); output.Columns.Add("Ordinal",typeof(long)); output.Columns.Add("Body",typeof(string));
        long ordinal=0;
        foreach(var batch in orderedIds.Chunk(512))
        {
            using var budget=ReportReadBudget.Begin();
            var contexts=await BuildPersonContextSnapshotsAsync(scope with { PersonIds=batch.ToHashSet(),IncludeInactive=true },
                header.CompanyId,header.StartedAt,ct);
            foreach(var context in contexts) output.Rows.Add(++ordinal,JsonSerializer.Serialize(context));
            await WritePersonQueryBatchAsync(tables.Contexts,output,ct);
        }
    }

    private async Task<Dictionary<long,CertificationPersonResultMetrics>> ReadPersonMetricsAsync(PersonQueryTables tables,
        IEnumerable<long> ids,CancellationToken ct)
    {
        var output=new Dictionary<long,CertificationPersonResultMetrics>();
        await using var command=PersonQueryCommand($"SELECT m.PersonId,m.Body FROM {tables.Metrics} m JOIN OPENJSON(@ids) WITH(Id bigint '$') j ON j.Id=m.PersonId;",
            ("@ids",JsonSerializer.Serialize(ids.Distinct())));
        await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
        while(await reader.ReadAsync(ct)) output.Add(reader.GetInt64(0),
            JsonSerializer.Deserialize<CertificationPersonResultMetrics>(reader.GetString(1),PersonQueryJson)
                ??throw new InvalidOperationException("No se pudieron leer los indicadores de certificación."));
        return output;
    }

    private async Task<bool> PreparePersonQueryKeysAsync(PersonQueryTables tables,PersonRunHeader header,
        CertificationPersonResultQuery query,bool historical,CancellationToken ct)
    {
        using var output=new DataTable();
        output.Columns.Add("Ordinal",typeof(long)); output.Columns.Add("PersonId",typeof(long));
        output.Columns.Add("Status",typeof(string)); output.Columns.Add("Matches",typeof(bool)); output.Columns.Add("Rank",typeof(int));
        output.Columns.Add("MissingA",typeof(bool)); output.Columns.Add("A",typeof(byte[]));
        output.Columns.Add("MissingB",typeof(bool)); output.Columns.Add("B",typeof(byte[])); output.Columns.Add("Instant",typeof(DateTimeOffset));
        long cursor=0; var size=512; var search=query.Search?.Trim()??"";
        try
        {
            while(true)
            {
                var contexts=new List<(long Ordinal,CertificationPersonContextSnapshot Person)>(size);
                using var budget=ReportReadBudget.Begin();
                try
                {
                    await using var command=PersonQueryCommand($"SELECT TOP(@size) Ordinal,Body FROM {tables.Contexts} WHERE Ordinal>@cursor ORDER BY Ordinal;",
                        ("@size",size),("@cursor",cursor));
                    await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
                    while(await reader.ReadAsync(ct)) contexts.Add((reader.GetInt64(0),
                        JsonSerializer.Deserialize<CertificationPersonContextSnapshot>(reader.GetString(1),PersonQueryJson)
                            ??throw new InvalidOperationException("La instantánea de Persona no contiene un contexto válido.")));
                }
                catch(InvalidOperationException) when(budget.WindowExceeded && size>1)
                {
                    size=Math.Max(1,Math.Min(size,Math.Max(1,contexts.Count))/2); continue;
                }
                if(contexts.Count==0) return historical;
                var metrics=await ReadPersonMetricsAsync(tables,contexts.Select(x=>x.Person.PersonId),ct);
                foreach(var (ordinal,person) in contexts)
                {
                    if(header.CompanyId.HasValue && person.CompanyId!=header.CompanyId) continue;
                    var row=new CertificationPersonResult(person,metrics.GetValueOrDefault(person.PersonId)??EmptyPersonMetrics,historical);
                    var key=CertificationPersonResultOrdering.CreateQueryKey(row,query.SortBy);
                    output.Rows.Add(ordinal,person.PersonId,row.Metrics.Status,search.Length==0||PersonResultContains(row,search),
                        key.Rank,key.MissingA,(object?)key.A??DBNull.Value,key.MissingB,(object?)key.B??DBNull.Value,(object?)key.Instant??DBNull.Value);
                }
                await WritePersonQueryBatchAsync(tables.Keys,output,ct);
                cursor=contexts[^1].Ordinal;
            }
        }
        catch(JsonException) when(historical)
        {
            // La lectura anterior descartaba toda la captura si no podía deserializarla.
            await using(var clear=PersonQueryCommand($"DELETE FROM {tables.Keys}; DELETE FROM {tables.Contexts};"))
                await clear.ExecuteNonQueryAsync(ct);
            await PrepareFallbackPersonContextsAsync(tables,header,ct);
            return await PreparePersonQueryKeysAsync(tables,header,query,false,ct);
        }
    }
}
