using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<CertificationUnclassifiedExternalAccessPage?> GetUnclassifiedExternalAccessesAsync(Guid runId,
        int requestedPage=1,int requestedPageSize=25,Guid? connectorId=null,CancellationToken cancellationToken=default,
        Guid? personId=null,string? nodeKey=null)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationUnclassifiedExternalAccessPage?>(_db,async ct=>
        {
            if(!_db.Database.IsSqlServer())
                return await ReadUnclassifiedExternalAccessesAsync(runId,requestedPage,requestedPageSize,connectorId,ct,personId,nodeKey,null);
            var header=await FindReadRunHeaderAsync(runId,ct);
            if(header is null) return null;
            // Los IDs históricos permanecen en SQL; sólo se leen los nombres de
            // las Personas de la página y el contexto de la Persona seleccionada.
            var historical=false;
            await using(var command=PersonQueryCommand("""
                SELECT TOP(1) CONVERT(bit,CASE WHEN j.[type]=4 THEN 1 ELSE 0 END)
                FROM sataxis.CertificationCampaignRun r
                CROSS APPLY OPENJSON(CASE WHEN ISJSON(r.ScopeSnapshotJson)=1 THEN r.ScopeSnapshotJson ELSE N'{}' END) j
                WHERE r.Id=@run AND UPPER(j.[key]) COLLATE Latin1_General_100_BIN2=N'PERSONCONTEXTS';
                """,("@run",header.Id))) historical=await command.ExecuteScalarAsync(ct) is true;
            // No catalogados ya limita por los IDs capturados, sin volver a
            // filtrar su Empresa. Conservar ese alcance histórico del productor.
            var lookup=historical?await PrepareRunContextLookupAsync(header with {CompanyId=null},ct):null;
            if(lookup is {Historical:false})
            {
                await DropPersonQueryTablesAsync(lookup);
                lookup=null;
            }
            try
            {
                return await ReadUnclassifiedExternalAccessesAsync(runId,requestedPage,requestedPageSize,connectorId,ct,personId,nodeKey,lookup);
            }
            finally {if(lookup is not null) await DropPersonQueryTablesAsync(lookup);}
        },cancellationToken,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??System.Data.IsolationLevel.Snapshot);

    private async Task<CertificationPersonContextSnapshot?> ReadHistoricalPersonByPublicIdAsync(PersonQueryTables lookup,
        Guid personId,CancellationToken ct)
    {
        var people=new List<CertificationPersonContextSnapshot>(2);
        await using var command=PersonQueryCommand($"""
            SELECT TOP(2) c.Body FROM {lookup.Contexts} c
            WHERE EXISTS(SELECT 1 FROM OPENJSON(c.Body) j
                WHERE UPPER(j.[key]) COLLATE Latin1_General_100_BIN2=N'PERSONPUBLICID'
                AND j.[type]=1 AND TRY_CONVERT(uniqueidentifier,j.[value])=@person)
            ORDER BY c.Ordinal;
            """,("@person",personId));
        using var budget=ReportReadBudget.Begin();
        await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
        while(await reader.ReadAsync(ct))
            people.Add(JsonSerializer.Deserialize<CertificationPersonContextSnapshot>(reader.GetString(0),PersonQueryJson)
                ??throw new InvalidOperationException("No se pudo leer el contexto histórico de la Persona."));
        return people.SingleOrDefault();
    }
}
