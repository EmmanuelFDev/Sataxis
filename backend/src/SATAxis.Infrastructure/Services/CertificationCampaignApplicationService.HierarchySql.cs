using System.Data;
using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private sealed record HierarchyReadTables(string Candidates, string Branches, string ItemKeys, string Facts,
        string States, string Placements, string Nodes, string Page, string Members, string Outcomes)
    {
        internal IEnumerable<string> All => [Outcomes, Members, Page, Nodes, Placements, States, Facts, ItemKeys, Branches, Candidates];
        internal static HierarchyReadTables Create()
        {
            var id = Guid.NewGuid().ToString("N");
            return new($"[#HierarchyCandidates_{id}]", $"[#HierarchyBranches_{id}]", $"[#HierarchyItems_{id}]",
                $"[#HierarchyFacts_{id}]", $"[#HierarchyStates_{id}]", $"[#HierarchyPlacements_{id}]",
                $"[#HierarchyNodes_{id}]", $"[#HierarchyPage_{id}]", $"[#HierarchyMembers_{id}]", $"[#HierarchyOutcomes_{id}]");
        }
    }

    private Task<CertificationHierarchyNodePage?> GetHierarchySqlAsync(Guid runId, CertificationHierarchyQuery query, CancellationToken ct)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationHierarchyNodePage?>(_db, async token =>
        {
            var header = await FindReadRunHeaderAsync(runId, token);
            if (header is null) return null;
            var contexts = await PrepareRunContextLookupAsync(header, token);
            var tables = HierarchyReadTables.Create();
            try
            {
                await CreateHierarchyTablesAsync(tables, token);
                var scope = await ReadRunTechnicalApplicationsAsync(header.Id, token);
                await WriteHierarchyFactsAsync(tables, header.Id, scope, token);
                await ConsolidateHierarchyFactsAsync(tables, contexts, token);
                return await ReadHierarchyNodePageAsync(tables, contexts, runId, query, token);
            }
            finally
            {
                await DropHierarchyTablesAsync(tables);
                await DropPersonQueryTablesAsync(contexts);
            }
        }, ct, _db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel ?? IsolationLevel.Snapshot);

    private async Task CreateHierarchyTablesAsync(HierarchyReadTables t, CancellationToken ct)
    {
        await using var command = PersonQueryCommand($"""
            CREATE TABLE {t.Candidates}(Ordinal bigint NOT NULL,AppKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
                PlatformKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,Body nvarchar(max) NOT NULL,
                AppOrder varbinary(max) NOT NULL,PlatformOrder varbinary(max) NOT NULL,Seed bit NOT NULL);
            CREATE TABLE {t.Branches}(AppKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,
                PlatformKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,Ordinal bigint NOT NULL,PlatformOrdinal bigint NOT NULL,
                Body nvarchar(max) NOT NULL,PlatformBody nvarchar(max) NOT NULL,AppOrder varbinary(max) NOT NULL,PlatformOrder varbinary(max) NOT NULL);
            CREATE TABLE {t.ItemKeys}(Id bigint NOT NULL PRIMARY KEY,Ordinal bigint NOT NULL,
                INDEX IX_Ordinal NONCLUSTERED(Ordinal));
            CREATE TABLE {t.Facts}(Ordinal bigint NOT NULL,ItemId bigint NOT NULL,
                AppKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,PersonId bigint NULL,
                PlatformId bigint NULL,ApplicationId bigint NULL,TargetApplicationId bigint NULL,Connector uniqueidentifier NULL,
                ExpectedError bit NOT NULL,Mode int NOT NULL,StateRank int NOT NULL,
                AccessKey varbinary(max) NOT NULL,Outcome varchar(16) NOT NULL,IsAccess bit NOT NULL,
                Account nvarchar(max) NOT NULL,AccountOrder varbinary(max) NOT NULL,AccountMatches bit NOT NULL,
                INDEX IX_AppPerson NONCLUSTERED(AppKey,PersonId,Ordinal),
                INDEX IX_Error NONCLUSTERED(PersonId,PlatformId,ApplicationId,Connector,ExpectedError));
            CREATE TABLE {t.States}(AppKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
                PersonId bigint NOT NULL,StateRank int NOT NULL,FirstOrdinal bigint NOT NULL,PRIMARY KEY(AppKey,PersonId));
            CREATE TABLE {t.Placements}(Ordinal bigint NOT NULL,PersonId bigint NOT NULL,
                PersonPublicId uniqueidentifier NOT NULL,PersonMatches bit NOT NULL,
                PathKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
                ParentPathKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
                Path nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,ParentPath nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,
                Type varchar(32) NOT NULL,Code nvarchar(max) NOT NULL,Name nvarchar(max) NOT NULL,
                Additional bit NOT NULL,HasChildren bit NOT NULL,NameOrder varbinary(max) NOT NULL,
                INDEX IX_Person NONCLUSTERED(PersonId,Ordinal),INDEX IX_Path NONCLUSTERED(PathKey,Ordinal));
            CREATE TABLE {t.Nodes}(NodeKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,
                ParentKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
                AppKey varchar(64) COLLATE Latin1_General_100_BIN2 NULL,PlatformKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
                Suffix nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL,Type varchar(32) NOT NULL,
                Code nvarchar(max) NOT NULL,Name nvarchar(max) NOT NULL,Additional bit NOT NULL,HasChildren bit NOT NULL,
                PersonId bigint NULL,NameOrder varbinary(max) NOT NULL,Ordinal bigint NOT NULL);
            SELECT TOP(0) * INTO {t.Page} FROM {t.Nodes};
            CREATE TABLE {t.Members}(NodeKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,
                PersonId bigint NOT NULL,StateRank int NOT NULL,PRIMARY KEY(NodeKey,PersonId));
            CREATE TABLE {t.Outcomes}(NodeKey varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL,Outcome varchar(16) NOT NULL);
            """);
        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task DropHierarchyTablesAsync(HierarchyReadTables tables)
    {
        foreach (var table in tables.All)
            try
            {
                await using var command = PersonQueryCommand("DROP TABLE IF EXISTS " + table);
                command.CommandTimeout = 5;
                await command.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch (Exception error) when (error is DbException or InvalidOperationException)
            { /* Conservar el error original; el cierre de la conexión retira las temporales. */ }
    }

    private static string HierarchyState(int rank) => rank switch
    {
        3 => CertificationHierarchyPersonStates.CoverageIncomplete,
        2 => CertificationHierarchyPersonStates.Deviation,
        1 => CertificationHierarchyPersonStates.Ok,
        _ => CertificationHierarchyPersonStates.NoApplicableAccess
    };

    private static readonly System.Globalization.CompareInfo HierarchySpanish = System.Globalization.CultureInfo.GetCultureInfo("es-AR").CompareInfo;
    private static byte[] HierarchyOrder(string value) => HierarchySpanish.GetSortKey(value, System.Globalization.CompareOptions.IgnoreCase).KeyData;
    private static bool HierarchyContains(string value, string search) => !string.IsNullOrWhiteSpace(value)
        && HierarchySpanish.IndexOf(value,search,System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace)>=0;
}
