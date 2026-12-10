using System.Data;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task PrepareCoverageOutcomeGroupsAsync(CoverageQueryTables tables, long runId,
        string dimension, CancellationToken ct)
    {
        var key = dimension == "platform"
            ? "CASE WHEN COALESCE(d.PlatformId,i.TechnicalPlatformId) IS NULL THEN 'platform:unidentified' ELSE 'platform:'+CONVERT(varchar(24),COALESCE(d.PlatformId,i.TechnicalPlatformId)) END"
            : "COALESCE(p.UnitId,'organization:unassigned')";
        var person = dimension == "platform" ? "i.PersonId" : "CONVERT(bigint,NULL)";
        await using var command = PersonQueryCommand($"""
            WITH raw AS(
                SELECT {key} COLLATE Latin1_General_100_BIN2 GroupId,{person} PersonId,
                    CONVERT(bit,CASE WHEN p.PersonId IS NULL THEN 0 ELSE 1 END) InPopulation,
                    i.AccessComparisonResult COLLATE Latin1_General_100_BIN2 ComparisonResult,
                    i.AccessKind COLLATE Latin1_General_100_BIN2 AccessKind,
                    reason.[value] COLLATE Latin1_General_100_BIN2 Reason,COALESCE(reason.[type],0) ReasonType
                FROM sataxis.CertificationItem i LEFT JOIN {tables.Discovery} d ON d.ItemId=i.Id
                LEFT JOIN {tables.Population} p ON p.PersonId=i.PersonId
                OUTER APPLY(SELECT TOP(1) j.[value],j.[type]
                    FROM OPENJSON(CASE WHEN ISJSON(i.AccessEvaluationEvidenceJson)=1 THEN i.AccessEvaluationEvidenceJson ELSE NCHAR(123)+NCHAR(125) END) j
                    WHERE UPPER(j.[key]) COLLATE Latin1_General_100_BIN2=N'EVALUATIONREASONCODE') reason
                WHERE i.CertificationCampaignRunId=@run AND i.IsDeleted=0
            ), grouped AS(
                SELECT GroupId,PersonId,InPopulation,ComparisonResult,AccessKind,Reason,ReasonType,COUNT_BIG(*) Amount FROM raw
                GROUP BY GroupId,PersonId,InPopulation,ComparisonResult,DATALENGTH(ComparisonResult),
                    AccessKind,DATALENGTH(AccessKind),Reason,DATALENGTH(Reason),ReasonType
            )
            INSERT INTO {tables.Groups}(Ordinal,GroupId,PersonId,InPopulation,ComparisonResult,AccessKind,Reason,ReasonType,Amount)
            SELECT ROW_NUMBER() OVER(ORDER BY GroupId,PersonId),GroupId,PersonId,InPopulation,
                ComparisonResult,AccessKind,Reason,ReasonType,Amount FROM grouped;
            """, ("@run", runId));
        await command.ExecuteNonQueryAsync(ct);
    }

    private sealed record CoverageHeader(string Id, string Label, int People, int Incomplete);
    private sealed record CoverageOutcome(long Ordinal, string GroupId, long? PersonId, bool InPopulation,
        string? Result, string Kind, string Reason, int ReasonType, int Amount);

    private async Task PrepareCoverageRowsAsync(CoverageQueryTables tables, string dimension, CancellationToken ct)
    {
        var headers = dimension == "platform" ? $"""
            SELECT GroupId Id,CASE WHEN LEN(LTRIM(RTRIM(Label)))=0 THEN N'Plataforma no identificada' ELSE Label END Label,
                CONVERT(int,(SELECT COUNT_BIG(*) FROM {tables.Population})) People,CONVERT(int,0) Incomplete
            FROM {tables.Platforms}
            """ : $"""
            SELECT p.UnitId Id,firstLabel.Label,CONVERT(int,COUNT_BIG(*)) People,
                SUM(CONVERT(int,p.Incomplete)) Incomplete FROM {tables.Population} p
            CROSS APPLY(SELECT TOP(1) Label FROM {tables.Population} firstLabel
                WHERE firstLabel.UnitId=p.UnitId ORDER BY Ordinal) firstLabel
            GROUP BY p.UnitId,firstLabel.Label
            UNION ALL SELECT 'organization:unassigned',N'Unidad organizativa no informada',0,0
            WHERE EXISTS(SELECT 1 FROM {tables.Groups} WHERE GroupId='organization:unassigned')
                AND NOT EXISTS(SELECT 1 FROM {tables.Population} WHERE UnitId='organization:unassigned')
            """;
        await using (var createHeaders = PersonQueryCommand($"""
            INSERT INTO {tables.Rows}(Id,Label,SearchText,Body,Matches,LabelOrder,LabelTieOrder,People,CompletelyEvaluatedPeople,
                CoverageIncompletePeople,ApplicableAccesses,EvaluatedAccesses,AccessFindings,AccountFindings)
            SELECT Id,Label,N'',N'',0,0x,0x,People,People-Incomplete,Incomplete,0,0,0,0 FROM ({headers}) h;
            """)) await createHeaders.ExecuteNonQueryAsync(ct);
        using var output = new DataTable();
        output.Columns.Add("Id", typeof(string)); output.Columns.Add("Label", typeof(string));
        output.Columns.Add("SearchText", typeof(string));
        output.Columns.Add("Body", typeof(string)); output.Columns.Add("Matches", typeof(bool));
        output.Columns.Add("LabelOrder", typeof(byte[]));
        output.Columns.Add("LabelTieOrder", typeof(byte[]));
        foreach (var field in new[] { "People", "CompletelyEvaluatedPeople", "CoverageIncompletePeople",
            "ApplicableAccesses", "EvaluatedAccesses", "AccessFindings", "AccountFindings" }) output.Columns.Add(field, typeof(int));
        // La tabla de salida de cada tanda reemplaza sus cabeceras. Nunca acumular todas las coberturas en RAM.
        string cursor = "";
        while (true)
        {
            var batch = new List<CoverageHeader>(64);
            using (var budget = ReportReadBudget.Begin())
            {
                await using var command = PersonQueryCommand($"SELECT TOP(64) Id,Label,People,CoverageIncompletePeople FROM {tables.Rows} WHERE Id>@cursor ORDER BY Id;", ("@cursor", cursor));
                await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
                while (await reader.ReadAsync(ct))
                {
                    var label = reader.GetString(1);
                    batch.Add(new(reader.GetString(0), dimension == "platform" && string.IsNullOrWhiteSpace(label)
                        ? "Plataforma no identificada" : label, reader.GetInt32(2), reader.GetInt32(3)));
                }
            }
            if (batch.Count == 0) break;
            var byId = batch.ToDictionary(row => row.Id, StringComparer.Ordinal);
            var completed = new HashSet<string>(StringComparer.Ordinal);
            string? groupId = null; long? personId = null;
            var groupMetrics = new CertificationPersonResultSemantics.Accumulator();
            var personMetrics = new CertificationPersonResultSemantics.Accumulator();
            var personInPopulation = false; var incomplete = 0; var accountFindings = 0;
            void FinishPerson()
            {
                if (dimension == "platform" && personInPopulation
                    && personMetrics.Build().Status == CertificationPersonResultStatuses.CoverageIncomplete) incomplete++;
            }
            void FinishGroup()
            {
                if (groupId is null) return;
                FinishPerson();
                AddCoverageOutput(output, byId[groupId], groupMetrics.Build(),
                    dimension == "platform" ? incomplete : byId[groupId].Incomplete, accountFindings);
                completed.Add(groupId);
            }
            long groupCursor = 0; var size = 4096;
            var ids = JsonSerializer.Serialize(batch.Select(row => row.Id));
            while (true)
            {
                var outcomes = new List<CoverageOutcome>(size);
                using var budget = ReportReadBudget.Begin();
                try
                {
                    await using var command = PersonQueryCommand($"""
                        SELECT TOP(@size) Ordinal,GroupId,PersonId,InPopulation,ComparisonResult,AccessKind,Reason,ReasonType,Amount
                        FROM {tables.Groups} WHERE Ordinal>@cursor AND GroupId IN(SELECT CONVERT(varchar(128),[value]) COLLATE Latin1_General_100_BIN2 FROM OPENJSON(@ids))
                        ORDER BY Ordinal;
                        """, ("@size", size), ("@cursor", groupCursor), ("@ids", ids));
                    await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
                    while (await reader.ReadAsync(ct)) outcomes.Add(new(reader.GetInt64(0), reader.GetString(1),
                        reader.IsDBNull(2) ? null : reader.GetInt64(2), reader.GetBoolean(3),
                        reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? "" : reader.GetString(5),
                        reader.IsDBNull(6) ? "" : reader.GetString(6), reader.GetInt32(7), checked((int)reader.GetInt64(8))));
                }
                catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
                { size = Math.Max(1, Math.Min(size, Math.Max(1, outcomes.Count)) / 2); continue; }
                if (outcomes.Count == 0) break;
                foreach (var outcome in outcomes)
                {
                    if (outcome.ReasonType is not (0 or 1))
                        throw new InvalidOperationException("La evidencia de certificación contiene un motivo que no es texto.");
                    if (groupId != outcome.GroupId)
                    {
                        FinishGroup(); groupId = outcome.GroupId; personId = outcome.PersonId;
                        groupMetrics = new(); personMetrics = new(); incomplete = 0; accountFindings = 0;
                    }
                    else if (personId != outcome.PersonId)
                    { FinishPerson(); personId = outcome.PersonId; personMetrics = new(); }
                    personInPopulation = outcome.InPopulation;
                    var value = new CertificationPersonAccessOutcome(outcome.Result, outcome.Reason, outcome.Kind);
                    groupMetrics.Add(value, outcome.Amount); personMetrics.Add(value, outcome.Amount);
                    if (outcome.Kind == CertificationAccessKinds.PlatformAccount && CertificationPersonResultSemantics.IsFinding(outcome.Result))
                        accountFindings = checked(accountFindings + outcome.Amount);
                }
                groupCursor = outcomes[^1].Ordinal;
            }
            FinishGroup();
            foreach (var row in batch.Where(row => !completed.Contains(row.Id))) AddCoverageOutput(output, row, EmptyPersonMetrics, row.Incomplete, 0);
            await using (var remove = PersonQueryCommand($"DELETE FROM {tables.Rows} WHERE Id IN(SELECT CONVERT(varchar(128),[value]) COLLATE Latin1_General_100_BIN2 FROM OPENJSON(@ids));", ("@ids", ids)))
                await remove.ExecuteNonQueryAsync(ct);
            await WritePersonQueryBatchAsync(tables.Rows, output, ct);
            cursor = batch[^1].Id;
        }
    }

    private static void AddCoverageOutput(DataTable output, CoverageHeader header,
        CertificationPersonResultMetrics metrics, int incomplete, int accountFindings)
    {
        var row = new CertificationRunCoverageRow(header.Id, header.Label, header.People, header.People - incomplete,
            incomplete, metrics.TotalItems - metrics.NotApplicableCount, metrics.EvaluatedCount, metrics.CompliantCount,
            metrics.NotEvaluableCount, metrics.FindingCount, accountFindings, !metrics.EvidenceComplete || incomplete > 0);
        output.Rows.Add(row.Id, row.Label, NormalizeCoverageSearch(row.Label), JsonSerializer.Serialize(row), false,
            CertificationSummaryOrdering.LabelKey(NormalizeCoverageSearch(row.Label)),
            CertificationSummaryOrdering.LabelKey(row.Label),
            row.People, row.CompletelyEvaluatedPeople, row.CoverageIncompletePeople, row.ApplicableAccesses,
            row.EvaluatedAccesses, row.AccessFindings, row.AccountFindings);
    }
}
