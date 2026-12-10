using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task WriteOrphanContributionsAsync(string facts, PersonRunHeader header, PersonQueryTables contexts,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> scope,
        IReadOnlyList<CertificationEvidenceSourceResult> sources, CancellationToken ct)
    {
        using var output = new DataTable();
        output.Columns.Add("Ordinal", typeof(long));
        output.Columns.Add("GroupKey", typeof(byte[])); output.Columns.Add("OutcomeKey", typeof(byte[]));
        foreach (var field in new[] { "Id", "Platform", "Application", "Account" }) output.Columns.Add(field, typeof(string));
        output.Columns.Add("Finding", typeof(bool)); output.Columns.Add("NotEvaluable", typeof(bool));
        foreach (var field in new[] { "PlatformOrder", "ApplicationOrder", "AccountOrder", "PlatformSort", "ApplicationSort", "AccountSort" })
            output.Columns.Add(field, typeof(byte[]));
        foreach (var field in new[] { "PlatformMissing", "ApplicationMissing", "AccountMissing" }) output.Columns.Add(field, typeof(bool));
        // Usar la capacidad ya admitida por el lector compartido evita duplicar
        // las consultas auxiliares; el presupuesto reduce la ventana si es ancha.
        var sequence = int.MinValue; long lastId = 0, ordinal = 0; var size = 128;
        while (true)
        {
            output.Clear();
            using var budget = ReportReadBudget.Begin();
            try
            {
                var keys = await _db.CertificationItems.AsNoTracking()
                    .Where(item => item.CertificationCampaignRunId == header.Id && !item.PersonId.HasValue
                        && (item.SequenceNumber > sequence || item.SequenceNumber == sequence && item.Id > lastId))
                    .OrderBy(item => item.SequenceNumber).ThenBy(item => item.Id).Take(size)
                    .Select(item => new { item.Id, item.SequenceNumber }).ToListAsync(ct);
                if (keys.Count == 0) break;
                var projected = await ReadRunEvaluationBatchAsync(header, keys.Select(key => key.Id).ToArray(), contexts, scope, sources, ct);
                var contributions = CertificationHierarchyProjection.OrphanAccountContributions(
                    keys.Select(key => projected[key.Id].Evaluation).ToArray(), scope);
                long characters = 0;
                foreach (var value in contributions)
                {
                    characters += value.GroupIdentity.Length + value.OutcomeIdentity.Length + value.TechnicalPlatformName.Length
                        + value.ApplicationName.Length + value.AccountName.Length;
                    if (characters > 8_388_608) break;
                    var platformMissing = value.TechnicalPlatformName == "Plataforma no identificada";
                    var applicationMissing = value.ApplicationName == "Aplicación no identificada";
                    var accountMissing = value.AccountName == "Cuenta no identificada";
                    output.Rows.Add(ordinal + output.Rows.Count + 1,
                        CertificationSummaryOrdering.OrdinalIgnoreCaseKey(value.GroupIdentity),
                        CertificationSummaryOrdering.OrdinalIgnoreCaseKey(value.OutcomeIdentity), value.Key,
                        value.TechnicalPlatformName, value.ApplicationName, value.AccountName,
                        value.Outcome == "finding", value.Outcome == "notEvaluable",
                        OrphanTextKey(value.TechnicalPlatformName, false), OrphanTextKey(value.ApplicationName, false),
                        OrphanTextKey(value.AccountName, false), OrphanTextKey(platformMissing ? "" : value.TechnicalPlatformName, true),
                        OrphanTextKey(applicationMissing ? "" : value.ApplicationName, true),
                        OrphanTextKey(accountMissing ? "" : value.AccountName, true), platformMissing, applicationMissing, accountMissing);
                }
                if (characters > 8_388_608)
                {
                    if (size == 1) throw ReportReadBudget.Capacity();
                    size = Math.Max(1, size / 2); continue;
                }
                var written = output.Rows.Count;
                await WritePersonQueryBatchAsync(facts, output, ct);
                ordinal += written;
                sequence = keys[^1].SequenceNumber; lastId = keys[^1].Id;
            }
            catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
            { size = Math.Max(1, size / 2); }
        }
    }
}
