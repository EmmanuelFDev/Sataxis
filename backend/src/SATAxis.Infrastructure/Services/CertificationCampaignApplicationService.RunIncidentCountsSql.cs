using System.Data;
using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    // Sólo los campos que participan en IncidentId y en la selección de su causa.
    private sealed record IncidentIdentity(string Key, long? PersonId, long? AccountId, long? ApplicationId,
        string Kind, string Code, string Result, bool Expected, string Reason,
        CertificationRecipientResolutionSnapshot? Recipient, string ConnectorName)
    {
        internal static IncidentIdentity From(CertificationEvaluation value) => new(value.CanonicalKey, value.PersonId,
            value.AccountId, value.BusinessApplicationId, value.AccessKind, value.AccessCode, value.AccessComparisonResult,
            value.Expected, value.EvaluationReasonCode, value.RecipientResolution, value.ConnectorName);
        internal CertificationEvaluation Evaluation() => new(Key, PersonId, AccountId, null, ApplicationId,
            Kind, null, Code, "", Result, Expected, false, "", "", "", [], [],
            EvaluationReasonCode: Reason, RecipientResolution: Recipient, ConnectorName: ConnectorName);
    }

    private Task<Dictionary<long, int>> ReadRunIncidentCountsSqlAsync(long[] runIds, CancellationToken ct,
        bool fullContext=false,IReadOnlyList<CertificationEvidenceSourceResult>? evidenceSources=null)
        => SataxisEfTransaction.ExecuteReadOnlyAsync(_db, async token =>
        {
            var suffix = Guid.NewGuid().ToString("N");
            var facts = $"[#CertIncidentFacts_{suffix}]";
            var keys = $"[#CertIncidentKeys_{suffix}]";
            var expected = $"[#CertIncidentExpected_{suffix}]";
            var discovery = $"[#CertIncidentDiscovery_{suffix}]";
            var hashes = $"[#CertIncidentHashes_{suffix}]";
            try
            {
                await using (var create = PersonQueryCommand($"""
                    CREATE TABLE {facts}(Ordinal bigint NOT NULL PRIMARY KEY,RunId bigint NOT NULL,PersonId bigint NULL,
                        AccountId bigint NULL,Expected bit NOT NULL,RecipientConnector uniqueidentifier NULL,
                        CoverageConnector uniqueidentifier NULL,ExpectedRule uniqueidentifier NULL,DiscoveryRule uniqueidentifier NULL,
                        ExternalAbsent bit NOT NULL,DiscoveryError bit NOT NULL,Body nvarchar(max) NOT NULL,
                        INDEX IX_Expected NONCLUSTERED(RunId,PersonId,RecipientConnector,Expected) INCLUDE(AccountId,ExternalAbsent),
                        INDEX IX_Discovery NONCLUSTERED(RunId,PersonId,CoverageConnector,DiscoveryError));
                    CREATE TABLE {expected}(RunId bigint NOT NULL,PersonId bigint NULL,Connector uniqueidentifier NOT NULL,
                        RootId bigint NOT NULL,UNIQUE(RunId,PersonId,Connector));
                    CREATE TABLE {discovery}(RunId bigint NOT NULL,PersonId bigint NULL,Connector uniqueidentifier NOT NULL,
                        RootId bigint NOT NULL,UNIQUE(RunId,PersonId,Connector));
                    CREATE TABLE {hashes}(RunId bigint NOT NULL,IncidentId varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL);
                    CREATE TABLE {keys}(Id bigint NOT NULL PRIMARY KEY,Ordinal bigint NOT NULL);
                    """)) await create.ExecuteNonQueryAsync(token);
                await WriteIncidentFactsAsync(facts, keys, runIds, token,fullContext,evidenceSources);
                await using (var roots = PersonQueryCommand($"""
                    INSERT INTO {expected}(RunId,PersonId,Connector,RootId)
                    SELECT candidates.RunId,candidates.PersonId,candidates.Connector,firstRoot.Ordinal RootId
                    FROM (SELECT RunId,PersonId,RecipientConnector Connector FROM {facts}
                        WHERE Expected=1 AND RecipientConnector IS NOT NULL
                        GROUP BY RunId,PersonId,RecipientConnector HAVING MIN(CONVERT(int,ExternalAbsent))=1) candidates
                    CROSS APPLY(SELECT TOP(1) f.Ordinal FROM {facts} f
                        WHERE f.RunId=candidates.RunId AND (f.PersonId=candidates.PersonId OR f.PersonId IS NULL AND candidates.PersonId IS NULL)
                            AND f.Expected=1 AND f.RecipientConnector=candidates.Connector
                        ORDER BY f.AccountId,f.Ordinal) firstRoot;
                    INSERT INTO {discovery}(RunId,PersonId,Connector,RootId)
                    SELECT RunId,PersonId,CoverageConnector Connector,MIN(Ordinal) RootId
                    FROM {facts} WHERE DiscoveryError=1 AND CoverageConnector IS NOT NULL
                    GROUP BY RunId,PersonId,CoverageConnector;
                    """)) await roots.ExecuteNonQueryAsync(token);
                await WriteIncidentHashesAsync(facts, expected, discovery, hashes, token);
                var result = new Dictionary<long, int>();
                await using var counts = PersonQueryCommand($"""
                    SELECT f.RunId,COUNT_BIG(DISTINCT h.IncidentId)
                    FROM(SELECT DISTINCT RunId FROM {facts}) f LEFT JOIN {hashes} h ON h.RunId=f.RunId GROUP BY f.RunId;
                    """);
                await using var reader = await counts.ExecuteReaderAsync(token);
                while (await reader.ReadAsync(token)) result.Add(reader.GetInt64(0), checked((int)reader.GetInt64(1)));
                return result;
            }
            finally
            {
                foreach (var table in new[] { hashes, discovery, expected, facts, keys })
                    try
                    {
                        await using var drop = PersonQueryCommand("DROP TABLE IF EXISTS " + table);
                        drop.CommandTimeout = 5; await drop.ExecuteNonQueryAsync(CancellationToken.None);
                    }
                    catch (Exception error) when (error is DbException or InvalidOperationException)
                    { /* Conservar el error original; el cierre o rollback elimina las temporales. */ }
            }
        }, ct, _db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel ?? IsolationLevel.Snapshot);

    private async Task WriteIncidentFactsAsync(string table, string keys, long[] runIds, CancellationToken ct,
        bool fullContext=false,IReadOnlyList<CertificationEvidenceSourceResult>? evidenceSources=null,
        bool restrictPerson=false,long? personId=null,string? selectedItemsTable=null)
    {
        using var output = new DataTable();
        foreach (var name in new[] { "Ordinal", "RunId", "PersonId", "AccountId" }) output.Columns.Add(name, typeof(long));
        output.Columns.Add("Expected", typeof(bool));
        foreach (var name in new[] { "RecipientConnector", "CoverageConnector", "ExpectedRule", "DiscoveryRule" }) output.Columns.Add(name, typeof(Guid));
        output.Columns.Add("ExternalAbsent", typeof(bool)); output.Columns.Add("DiscoveryError", typeof(bool));
        output.Columns.Add("Body", typeof(string));
        long cursor = 0; var size = 512;
        var scope = JsonSerializer.Serialize(runIds.Distinct());
        var keyOrder=fullContext?"ROW_NUMBER() OVER(ORDER BY i.CertificationCampaignRunId,i.SequenceNumber,i.Id)":"i.Id";
        if(fullContext&&selectedItemsTable is not null)
            keyOrder=$"(SELECT selected.Ordinal FROM {selectedItemsTable} selected WHERE selected.Id=i.Id)";
        var predicate=fullContext?"""
            AND (i.IsExpectedAccess=1 OR i.AccessComparisonResult IS NULL
                OR (CONVERT(varbinary(max),i.AccessComparisonResult)<>CONVERT(varbinary(max),@compliant)
                    AND CONVERT(varbinary(max),i.AccessComparisonResult)<>CONVERT(varbinary(max),@notApplicable))
                OR EXISTS(SELECT 1 FROM OPENJSON(CASE WHEN ISJSON(i.AccessEvaluationEvidenceJson)=1
                    THEN i.AccessEvaluationEvidenceJson ELSE N'{}' END) reason
                    WHERE UPPER(reason.[key]) COLLATE Latin1_General_100_BIN2=N'EVALUATIONREASONCODE'
                        AND reason.[type]=1 AND CONVERT(varbinary(max),reason.[value])=CONVERT(varbinary(max),@externalAbsent)))
            """:"AND i.AccessComparisonResult<>@compliant AND i.AccessComparisonResult<>@notApplicable";
        // Filtrar una sola vez en SQL. La ventana posterior busca estas claves
        // y no vuelve a ordenar los ítems de todas las ejecuciones seleccionadas.
        await using (var selectKeys = PersonQueryCommand($"""
            INSERT INTO {keys}(Id,Ordinal)
            SELECT i.Id,{keyOrder} FROM sataxis.CertificationItem i WHERE i.IsDeleted=0
                AND EXISTS(SELECT 1 FROM OPENJSON(@runIds) WITH(Id bigint '$') requested WHERE requested.Id=i.CertificationCampaignRunId)
                {predicate} {(restrictPerson ? "AND (i.PersonId=@personId OR i.PersonId IS NULL AND @personId IS NULL)" : "")}
                {(selectedItemsTable is null ? "" : $"AND EXISTS(SELECT 1 FROM {selectedItemsTable} selected WHERE selected.Id=i.Id)")}
                OPTION (MAXDOP 1);
            """, ("@runIds", scope), ("@compliant", CertificationAccessComparisonResults.Compliant),
            ("@notApplicable", CertificationAccessComparisonResults.NotApplicable),
            ("@externalAbsent",CertificationEvaluationReasonCodes.ExternalAccountAbsent),("@personId",personId)))
            await selectKeys.ExecuteNonQueryAsync(ct);
        while (true)
        {
            var rows = new List<(long Id, long RunId, long Ordinal, CertificationEvaluation Evaluation)>(size);
            using var budget = ReportReadBudget.Begin();
            try
            {
                await using var command = PersonQueryCommand($"""
                    SELECT TOP(@size) i.Id,i.CertificationCampaignRunId,i.PersonId,i.AccountId,i.BusinessApplicationId,
                        i.AccessKind,i.AccessCode,i.CanonicalAccessKey,i.AccessComparisonResult,i.IsExpectedAccess,i.AccessEvaluationEvidenceJson,requested.Ordinal
                    FROM {keys} requested INNER LOOP JOIN sataxis.CertificationItem i WITH(FORCESEEK) ON i.Id=requested.Id
                    WHERE requested.Id>@cursor ORDER BY requested.Id;
                    """, ("@size", size), ("@cursor", cursor));
                await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
                while (await reader.ReadAsync(ct))
                {
                    var id = reader.GetInt64(0); var runId = reader.GetInt64(1);
                    var item = new CertificationItem
                    {
                        PersonId = reader.IsDBNull(2) ? null : reader.GetInt64(2), AccountId = reader.IsDBNull(3) ? null : reader.GetInt64(3),
                        BusinessApplicationId = reader.IsDBNull(4) ? null : reader.GetInt64(4), AccessKind = reader.GetString(5),
                        AccessCode = reader.GetString(6), CanonicalAccessKey = reader.GetString(7), AccessComparisonResult = reader.GetString(8),
                        IsExpectedAccess = reader.GetBoolean(9), AccessEvaluationEvidenceJson = reader.GetString(10),
                    };
                    var ordinal=reader.GetInt64(11);
                    rows.Add((id, runId,ordinal,fullContext?CertificationEvaluationProjector.Project(item,evidenceSources??[])
                        :CertificationEvaluationProjector.Project(item)));
                }
            }
            catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
            { size = Math.Max(1, Math.Min(size, Math.Max(1, rows.Count)) / 2); continue; }
            if (rows.Count == 0) return;
            foreach (var row in rows)
            {
                var value = row.Evaluation;
                // Una fila sin incidencia sólo importa como esperado que puede
                // impedir la consolidación de una ausencia externa. No copiar
                // a tempdb hallazgos confirmados ajenos a ambas reglas causales.
                if (!CertificationPersonIncidentProjector.IsIncident(value)
                    && !(value.Expected && value.RecipientResolution is not null)) continue;
                output.Rows.Add(row.Ordinal, row.RunId, (object?)value.PersonId ?? DBNull.Value, (object?)value.AccountId ?? DBNull.Value,
                    value.Expected, (object?)value.RecipientResolution?.ConnectorId ?? DBNull.Value,
                    Guid.TryParse(CertificationPersonIncidentProjector.CoverageConnector(value.AccessCode), out var coverage) ? coverage : DBNull.Value,
                    Guid.TryParse(CertificationPersonIncidentProjector.MissingExternalAccountDiscoveryConnector(value), out var missing) ? missing : DBNull.Value,
                    (object?)CertificationPersonIncidentProjector.MissingEvidenceDiscoveryConnector(value) ?? DBNull.Value,
                    value.EvaluationReasonCode == CertificationEvaluationReasonCodes.ExternalAccountAbsent,
                    value.AccessKind == CertificationAccessKinds.AccountDiscovery && value.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable,
                    JsonSerializer.Serialize(IncidentIdentity.From(value)));
            }
            await WritePersonQueryBatchAsync(table, output, ct);
            cursor = rows[^1].Id;
            if (rows.Count < size) return;
            if (budget.HasSpareCapacity) size = Math.Min(512, size * 2);
        }
    }

    private async Task WriteIncidentHashesAsync(string facts, string expected, string discovery, string hashes, CancellationToken ct,
        bool includeLinks = false)
    {
        using var output = new DataTable(); output.Columns.Add("RunId", typeof(long)); output.Columns.Add("IncidentId", typeof(string));
        if (includeLinks)
        {
            output.Columns.Add("Ordinal", typeof(long)); output.Columns.Add("RootOrdinal", typeof(long));
            output.Columns.Add("IsAccess", typeof(bool));
        }
        long cursor = 0; var size = 512;
        while (true)
        {
            var rows = new List<(long Ordinal, long RunId, IncidentIdentity Value, IncidentIdentity? Root, long RootOrdinal)>(size);
            using var budget = ReportReadBudget.Begin();
            try
            {
                await using var command = PersonQueryCommand($"""
                    SELECT TOP(@size) f.Ordinal,f.RunId,f.Body,root.Body{(includeLinks ? ",COALESCE(root.Ordinal,f.Ordinal)" : "")} FROM {facts} f
                    LEFT JOIN {expected} e ON f.ExpectedRule=e.Connector AND f.RunId=e.RunId
                        AND (f.PersonId=e.PersonId OR f.PersonId IS NULL AND e.PersonId IS NULL)
                    LEFT JOIN {discovery} d ON f.DiscoveryRule=d.Connector AND f.RunId=d.RunId
                        AND (f.PersonId=d.PersonId OR f.PersonId IS NULL AND d.PersonId IS NULL)
                    LEFT JOIN {facts} root ON root.Ordinal=COALESCE(e.RootId,d.RootId)
                    WHERE f.Ordinal>@cursor ORDER BY f.Ordinal;
                    """, ("@size", size), ("@cursor", cursor));
                await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
                while (await reader.ReadAsync(ct)) rows.Add((reader.GetInt64(0), reader.GetInt64(1),
                    JsonSerializer.Deserialize<IncidentIdentity>(reader.GetString(2), PersonQueryJson)
                        ?? throw new InvalidOperationException("No se pudo leer la identidad de una incidencia de certificación."),
                    reader.IsDBNull(3) ? null : JsonSerializer.Deserialize<IncidentIdentity>(reader.GetString(3), PersonQueryJson),
                    includeLinks ? reader.GetInt64(4) : reader.GetInt64(0)));
            }
            catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
            { size = Math.Max(1, Math.Min(size, Math.Max(1, rows.Count)) / 2); continue; }
            if (rows.Count == 0) return;
            foreach (var row in rows)
            {
                var evaluation = row.Value.Evaluation();
                var root = row.Root?.Evaluation();
                CertificationEvaluation[] context = root is null ? [] : [root];
                var hash = CertificationPersonIncidentProjector.IncidentId(evaluation, context);
                if (hash is not null)
                {
                    if (includeLinks) output.Rows.Add(row.RunId, hash, row.Ordinal,
                        ReferenceEquals(CertificationPersonIncidentProjector.Root(evaluation, context), root) ? row.RootOrdinal : row.Ordinal,
                        CertificationPersonIncidentProjector.IsAccess(row.Value.Kind));
                    else output.Rows.Add(row.RunId, hash);
                }
            }
            await WritePersonQueryBatchAsync(hashes, output, ct);
            cursor = rows[^1].Ordinal;
            if (rows.Count < size) return;
            if (budget.HasSpareCapacity) size = Math.Min(512, size * 2);
        }
    }
}
