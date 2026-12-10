using System.Data.Common;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public Task<CertificationRunIncidentGroupPage?> GetRunIncidentGroupsAsync(Guid runId,int page=1,int pageSize=20,
        CancellationToken cancellationToken=default,string sortBy="",string sortDir="asc")
        => WithRunIncidentRowsAsync(runId,async (rows,internalRunId,ct)=>
        {
            var groups=$"[#IncidentGroups_{Guid.NewGuid():N}]";
            try
            {
                // Crear fuera del lote parametrizado: SELECT INTO dentro de sp_executesql
                // retira su temporal al terminar ese ámbito y el siguiente comando no la ve.
                await using(var schema=PersonQueryCommand($"""
                    CREATE TABLE {groups}(Reason nvarchar(max) NOT NULL,Title nvarchar(max) NOT NULL,
                        ConnectorId uniqueidentifier NULL,ConnectorName nvarchar(max) NOT NULL,NextStep nvarchar(max) NOT NULL,
                        DefaultConnector varbinary(max) NOT NULL,DefaultTitle varbinary(max) NOT NULL,Id nvarchar(max) NOT NULL,
                        IncidentCount int NOT NULL,AffectedPeople int NOT NULL,KnownAffectedAccesses bigint NOT NULL,HasError int NOT NULL);
                    """)) await schema.ExecuteNonQueryAsync(ct);
                // Conservar agrupación ordinal de .NET, sin igualar mayúsculas ni espacios finales.
                // La primera etiqueta procede de la primera Persona del orden histórico de evaluación.
                await using(var create=PersonQueryCommand($"""
                    WITH people AS(
                        SELECT PersonId,MIN(CONVERT(bigint,SequenceNumber)) FirstSequence
                        FROM sataxis.CertificationItem WHERE CertificationCampaignRunId=@run AND IsDeleted=0 GROUP BY PersonId
                    ), shaped AS(
                        SELECT r.Id,r.SubjectPerson,r.Affected,r.DefaultConnector,r.DefaultTitle,p.FirstSequence,
                            r.CauseConnectorOrder,r.CauseAccountOrder,r.CauseIdOrder,
                            j.Reason,j.Title,j.ConnectorId,j.ConnectorName,j.Severity,j.NextStep,
                            CONVERT(varbinary(max),j.Reason) ReasonKey,
                            CONVERT(varbinary(max),CASE WHEN j.ConnectorId IS NULL THEN N'0:'+j.ConnectorName
                                ELSE N'1:'+CONVERT(nvarchar(36),j.ConnectorId) END) ConnectorKey
                        FROM {rows} r CROSS APPLY OPENJSON(r.Body) WITH(
                            Reason nvarchar(max) '$.Incident.ReasonCode',Title nvarchar(max) '$.Incident.Title',
                            ConnectorId uniqueidentifier '$.Incident.ConnectorId',ConnectorName nvarchar(max) '$.Incident.ConnectorName',
                            Severity nvarchar(20) '$.Incident.Severity',NextStep nvarchar(max) '$.NextStep') j
                        JOIN people p ON p.PersonId=r.SubjectPerson OR p.PersonId IS NULL AND r.SubjectPerson IS NULL
                    ), ranked AS(
                        SELECT *,ROW_NUMBER() OVER(PARTITION BY ReasonKey,ConnectorKey
                            ORDER BY FirstSequence,CauseConnectorOrder,CauseAccountOrder,CauseIdOrder) FirstRow
                        FROM shaped
                    ), counts AS(
                        SELECT ReasonKey,ConnectorKey,CONVERT(int,COUNT_BIG(*)) IncidentCount,
                            COUNT(DISTINCT SubjectPerson) AffectedPeople,SUM(CONVERT(bigint,Affected)) KnownAffectedAccesses,
                            MAX(CASE WHEN Severity=N'Error' THEN 1 ELSE 0 END) HasError
                        FROM shaped GROUP BY ReasonKey,ConnectorKey
                    )
                    INSERT INTO {groups}(Reason,Title,ConnectorId,ConnectorName,NextStep,DefaultConnector,DefaultTitle,
                        Id,IncidentCount,AffectedPeople,KnownAffectedAccesses,HasError)
                    SELECT firstRow.Reason,firstRow.Title,firstRow.ConnectorId,firstRow.ConnectorName,firstRow.NextStep,
                        firstRow.DefaultConnector,firstRow.DefaultTitle,
                        CASE WHEN firstRow.ConnectorId IS NULL THEN firstRow.ConnectorName
                            ELSE LOWER(REPLACE(CONVERT(nvarchar(36),firstRow.ConnectorId),N'-',N'')) END+N':'+firstRow.Reason Id,
                        counts.IncidentCount,counts.AffectedPeople,counts.KnownAffectedAccesses,counts.HasError
                    FROM ranked firstRow JOIN counts
                        ON counts.ReasonKey=firstRow.ReasonKey AND counts.ConnectorKey=firstRow.ConnectorKey WHERE FirstRow=1;
                    """,("@run",internalRunId))) await create.ExecuteNonQueryAsync(ct);
                int total,incidentCount;
                await using(var count=PersonQueryCommand($"SELECT COUNT_BIG(*),COALESCE(SUM(CONVERT(bigint,IncidentCount)),0) FROM {groups};"))
                await using(var reader=await count.ExecuteReaderAsync(ct))
                { await reader.ReadAsync(ct);total=checked((int)reader.GetInt64(0));incidentCount=checked((int)reader.GetInt64(1)); }
                var size=Math.Clamp(pageSize,1,100);
                var current=Math.Clamp(page,1,Math.Max(1,(int)Math.Ceiling(total/(double)size)));
                var field=sortBy switch { "title"=>"DefaultTitle","incidentCount"=>"IncidentCount",
                    "nextStep"=>"NextStep COLLATE Latin1_General_100_CI_AI",_=>"" };
                var direction=sortDir?.Equals("desc",StringComparison.OrdinalIgnoreCase)==true?"DESC":"ASC";
                var order=field.Length==0?"DefaultConnector,DefaultTitle,Id COLLATE Latin1_General_100_BIN2"
                    :$"{field} {direction},Id COLLATE Latin1_General_100_BIN2";
                var items=new List<CertificationRunIncidentGroup>(size);
                using var budget=ReportReadBudget.Begin();
                await using(var command=PersonQueryCommand($"""
                    SELECT Id,Reason,Title,ConnectorId,ConnectorName,HasError,IncidentCount,AffectedPeople,KnownAffectedAccesses,NextStep
                    FROM {groups} ORDER BY {order}
                    OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;
                    """,("@offset",(long)(current-1)*size),("@size",size)))
                await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
                    while(await reader.ReadAsync(ct)) items.Add(new(reader.GetString(0),reader.GetString(1),reader.GetString(2),
                        reader.IsDBNull(3)?null:reader.GetGuid(3),reader.GetString(4),reader.GetInt32(5)==1?"Error":"Desvío",
                        reader.GetInt32(6),reader.GetInt32(7),checked((int)reader.GetInt64(8)),reader.GetString(9)));
                // El resumen visual necesita totales por Conector, no todas las causas en memoria.
                var connectorCounts=new Dictionary<Guid,int>();
                await using(var command=PersonQueryCommand($"""
                    SELECT ConnectorId,CONVERT(int,SUM(CONVERT(bigint,IncidentCount)))
                    FROM {groups} WHERE ConnectorId IS NOT NULL GROUP BY ConnectorId;
                    """))
                await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
                    while(await reader.ReadAsync(ct)) connectorCounts.Add(reader.GetGuid(0),reader.GetInt32(1));
                return new CertificationRunIncidentGroupPage(runId,current,size,total,incidentCount,items,connectorCounts);
            }
            finally
            {
                try { await using var drop=PersonQueryCommand("DROP TABLE IF EXISTS "+groups);drop.CommandTimeout=5;
                    await drop.ExecuteNonQueryAsync(CancellationToken.None); }
                catch(Exception error) when(error is DbException or InvalidOperationException) { }
            }
        },cancellationToken);
}
