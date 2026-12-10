using System.Data;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task WriteHierarchyFactsAsync(HierarchyReadTables t, long runId,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> scope, CancellationToken ct, string search = "")
    {
        using var branches = new DataTable();
        branches.Columns.Add("Ordinal", typeof(long));
        foreach (var name in new[] { "AppKey", "PlatformKey", "Body" }) branches.Columns.Add(name, typeof(string));
        branches.Columns.Add("AppOrder", typeof(byte[])); branches.Columns.Add("PlatformOrder", typeof(byte[]));
        branches.Columns.Add("Seed", typeof(bool));
        long seeded = 0;
        var windowBranches = new HashSet<string>(StringComparer.Ordinal);
        void Branch(CertificationHierarchyBranch branch, long ordinal, bool seed)
        {
            if (!windowBranches.Add(branch.ApplicationKey)) return;
            branches.Rows.Add(ordinal, branch.ApplicationKey, branch.PlatformKey, JsonSerializer.Serialize(branch),
                HierarchyOrder(branch.ApplicationName), HierarchyOrder(branch.TechnicalPlatformName), seed);
        }
        foreach (var branch in CertificationHierarchyProjection.DescribeBranches(scope)) Branch(branch, ++seeded, true);
        await WritePersonQueryBatchAsync(t.Candidates, branches, ct);
        await using (var keys = PersonQueryCommand($"""
            INSERT INTO {t.ItemKeys}(Id,Ordinal)
            SELECT Id,ROW_NUMBER() OVER(ORDER BY SequenceNumber,Id) FROM sataxis.CertificationItem
            WHERE CertificationCampaignRunId=@run AND IsDeleted=0;
            """, ("@run", runId))) await keys.ExecuteNonQueryAsync(ct);
        using var facts = new DataTable();
        facts.Columns.Add("Ordinal", typeof(long)); facts.Columns.Add("ItemId", typeof(long));
        facts.Columns.Add("AppKey", typeof(string)); facts.Columns.Add("PersonId", typeof(long));
        facts.Columns.Add("PlatformId", typeof(long)); facts.Columns.Add("ApplicationId", typeof(long));
        facts.Columns.Add("TargetApplicationId", typeof(long)); facts.Columns.Add("Connector", typeof(Guid));
        facts.Columns.Add("ExpectedError", typeof(bool)); facts.Columns.Add("Mode", typeof(int));
        facts.Columns.Add("StateRank", typeof(int)); facts.Columns.Add("AccessKey", typeof(byte[]));
        facts.Columns.Add("Outcome", typeof(string)); facts.Columns.Add("IsAccess", typeof(bool));
        facts.Columns.Add("Account", typeof(string)); facts.Columns.Add("AccountOrder", typeof(byte[]));
        facts.Columns.Add("AccountMatches", typeof(bool));
        var platformNames = scope.Where(value => value.TechnicalPlatformId.HasValue).GroupBy(value => value.TechnicalPlatformId!.Value)
            .ToDictionary(group => group.Key, group => group.Select(value => value.TechnicalPlatformName).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "");
        var appNames = scope.GroupBy(value => value.BusinessApplicationId)
            .ToDictionary(group => group.Key, group => group.Select(value => value.ApplicationName).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "");
        long cursor = 0, scopedIndex = 0; var size = 1024;
        while (true)
        {
            var rows = new List<(long Id, long Ordinal, CertificationEvaluation Evaluation)>(size);
            using var budget = ReportReadBudget.Begin();
            try
            {
                // El árbol no necesita evidencia adjunta, capacidades, orígenes ni remediaciones.
                // Las claves se ordenan una vez; cada ventana busca sólo sus PK.
                await using (var command = PersonQueryCommand($"""
                    SELECT TOP(@size) k.Id,k.Ordinal,i.PersonId,i.AccountId,i.TechnicalPlatformId,i.BusinessApplicationId,
                        i.TechnicalRoleId,i.TechnicalPermissionId,i.AccessKind,i.CanonicalAccessKey,i.AccessCode,
                        i.AccessDisplayName,i.AccessComparisonResult,i.IsExpectedAccess,i.IsObservedAccess,
                        i.AccessEvaluationEvidenceJson,a.Username,p.Name,b.Name
                    FROM {t.ItemKeys} k INNER LOOP JOIN sataxis.CertificationItem i WITH(FORCESEEK) ON i.Id=k.Id
                    LEFT JOIN sataxis.Account a ON a.Id=i.AccountId AND a.IsDeleted=0
                    LEFT JOIN sataxis.TechnicalPlatform p ON p.Id=i.TechnicalPlatformId AND p.IsDeleted=0
                    LEFT JOIN sataxis.BusinessApplication b ON b.Id=i.BusinessApplicationId AND b.IsDeleted=0
                    WHERE k.Ordinal>@cursor ORDER BY k.Ordinal OPTION(RECOMPILE);
                    """, ("@size", size), ("@cursor", cursor)))
                await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
                    while (await reader.ReadAsync(ct))
                    {
                        long? Id(int index) => reader.IsDBNull(index) ? null : reader.GetInt64(index);
                        string Text(int index) => reader.IsDBNull(index) ? "" : reader.GetString(index);
                        var item = new CertificationItem { PersonId = Id(2), AccountId = Id(3), TechnicalPlatformId = Id(4),
                            BusinessApplicationId = Id(5), TechnicalRoleId = Id(6), TechnicalPermissionId = Id(7),
                            AccessKind = Text(8), CanonicalAccessKey = Text(9), AccessCode = Text(10), AccessDisplayName = Text(11),
                            AccessComparisonResult = Text(12), IsExpectedAccess = reader.GetBoolean(13), IsObservedAccess = reader.GetBoolean(14),
                            AccessEvaluationEvidenceJson = Text(15) };
                        var discovery = CertificationDiscoveryPlatformResolver.Resolve(item, scope);
                        var evaluation = CertificationEvaluationProjector.Project(item) with
                        {
                            AccountName = reader.IsDBNull(16) ? item.AccessKind == CertificationAccessKinds.PlatformAccount ? item.AccessDisplayName : "" : Text(16),
                            TechnicalPlatformId = discovery?.TechnicalPlatformId ?? item.TechnicalPlatformId,
                            TechnicalPlatformName = discovery?.TechnicalPlatformName ?? CertificationRunItemViewProjector.HistoricalTechnicalPlatformName(
                                item, reader.IsDBNull(17) ? null : new TechnicalPlatform { Name = Text(17) }, platformNames),
                            ApplicationName = CertificationRunItemViewProjector.HistoricalApplicationName(
                                item, reader.IsDBNull(18) ? null : new BusinessApplication { Name = Text(18) }, appNames)
                        };
                        rows.Add((reader.GetInt64(0), reader.GetInt64(1), evaluation));
                    }
            }
            catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
            { size = Math.Max(1, size / 2); continue; }
            if (rows.Count == 0) break;
            facts.Clear(); branches.Clear(); windowBranches.Clear(); long characters = 0, nextScopedIndex = scopedIndex;
            foreach (var row in rows)
            {
                var evaluation = row.Evaluation;
                var targets = CertificationHierarchyProjection.EvaluationTargets(evaluation, scope);
                if (targets.Count == 0) continue;
                foreach (var target in targets)
                {
                    var branch = target.Branch;
                    Branch(branch, seeded + row.Ordinal, false);
                    var applicationIdentity = branch.ApplicationPath[(branch.PlatformPath.Length + 1)..];
                    var access = CertificationHierarchyProjection.AccessContribution(evaluation,
                        $"{evaluation.PersonId}|{applicationIdentity}|{nextScopedIndex}");
                    var connector = target.SharedDiscovery
                        ? Guid.ParseExact(evaluation.AccessCode["DISCOVERY_".Length..], "N") : evaluation.RecipientResolution?.ConnectorId;
                    var account = evaluation.AccountName.Trim();
                    facts.Rows.Add(row.Ordinal, row.Id, branch.ApplicationKey, (object?)evaluation.PersonId ?? DBNull.Value,
                        (object?)evaluation.TechnicalPlatformId ?? DBNull.Value, (object?)evaluation.BusinessApplicationId ?? DBNull.Value,
                        (object?)branch.BusinessApplicationId ?? DBNull.Value, (object?)connector ?? DBNull.Value,
                        evaluation.Expected && evaluation.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable
                            && evaluation.BusinessApplicationId.HasValue && connector.HasValue && connector != Guid.Empty,
                        target.SharedDiscovery ? 1 : 0, CertificationHierarchyProjection.EvaluationStateRank(evaluation),
                        CertificationSummaryOrdering.OrdinalIgnoreCaseKey(access.Key), access.Outcome,
                        CertificationPersonIncidentProjector.IsAccess(evaluation.AccessKind), account, HierarchyOrder(account),
                        search.Length > 0 && HierarchyContains(account,search));
                    characters += access.Key.Length + account.Length + branch.ApplicationPath.Length + branch.ApplicationName.Length + branch.TechnicalPlatformName.Length;
                    if (characters > 4_194_304) break;
                }
                if (characters > 4_194_304) break;
                nextScopedIndex++;
            }
            if (characters > 4_194_304)
            {
                if (size == 1) throw ReportReadBudget.Capacity();
                size = Math.Max(1, size / 2); continue;
            }
            await WritePersonQueryBatchAsync(t.Candidates, branches, ct);
            await WritePersonQueryBatchAsync(t.Facts, facts, ct);
            scopedIndex = nextScopedIndex; cursor = rows[^1].Ordinal;
        }
    }

    private async Task ConsolidateHierarchyFactsAsync(HierarchyReadTables t, PersonQueryTables contexts, CancellationToken ct)
    {
        await using var command = PersonQueryCommand($"""
            DELETE discovery FROM {t.Facts} discovery WHERE discovery.Mode=1 AND EXISTS(
                SELECT 1 FROM {t.Facts} access WHERE access.ExpectedError=1
                AND (access.PersonId=discovery.PersonId OR access.PersonId IS NULL AND discovery.PersonId IS NULL)
                AND (access.PlatformId=discovery.PlatformId OR access.PlatformId IS NULL AND discovery.PlatformId IS NULL)
                AND access.ApplicationId=discovery.TargetApplicationId AND access.Connector=discovery.Connector);
            WITH candidates AS(
                SELECT *,ROW_NUMBER() OVER(PARTITION BY AppKey ORDER BY Ordinal) firstApp
                FROM {t.Candidates} c WHERE c.Seed=1 OR EXISTS(SELECT 1 FROM {t.Facts} f WHERE f.AppKey=c.AppKey)
            ), platforms AS(
                SELECT *,ROW_NUMBER() OVER(PARTITION BY PlatformKey ORDER BY Ordinal) firstPlatform FROM candidates
            )
            INSERT INTO {t.Branches}(AppKey,PlatformKey,Ordinal,PlatformOrdinal,Body,PlatformBody,AppOrder,PlatformOrder)
            SELECT a.AppKey,a.PlatformKey,a.Ordinal,p.Ordinal,a.Body,p.Body,a.AppOrder,p.PlatformOrder
            FROM candidates a JOIN platforms p ON p.PlatformKey=a.PlatformKey AND p.firstPlatform=1 WHERE a.firstApp=1;
            INSERT INTO {t.States}(AppKey,PersonId,StateRank,FirstOrdinal)
            SELECT f.AppKey,f.PersonId,MAX(f.StateRank),MIN(f.Ordinal) FROM {t.Facts} f
            WHERE EXISTS(SELECT 1 FROM {contexts.Keys} p WHERE p.PersonId=f.PersonId) GROUP BY f.AppKey,f.PersonId;
            """);
        await command.ExecuteNonQueryAsync(ct);
    }
}
