using System.Data;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<CertificationPersonAccessPage?> GetPersonAccessPageAsync(Guid runId,Guid personId,
        CertificationPersonReadQuery query,string? nodeKey=null,CancellationToken cancellationToken=default)
        =>SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationPersonAccessPage?>(_db,async ct=>
        {
            ValidatePersonAccessQuery(query);
            var scope=await PreparePersonReadScopeAsync(runId,personId,nodeKey,ct);
            if(scope is null) return null;
            IncidentReadTables? incidents=null;
            try
            {
                // Sólo claves, búsqueda y orden. Los cuerpos completos se leen
                // después del OFFSET/FETCH y nunca forman una colección global.
                await PreparePersonAccessRowsAsync(scope,query,ct);
                var (page,size,total,unfiltered,keys)=await ReadPersonAccessKeysAsync(scope,query,ct);
                incidents=await PrepareIncidentReadIndexAsync(scope.Run.Id,scope.Sources,ct,
                    restrictPerson:true,personId:scope.Person.PersonId,selectedItemsTable:scope.Tables.Items);
                var ids=keys.Select(key=>key.Id).ToArray();
                var evaluations=await ReadPersonAccessEvaluationsAsync(scope,ids,false,ct);
                var incidentIds=new Dictionary<long,string>();
                if(ids.Length>0)
                {
                    await using var command=PersonQueryCommand($"""
                        SELECT k.Id,h.IncidentId FROM {incidents.Links} h JOIN {incidents.Keys} k ON k.Ordinal=h.Ordinal
                        WHERE k.Id IN(SELECT CONVERT(bigint,[value]) FROM OPENJSON(@ids));
                        """,("@ids",System.Text.Json.JsonSerializer.Serialize(ids)));
                    await using var reader=await command.ExecuteReaderAsync(ct);
                    while(await reader.ReadAsync(ct)) incidentIds[reader.GetInt64(0)]=reader.GetString(1);
                }
                return new(runId,scope.NodeKey,personId,page,size,total,unfiltered,keys.Select(key=>
                    new CertificationPersonAccessRow(PersonAccessKey(runId,scope.NodeKey,evaluations[key.Id]),
                        evaluations[key.Id] with{IncidentId=incidentIds.GetValueOrDefault(key.Id)})).ToArray());
            }
            finally
            {
                if(incidents is not null) await DropIncidentReadIndexAsync(incidents);
                await DropPersonReadScopeAsync(scope);
            }
        },cancellationToken,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??IsolationLevel.Snapshot);

    private static void ValidatePersonAccessQuery(CertificationPersonReadQuery query)
    {
        if(query.ResultFilter is not("all" or "compliant" or "deviation" or "not-evaluable"))
            throw new ArgumentException("El filtro de accesos no es válido.");
        if(query.SortBy is not("" or "access" or "account" or "comparison" or "explanation" or "coverage" or "expected" or "observed"))
            throw new ArgumentException("La columna de orden de accesos no es válida.");
        if(query.SortDir is not("asc" or "desc")) throw new ArgumentException("El sentido de orden de accesos no es válido.");
    }

    private static string PersonAccessKey(Guid runId,string nodeKey,CertificationEvaluation value)
        =>nodeKey.Length==0?value.CanonicalKey:Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"access|{runId:D}|{nodeKey}|{value.CanonicalKey}"))).ToLowerInvariant();
}
