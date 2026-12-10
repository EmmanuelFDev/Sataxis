using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task PrepareCoveragePopulationAsync(PersonQueryTables people, CoverageQueryTables coverage,
        PersonRunHeader header, bool historical, CancellationToken ct)
    {
        using var output = new DataTable();
        output.Columns.Add("Ordinal", typeof(long)); output.Columns.Add("PersonId", typeof(long));
        output.Columns.Add("UnitId", typeof(string)); output.Columns.Add("Label", typeof(string));
        output.Columns.Add("Incomplete", typeof(bool));
        long cursor = 0; var size = 512;
        try
        {
            while (true)
            {
                var contexts = new List<(long Ordinal, CertificationPersonContextSnapshot Person)>(size);
                using var budget = ReportReadBudget.Begin();
                try
                {
                    await using var command = PersonQueryCommand($"SELECT TOP(@size) Ordinal,Body FROM {people.Contexts} WHERE Ordinal>@cursor ORDER BY Ordinal;",
                        ("@size", size), ("@cursor", cursor));
                    await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
                    while (await reader.ReadAsync(ct)) contexts.Add((reader.GetInt64(0),
                        JsonSerializer.Deserialize<CertificationPersonContextSnapshot>(reader.GetString(1), PersonQueryJson)
                            ?? throw new InvalidOperationException("La instantánea de Persona no contiene un contexto válido.")));
                }
                catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
                { size = Math.Max(1, Math.Min(size, Math.Max(1, contexts.Count)) / 2); continue; }
                if (contexts.Count == 0) break;
                var metrics = await ReadPersonMetricsAsync(people, contexts.Select(entry => entry.Person.PersonId), ct);
                foreach (var (ordinal, person) in contexts)
                {
                    if (header.CompanyId.HasValue && person.CompanyId != header.CompanyId) continue;
                    var assignment = person.FormalAssignments.FirstOrDefault(value => value.IsPrimary)
                        ?? person.FormalAssignments.FirstOrDefault();
                    var unit = assignment?.OrganizationPath.LastOrDefault();
                    output.Rows.Add(ordinal, person.PersonId,
                        unit is null ? "organization:unassigned" : $"organization:{unit.Id}",
                        unit?.Name ?? "Unidad organizativa no informada",
                        metrics.GetValueOrDefault(person.PersonId)?.Status == CertificationPersonResultStatuses.CoverageIncomplete);
                }
                await WritePersonQueryBatchAsync(coverage.Population, output, ct);
                cursor = contexts[^1].Ordinal;
            }
            // El proyector canónico conserva la primera captura de cada Persona.
            await using var deduplicate = PersonQueryCommand($"""
                WITH duplicates AS(SELECT *,ROW_NUMBER() OVER(PARTITION BY PersonId ORDER BY Ordinal) duplicate
                    FROM {coverage.Population}) DELETE FROM duplicates WHERE duplicate>1;
                """);
            await deduplicate.ExecuteNonQueryAsync(ct);
        }
        catch (JsonException) when (historical)
        {
            await using (var clear = PersonQueryCommand($"DELETE FROM {coverage.Population};DELETE FROM {people.Contexts};"))
                await clear.ExecuteNonQueryAsync(ct);
            await PrepareFallbackPersonContextsAsync(people, header, ct);
            await PrepareCoveragePopulationAsync(people, coverage, header, false, ct);
        }
    }

    private async Task PrepareCoveragePlatformsAsync(CoverageQueryTables tables, long runId, CancellationToken ct)
    {
        IReadOnlyList<CertificationHierarchyTechnicalApplication> applications;
        using (var budget = ReportReadBudget.Begin())
        {
            // Leer sólo el fragmento técnico. No transferir personContexts para obtener cuatro etiquetas.
            await using var command = PersonQueryCommand("""
                SELECT TOP(1) N'{"technicalScopeApplications":'+j.[value]+N'}'
                FROM sataxis.CertificationCampaignRun r
                CROSS APPLY OPENJSON(CASE WHEN ISJSON(r.ScopeSnapshotJson)=1 THEN r.ScopeSnapshotJson ELSE N'{}' END) j
                WHERE r.Id=@run AND UPPER(j.[key]) COLLATE Latin1_General_100_BIN2=N'TECHNICALSCOPEAPPLICATIONS' AND j.[type]=4;
                """, ("@run", runId));
            await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
            applications = await reader.ReadAsync(ct)
                ? CertificationHierarchySnapshotReader.ReadTechnicalApplications(reader.GetString(0)) : [];
        }
        using var platforms = new DataTable();
        platforms.Columns.Add("Ordinal", typeof(long)); platforms.Columns.Add("PlatformId", typeof(long));
        platforms.Columns.Add("GroupId", typeof(string)); platforms.Columns.Add("Label", typeof(string));
        long ordinal = 0;
        foreach (var application in applications)
        {
            platforms.Rows.Add(++ordinal, (object?)application.TechnicalPlatformId ?? DBNull.Value,
                CoveragePlatformKey(application.TechnicalPlatformId), application.TechnicalPlatformName ?? "");
            if (platforms.Rows.Count >= 512) await WritePersonQueryBatchAsync(tables.Platforms, platforms, ct);
        }
        await WritePersonQueryBatchAsync(tables.Platforms, platforms, ct);
        using var discoveries = new DataTable();
        discoveries.Columns.Add("ItemId", typeof(long)); discoveries.Columns.Add("PlatformId", typeof(long));
        discoveries.Columns.Add("Label", typeof(string));
        long cursor = 0; var size = 512;
        while (true)
        {
            List<CertificationItem> batch;
            using var budget = ReportReadBudget.Begin();
            try
            {
                batch = await _db.CertificationItems.AsNoTracking()
                    .Where(item => item.CertificationCampaignRunId == runId && item.Id > cursor
                        && item.TechnicalPlatformId == null && item.AccessKind == CertificationAccessKinds.AccountDiscovery)
                    .OrderBy(item => item.Id).Select(item => new CertificationItem
                    {
                        Id = item.Id, AccessKind = item.AccessKind, CanonicalAccessKey = item.CanonicalAccessKey,
                        BusinessApplicationId = item.BusinessApplicationId
                    }).Take(size).ToListAsync(ct);
            }
            catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
            { size = Math.Max(1, size / 2); continue; }
            if (batch.Count == 0) break;
            foreach (var item in batch)
            {
                var platform = CertificationDiscoveryPlatformResolver.Resolve(item, applications);
                if (platform?.TechnicalPlatformId is long id)
                    discoveries.Rows.Add(item.Id, id, platform.TechnicalPlatformName ?? "");
            }
            await WritePersonQueryBatchAsync(tables.Discovery, discoveries, ct);
            cursor = batch[^1].Id;
        }
        await using var append = PersonQueryCommand($"""
            WITH candidates AS(
                SELECT COALESCE(d.PlatformId,i.TechnicalPlatformId) PlatformId,
                    COALESCE(d.Label,h.Label,p.Name,N'') Label,i.SequenceNumber,i.Id,
                    ROW_NUMBER() OVER(PARTITION BY COALESCE(d.PlatformId,i.TechnicalPlatformId)
                        ORDER BY i.SequenceNumber,i.Id) firstItem
                FROM sataxis.CertificationItem i LEFT JOIN {tables.Discovery} d ON d.ItemId=i.Id
                LEFT JOIN sataxis.TechnicalPlatform p ON p.Id=i.TechnicalPlatformId AND p.IsDeleted=0
                OUTER APPLY(SELECT TOP(1) Label FROM {tables.Platforms} h
                    WHERE h.PlatformId=i.TechnicalPlatformId AND LEN(LTRIM(RTRIM(h.Label)))>0 ORDER BY Ordinal) h
                WHERE i.CertificationCampaignRunId=@run AND i.IsDeleted=0
            )
            INSERT INTO {tables.Platforms}(Ordinal,PlatformId,GroupId,Label)
            SELECT @ordinal+ROW_NUMBER() OVER(ORDER BY SequenceNumber,Id),PlatformId,
                CASE WHEN PlatformId IS NULL THEN 'platform:unidentified' ELSE 'platform:'+CONVERT(varchar(24),PlatformId) END,Label
            FROM candidates WHERE firstItem=1;
            WITH duplicates AS(SELECT *,ROW_NUMBER() OVER(PARTITION BY GroupId ORDER BY Ordinal) duplicate
                FROM {tables.Platforms}) DELETE FROM duplicates WHERE duplicate>1;
            """, ("@run", runId), ("@ordinal", ordinal));
        await append.ExecuteNonQueryAsync(ct);
    }

    private static string CoveragePlatformKey(long? id)
        => id.HasValue ? $"platform:{id.Value}" : "platform:unidentified";
}
