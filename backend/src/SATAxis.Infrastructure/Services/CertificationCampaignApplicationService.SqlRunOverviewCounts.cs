using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    // Primera pieza de la cabecera separada. El detalle legacy no usa esta ruta
    // hasta completar también sus consumidores de cobertura/incidencias/jerarquía.
    internal Task<CertificationRunOverviewCounts?> ReadRunOverviewCountsSqlAsync(Guid runId,CancellationToken ct=default)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationRunOverviewCounts?>(_db,async token=>
        {
            var administrator=await CanReadAcrossCompaniesAsync(ct);
            var companyId=administrator?null:await ResolveActorCompanyIdAsync(token);
            if(!administrator&&!companyId.HasValue) return null;
            var header=await (from run in _db.CertificationCampaignRuns.AsNoTracking()
                join campaign in _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
                    on run.CertificationCampaignId equals campaign.Id
                where !run.IsDeleted&&run.PublicId==runId&&(administrator||campaign.CompanyId==companyId)
                select new PersonRunHeader(run.Id,campaign.CompanyId,run.StartedAt)).FirstOrDefaultAsync(token);
            if(header is null) return null;
            var tables=PersonQueryTables.Create();
            try
            {
                await CreatePersonQueryTablesAsync(tables,token);
                var historical=await PreparePersonContextsAsync(tables,header,token);
                // El cero es un grupo interno para ítems sin Persona, no una
                // Persona del catálogo. También participan del total de accesos.
                await PreparePersonOutcomeGroupsAsync(tables,header.Id,token,includeUnattributed:true);
                await PreparePersonMetricRowsAsync(tables,token);
                (int Total,int Certified,int Incomplete,int NotApplicable,int CompletelyEvaluated) people;
                try { people=await CountRunPopulationAsync(tables,header,historical,token); }
                catch(JsonException) when(historical)
                {
                    await using(var clear=PersonQueryCommand($"DELETE FROM {tables.Contexts};"))
                        await clear.ExecuteNonQueryAsync(token);
                    await PrepareFallbackPersonContextsAsync(tables,header,token);
                    people=await CountRunPopulationAsync(tables,header,false,token);
                }
                var accesses=new CertificationPersonResultSemantics.Accumulator();
                var missing=0; var excess=0; var forbidden=0; var orphan=0; var unmapped=0; var nonAccess=0;
                var peopleWithFindings=0; long? person=null; var personHasFinding=false;
                long cursor=0; var size=4096;
                while(true)
                {
                    var rows=new List<PersonOutcomeGroup>(size);
                    using var budget=ReportReadBudget.Begin();
                    try
                    {
                        await using var command=PersonQueryCommand($"SELECT TOP(@size) Ordinal,PersonId,ComparisonResult,AccessKind,Reason,ReasonType,Amount FROM {tables.Groups} WHERE Ordinal>@cursor ORDER BY Ordinal;",
                            ("@size",size),("@cursor",cursor));
                        await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,token);
                        while(await reader.ReadAsync(token)) rows.Add(new(reader.GetInt64(0),reader.GetInt64(1),
                            reader.IsDBNull(2)?null:reader.GetString(2),reader.IsDBNull(3)?"":reader.GetString(3),
                            reader.IsDBNull(4)?"":reader.GetString(4),reader.GetInt32(5),reader.GetInt64(6)));
                    }
                    catch(InvalidOperationException) when(budget.WindowExceeded&&size>1)
                    { size=Math.Max(1,Math.Min(size,Math.Max(1,rows.Count))/2); continue; }
                    if(rows.Count==0) break;
                    foreach(var row in rows)
                    {
                        if(row.ReasonType is not(0 or 1))
                            throw new InvalidOperationException("La evidencia de certificación contiene un motivo que no es texto.");
                        if(person.HasValue&&person.Value!=row.PersonId)
                        { if(person.Value!=0&&personHasFinding) peopleWithFindings=checked(peopleWithFindings+1); personHasFinding=false; }
                        person=row.PersonId;
                        var finding=CertificationPersonResultSemantics.IsFinding(row.Result);
                        personHasFinding|=finding;
                        var amount=checked((int)row.Amount);
                        if(!CertificationPersonIncidentProjector.IsAccess(row.Kind))
                        { if(finding) nonAccess=checked(nonAccess+amount); continue; }
                        accesses.Add(new(row.Result,row.Reason,row.Kind),amount);
                        // Estos cinco valores son comparaciones ordinales en el
                        // proyector vigente, independientes de Consolidate/Trim.
                        if(row.Result==CertificationAccessComparisonResults.Missing) missing=checked(missing+amount);
                        if(row.Result==CertificationAccessComparisonResults.Excess) excess=checked(excess+amount);
                        if(row.Result==CertificationAccessComparisonResults.Forbidden) forbidden=checked(forbidden+amount);
                        if(row.Result==CertificationAccessComparisonResults.Orphan) orphan=checked(orphan+amount);
                        if(row.Result==CertificationAccessComparisonResults.Unmapped) unmapped=checked(unmapped+amount);
                    }
                    cursor=rows[^1].Ordinal;
                }
                if(person is not null and not 0&&personHasFinding) peopleWithFindings=checked(peopleWithFindings+1);
                var sources=await ReadOverviewEvidenceSourcesAsync(header.Id,token);
                var incidents=await ReadRunIncidentCountsSqlAsync([header.Id],token,fullContext:true,evidenceSources:sources);
                var metrics=accesses.Build();
                return new(people.Total,people.Certified,peopleWithFindings,people.Incomplete,people.NotApplicable,people.CompletelyEvaluated,
                    metrics.TotalItems,metrics.EvaluatedCount,metrics.CompliantCount,metrics.FindingCount,metrics.NotEvaluableCount,
                    metrics.NotApplicableCount,missing,excess,forbidden,orphan,unmapped,nonAccess,
                    sources.Count(CertificationEvidenceSourceEvaluator.ProvesAbsence),
                    sources.Count(source=>CertificationEvidenceSourceEvaluator.IsAvailable(source)&&!CertificationEvidenceSourceEvaluator.ProvesAbsence(source)),
                    sources.Count(CertificationEvidenceSourceEvaluator.RequiresRetry),sources.Count(CertificationEvidenceSourceEvaluator.IsNotApplicable),
                    incidents.GetValueOrDefault(header.Id));
            }
            finally { await DropPersonQueryTablesAsync(tables); }
        },ct,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??System.Data.IsolationLevel.Snapshot);

    private async Task<(int Total,int Certified,int Incomplete,int NotApplicable,int CompletelyEvaluated)> CountRunPopulationAsync(
        PersonQueryTables tables,PersonRunHeader header,bool historical,CancellationToken ct)
    {
        var total=0; var certified=0; var incomplete=0; var notApplicable=0; var completelyEvaluated=0;
        var batch=new List<CertificationPersonResult>(512);
        void CountBatch()
        {
            var counts=CertificationRunOverviewProjector.Project([],batch,[]);
            total=checked(total+counts.TotalPeople); certified=checked(certified+counts.CertifiedPeople);
            incomplete=checked(incomplete+counts.CoverageIncompletePeople);
            notApplicable=checked(notApplicable+counts.NoApplicableAccessPeople);
            completelyEvaluated=checked(completelyEvaluated+counts.CompletelyEvaluatedPeople);
            batch.Clear();
        }
        await foreach(var row in StreamPersonResultRowsAsync(tables,header.CompanyId,null,historical,ct))
        { batch.Add(row); if(batch.Count==512) CountBatch(); }
        if(batch.Count>0) CountBatch();
        return(total,certified,incomplete,notApplicable,completelyEvaluated);
    }

    private async Task<List<CertificationEvidenceSourceResult>> ReadOverviewEvidenceSourcesAsync(long runId,CancellationToken ct)
    {
        const int maximumBytes=16*1024*1024;
        using var budget=ReportReadBudget.Begin();
        await using var command=PersonQueryCommand("""
            SELECT CONVERT(bigint,COALESCE(DATALENGTH(EvidenceSourcesJson),0)),
                CASE WHEN DATALENGTH(EvidenceSourcesJson)<=@maximum THEN EvidenceSourcesJson ELSE NULL END
            FROM sataxis.CertificationCampaignRun WHERE Id=@runId;
            """,("@runId",runId),("@maximum",maximumBytes));
        await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
        if(!await reader.ReadAsync(ct)) return [];
        if(reader.GetInt64(0)>maximumBytes)
            throw new InvalidOperationException("La captura de fuentes supera la capacidad de los metadatos del resumen de certificación.");
        return reader.IsDBNull(1)?[]:Deserialize<List<CertificationEvidenceSourceResult>>(reader.GetString(1))??[];
    }
}
