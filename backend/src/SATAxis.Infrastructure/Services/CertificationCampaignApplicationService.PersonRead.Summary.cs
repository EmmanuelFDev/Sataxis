using System.Data;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<CertificationPersonReadSummary?> GetPersonReadSummaryAsync(Guid runId,Guid personId,string? nodeKey=null,
        CancellationToken cancellationToken=default)
        =>SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationPersonReadSummary?>(_db,async ct=>
        {
            var scope=await PreparePersonReadScopeAsync(runId,personId,nodeKey,ct);
            if(scope is null) return null;
            IncidentReadTables? incidents=null;
            try
            {
                await PreparePersonOutcomeGroupsAsync(scope.Contexts,scope.Run.Id,ct,selectedItemsTable:scope.Tables.Items);
                await PreparePersonMetricRowsAsync(scope.Contexts,ct);
                var metrics=(await ReadPersonMetricsAsync(scope.Contexts,[scope.Person.PersonId],ct))
                    .GetValueOrDefault(scope.Person.PersonId)??EmptyPersonMetrics;
                incidents=await PrepareIncidentReadIndexAsync(scope.Run.Id,scope.Sources,ct,
                    restrictPerson:true,personId:scope.Person.PersonId,selectedItemsTable:scope.Tables.Items);
                int accesses,deviations,incidentCount;
                await using(var count=PersonQueryCommand($"""
                    SELECT (SELECT COUNT_BIG(*) FROM {scope.Tables.Classified} WHERE IsAccess=1),
                        (SELECT COUNT_BIG(*) FROM sataxis.AccessDeviation d JOIN {scope.Tables.Classified} i ON i.Id=d.CertificationItemId
                            WHERE i.IsFinding=1 AND d.IsDeleted=0),
                        (SELECT COUNT_BIG(*) FROM {incidents.Headers});
                    """))
                await using(var reader=await count.ExecuteReaderAsync(ct))
                {await reader.ReadAsync(ct);accesses=checked((int)reader.GetInt64(0));deviations=checked((int)reader.GetInt64(1));incidentCount=checked((int)reader.GetInt64(2));}
                return new(runId,scope.NodeKey,new(scope.Person,metrics,scope.Contexts.Historical),
                    scope.Branch?.TechnicalPlatformName??"",scope.Branch?.ApplicationName??"",accesses,deviations,incidentCount,
                    _maxCertificationAnnotationFileBytes);
            }
            finally
            {
                if(incidents is not null) await DropIncidentReadIndexAsync(incidents);
                await DropPersonReadScopeAsync(scope);
            }
        },cancellationToken,_db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel??IsolationLevel.Snapshot);
}
