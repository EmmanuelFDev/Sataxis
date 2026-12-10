using System.Data;
using System.Text.Json;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    // Algunos contratos de detalle todavía devuelven todos los resúmenes por Persona.
    // Se conserva ese contrato, pero nunca se reconstruye una lista de todos los ítems.
    private Task<List<CertificationPersonResult>> BuildPersonResultsSqlAsync(PersonRunHeader header,
        Guid? personPublicId,CancellationToken ct)
        =>SataxisEfTransaction.ExecuteReadOnlyAsync(_db,async token=>
        {
            var tables=PersonQueryTables.Create();
            try
            {
                await CreatePersonQueryTablesAsync(tables,token);
                var historical=await PreparePersonContextsAsync(tables,header,token);
                await PreparePersonOutcomeGroupsAsync(tables,header.Id,token);
                await PreparePersonMetricRowsAsync(tables,token);
                try { return await ReadPersonResultRowsAsync(tables,header.CompanyId,personPublicId,historical,token); }
                catch(JsonException) when(historical)
                {
                    await using(var clear=PersonQueryCommand($"DELETE FROM {tables.Contexts};"))
                        await clear.ExecuteNonQueryAsync(token);
                    await PrepareFallbackPersonContextsAsync(tables,header,token);
                    return await ReadPersonResultRowsAsync(tables,header.CompanyId,personPublicId,false,token);
                }
            }
            finally { await DropPersonQueryTablesAsync(tables); }
        },ct,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??IsolationLevel.Snapshot);

    private async Task<List<CertificationPersonResult>> ReadPersonResultRowsAsync(PersonQueryTables tables,
        long? companyId,Guid? personPublicId,bool historical,CancellationToken ct,long? personInternalId=null)
    {
        var results=new List<CertificationPersonResult>();
        await foreach(var result in StreamPersonResultRowsAsync(tables,companyId,personPublicId,historical,ct,personInternalId))
            results.Add(result);
        return results;
    }

    private async IAsyncEnumerable<CertificationPersonResult> StreamPersonResultRowsAsync(PersonQueryTables tables,
        long? companyId,Guid? personPublicId,bool historical,[EnumeratorCancellation] CancellationToken ct,long? personInternalId=null)
    {
        long cursor=0; var size=512;
        while(true)
        {
            var batch=new List<(long Ordinal,CertificationPersonContextSnapshot Person)>(size);
            using var budget=ReportReadBudget.Begin();
            try
            {
                await using var command=PersonQueryCommand($"SELECT TOP(@size) Ordinal,Body FROM {tables.Contexts} WHERE Ordinal>@cursor ORDER BY Ordinal;",
                    ("@size",size),("@cursor",cursor));
                await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
                while(await reader.ReadAsync(ct)) batch.Add((reader.GetInt64(0),
                    JsonSerializer.Deserialize<CertificationPersonContextSnapshot>(reader.GetString(1),PersonQueryJson)
                        ??throw new InvalidOperationException("La instantánea de Persona no contiene un contexto válido.")));
            }
            catch(InvalidOperationException) when(budget.WindowExceeded && size>1)
            {
                size=Math.Max(1,Math.Min(size,Math.Max(1,batch.Count))/2); continue;
            }
            if(batch.Count==0) yield break;
            var selected=batch.Where(x=>(!companyId.HasValue||x.Person.CompanyId==companyId)
                &&(!personPublicId.HasValue||x.Person.PersonPublicId==personPublicId)
                &&(!personInternalId.HasValue||x.Person.PersonId==personInternalId)).ToArray();
            var metrics=await ReadPersonMetricsAsync(tables,selected.Select(x=>x.Person.PersonId),ct);
            foreach(var entry in selected)
                yield return new CertificationPersonResult(entry.Person,
                    metrics.GetValueOrDefault(entry.Person.PersonId)??EmptyPersonMetrics,historical);
            cursor=batch[^1].Ordinal;
        }
    }
}
