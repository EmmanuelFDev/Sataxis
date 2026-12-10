using System.Data.Common;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private sealed record IncidentReadTables(string Facts, string Keys, string Expected, string Discovery,
        string Links, string Headers, string Applications, string Deviations)
    {
        internal IEnumerable<string> All => [Deviations, Applications, Headers, Links, Discovery, Expected, Facts, Keys];
        internal static IncidentReadTables Create()
        {
            var id = Guid.NewGuid().ToString("N");
            return new($"[#IncidentFacts_{id}]", $"[#IncidentKeys_{id}]", $"[#IncidentExpected_{id}]",
                $"[#IncidentDiscovery_{id}]", $"[#IncidentLinks_{id}]", $"[#IncidentHeaders_{id}]", $"[#IncidentApps_{id}]", $"[#IncidentDeviations_{id}]");
        }
    }

    private async Task<IncidentReadTables> PrepareIncidentReadIndexAsync(long runId,
        IReadOnlyList<CertificationEvidenceSourceResult> sources, CancellationToken ct,
        bool restrictPerson=false,long? personId=null,string? selectedItemsTable=null)
    {
        var tables = IncidentReadTables.Create();
        try
        {
            await using (var create = PersonQueryCommand($"""
                CREATE TABLE {tables.Facts}(Ordinal bigint NOT NULL PRIMARY KEY,RunId bigint NOT NULL,PersonId bigint NULL,
                    AccountId bigint NULL,Expected bit NOT NULL,RecipientConnector uniqueidentifier NULL,
                    CoverageConnector uniqueidentifier NULL,ExpectedRule uniqueidentifier NULL,DiscoveryRule uniqueidentifier NULL,
                    ExternalAbsent bit NOT NULL,DiscoveryError bit NOT NULL,Body nvarchar(max) NOT NULL,
                    INDEX IX_Expected NONCLUSTERED(RunId,PersonId,RecipientConnector,Expected) INCLUDE(AccountId,ExternalAbsent),
                    INDEX IX_Discovery NONCLUSTERED(RunId,PersonId,CoverageConnector,DiscoveryError));
                CREATE TABLE {tables.Keys}(Id bigint NOT NULL PRIMARY KEY,Ordinal bigint NOT NULL,
                    INDEX IX_Ordinal NONCLUSTERED(Ordinal));
                CREATE TABLE {tables.Expected}(RunId bigint NOT NULL,PersonId bigint NULL,Connector uniqueidentifier NOT NULL,
                    RootId bigint NOT NULL,UNIQUE(RunId,PersonId,Connector));
                CREATE TABLE {tables.Discovery}(RunId bigint NOT NULL,PersonId bigint NULL,Connector uniqueidentifier NOT NULL,
                    RootId bigint NOT NULL,UNIQUE(RunId,PersonId,Connector));
                CREATE TABLE {tables.Links}(RunId bigint NOT NULL,IncidentId varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
                    Ordinal bigint NOT NULL,RootOrdinal bigint NOT NULL,IsAccess bit NOT NULL,
                    INDEX IX_Incident NONCLUSTERED(IncidentId,Ordinal) INCLUDE(RootOrdinal,IsAccess));
                CREATE TABLE {tables.Headers}(IncidentId varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,
                    RootOrdinal bigint NOT NULL,RootItemId bigint NOT NULL,PersonId bigint NULL,
                    RelatedItemCount int NOT NULL,AffectedAccessCount int NOT NULL,RelatedDeviationCount int NOT NULL DEFAULT 0);
                CREATE TABLE {tables.Applications}(IncidentId varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
                    ApplicationId bigint NOT NULL,FirstOrdinal bigint NOT NULL,PRIMARY KEY(IncidentId,ApplicationId));
                CREATE TABLE {tables.Deviations}(IncidentId varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
                    DeviationId uniqueidentifier NOT NULL,PRIMARY KEY(IncidentId,DeviationId));
                """)) await create.ExecuteNonQueryAsync(ct);
            await WriteIncidentFactsAsync(tables.Facts, tables.Keys, [runId], ct, fullContext: true, evidenceSources: sources,
                restrictPerson: restrictPerson, personId: personId,selectedItemsTable:selectedItemsTable);
            await using (var roots = PersonQueryCommand($"""
                INSERT INTO {tables.Expected}(RunId,PersonId,Connector,RootId)
                SELECT candidates.RunId,candidates.PersonId,candidates.Connector,firstRoot.Ordinal
                FROM(SELECT RunId,PersonId,RecipientConnector Connector FROM {tables.Facts}
                    WHERE Expected=1 AND RecipientConnector IS NOT NULL GROUP BY RunId,PersonId,RecipientConnector
                    HAVING MIN(CONVERT(int,ExternalAbsent))=1) candidates
                CROSS APPLY(SELECT TOP(1) f.Ordinal FROM {tables.Facts} f
                    WHERE f.RunId=candidates.RunId AND (f.PersonId=candidates.PersonId OR f.PersonId IS NULL AND candidates.PersonId IS NULL)
                        AND f.Expected=1 AND f.RecipientConnector=candidates.Connector ORDER BY f.AccountId,f.Ordinal) firstRoot;
                INSERT INTO {tables.Discovery}(RunId,PersonId,Connector,RootId)
                SELECT RunId,PersonId,CoverageConnector,MIN(Ordinal) FROM {tables.Facts}
                WHERE DiscoveryError=1 AND CoverageConnector IS NOT NULL GROUP BY RunId,PersonId,CoverageConnector;
                """)) await roots.ExecuteNonQueryAsync(ct);
            await WriteIncidentHashesAsync(tables.Facts, tables.Expected, tables.Discovery, tables.Links, ct, includeLinks: true);
            await using (var headers = PersonQueryCommand($"""
                WITH candidates AS(
                    SELECT h.IncidentId,h.RootOrdinal,
                        ROW_NUMBER() OVER(PARTITION BY h.IncidentId ORDER BY f.Expected DESC,
                            canonical.[value] COLLATE Latin1_General_100_BIN2,DATALENGTH(canonical.[value]),f.Ordinal) firstRow
                    FROM {tables.Links} h JOIN {tables.Facts} f ON f.Ordinal=h.Ordinal
                    CROSS APPLY(SELECT TOP(1) j.[value] FROM OPENJSON(f.Body) j WHERE j.[key] COLLATE Latin1_General_100_BIN2=N'Key') canonical
                ), itemCounts AS(
                    SELECT IncidentId,CONVERT(int,COUNT_BIG(*)) RelatedItemCount FROM {tables.Links} GROUP BY IncidentId
                ), accessKeys AS(
                    SELECT DISTINCT h.IncidentId,CONVERT(varbinary(max),canonical.[value]) CanonicalKey
                    FROM {tables.Links} h JOIN {tables.Facts} f ON f.Ordinal=h.Ordinal
                    CROSS APPLY(SELECT TOP(1) j.[value] FROM OPENJSON(f.Body) j WHERE j.[key] COLLATE Latin1_General_100_BIN2=N'Key') canonical
                    WHERE h.IsAccess=1
                ), accessCounts AS(
                    SELECT IncidentId,CONVERT(int,COUNT_BIG(*)) AffectedAccessCount FROM accessKeys GROUP BY IncidentId
                )
                INSERT INTO {tables.Headers}(IncidentId,RootOrdinal,RootItemId,PersonId,RelatedItemCount,AffectedAccessCount)
                SELECT firstRow.IncidentId,firstRow.RootOrdinal,k.Id,f.PersonId,items.RelatedItemCount,COALESCE(accesses.AffectedAccessCount,0)
                FROM candidates firstRow JOIN {tables.Facts} f ON f.Ordinal=firstRow.RootOrdinal
                JOIN {tables.Keys} k ON k.Ordinal=firstRow.RootOrdinal
                JOIN itemCounts items ON items.IncidentId=firstRow.IncidentId
                LEFT JOIN accessCounts accesses ON accesses.IncidentId=firstRow.IncidentId WHERE firstRow.firstRow=1;
                INSERT INTO {tables.Applications}(IncidentId,ApplicationId,FirstOrdinal)
                SELECT h.IncidentId,CONVERT(bigint,application.[value]),MIN(h.Ordinal) FROM {tables.Links} h
                JOIN {tables.Facts} f ON f.Ordinal=h.Ordinal
                CROSS APPLY(SELECT TOP(1) j.[value],j.[type] FROM OPENJSON(f.Body) j
                    WHERE j.[key] COLLATE Latin1_General_100_BIN2=N'ApplicationId') application
                WHERE application.[type]<>0 GROUP BY h.IncidentId,CONVERT(bigint,application.[value]);
                INSERT INTO {tables.Deviations}(IncidentId,DeviationId)
                SELECT h.IncidentId,d.PublicId FROM {tables.Links} h JOIN {tables.Keys} k ON k.Ordinal=h.Ordinal
                JOIN sataxis.AccessDeviation d ON d.CertificationItemId=k.Id AND d.IsDeleted=0
                UNION
                SELECT h.IncidentId,CONVERT(uniqueidentifier,related.[value]) FROM {tables.Links} h
                JOIN {tables.Facts} f ON f.Ordinal=h.Ordinal
                CROSS APPLY(SELECT TOP(1) j.[value],j.[type] FROM OPENJSON(f.Body) j
                    WHERE j.[key] COLLATE Latin1_General_100_BIN2=N'Recipient') recipient
                CROSS APPLY(SELECT TOP(1) j.[value],j.[type] FROM OPENJSON(CASE WHEN recipient.[type]=5 THEN recipient.[value] ELSE NCHAR(123)+NCHAR(125) END) j
                    WHERE UPPER(j.[key]) COLLATE Latin1_General_100_BIN2=N'RELATEDDEVIATIONID') related
                WHERE related.[type]<>0;
                UPDATE h SET RelatedDeviationCount=counts.Amount FROM {tables.Headers} h
                JOIN(SELECT IncidentId,CONVERT(int,COUNT_BIG(*)) Amount FROM {tables.Deviations} GROUP BY IncidentId) counts
                    ON counts.IncidentId=h.IncidentId;
                """)) await headers.ExecuteNonQueryAsync(ct);
            return tables;
        }
        catch
        {
            await DropIncidentReadIndexAsync(tables);
            throw;
        }
    }

    private async Task DropIncidentReadIndexAsync(IncidentReadTables tables)
    {
        foreach (var table in tables.All)
            try
            {
                await using var command = PersonQueryCommand("DROP TABLE IF EXISTS " + table);
                command.CommandTimeout = 5;
                await command.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch (Exception error) when (error is DbException or InvalidOperationException)
            { /* Conservar el error original; el cierre o rollback elimina las temporales. */ }
    }
}
