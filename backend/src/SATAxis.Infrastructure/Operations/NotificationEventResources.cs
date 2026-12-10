using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Referencias del resultado histórico. Reintentar el mismo trabajo no puede reemplazarlas.</summary>
internal sealed record NotificationEventResources(string ResourceType, Guid? ResourceId)
{
    internal static async Task<NotificationEventResources?> CaptureAsync(SataxisDbContext db, ExecutionQueueItem item, CancellationToken ct)
    {
        Guid? certification = null, capture = null;
        if (item.JobType == ExecutionQueueTypes.CertificationCampaign || CertificationCampaignQueueJobTypes.IsEvaluation(item.JobType)
            || item.JobType == CertificationCampaignQueueJobTypes.RemediateRun)
        {
            certification = ReadGuid(item.PayloadJson, "runId") ?? ReadGuid(item.ResultJson, "id");
            // En un reintento, runId es la ejecución de origen. El resultado pertenece
            // a la ejecución nueva correlacionada con este trabajo, cuando ya existe.
            if (!certification.HasValue || item.JobType == CertificationCampaignQueueJobTypes.RetryFailedSources)
            {
                var reference = item.PublicId.ToString("D");
                var starts = await db.CertificationCampaignEvents.AsNoTracking().Where(x => x.Stage == "EvaluationStarted"
                    && x.CertificationCampaignRunId.HasValue && x.DetailsJson.Contains(reference))
                    .Select(x => new { x.CertificationCampaignRunId, x.DetailsJson }).ToArrayAsync(ct);
                var ids = starts.Where(x => ReadGuid(x.DetailsJson, "executionQueueItemPublicId") == item.PublicId)
                    .Select(x => x.CertificationCampaignRunId!.Value).Distinct().ToArray();
                if (ids.Length == 1) certification = await db.CertificationCampaignRuns.AsNoTracking().Where(x => x.Id == ids[0])
                    .Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(ct);
            }
            return new(nameof(CertificationCampaignRun), certification);
        }
        if (item.JobType == ExecutionQueueTypes.ConnectorRead)
        {
            capture = ReadGuid(item.ResultJson, "runId");
            if (!capture.HasValue)
            {
                var keys = await db.NotificationOccurrences.AsNoTracking().Where(x => x.SourceId == item.PublicId
                    && x.Kind == "ConnectorFailure" && x.EventKey.StartsWith("connectorrun:")).Select(x => x.EventKey).ToArrayAsync(ct);
                if (keys.Length == 1)
                {
                    var parts = keys[0].Split(':');
                    if (parts.Length == 3 && Guid.TryParse(parts[1], out var id)) capture = id;
                }
            }
            return capture.HasValue ? new(nameof(ConnectorRun), capture) : null;
        }
        if (item.JobType == ExecutionQueueTypes.ReportGeneration)
            return new(nameof(ReportRun), ReadGuid(item.PayloadJson, "reportId") ?? ReadGuid(item.ResultJson, "id"));
        if (item.JobType == ExecutionQueueTypes.ScheduledJob)
        {
            var id = ReadLong(item.ResultJson, "runId");
            var run = await db.ScheduledJobRuns.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.ScheduledJobId == item.EntityId, ct);
            if (run is not null)
            {
                capture = ReadGuid(run.DetailsJson, "connectorRunId");
                if (capture.HasValue) return new(nameof(ConnectorRun), capture);
                var report = await db.ReportRuns.AsNoTracking().Where(x => x.RunNumber == run.ResultMessage).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(ct);
                if (report.HasValue) return new(nameof(ReportRun), report);
            }
        }
        return null;
    }

    internal static Guid? ReadGuid(string? json, string property) => Guid.TryParse(ReadText(json, property), out var id) && id != Guid.Empty ? id : null;

    internal static string? ReadText(string? json, string property)
    {
        try
        {
            using var document = JsonDocument.Parse(json ?? "{}");
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var value in document.RootElement.EnumerateObject())
                if (value.Name.Equals(property, StringComparison.OrdinalIgnoreCase) && value.Value.ValueKind == JsonValueKind.String) return value.Value.GetString();
        }
        catch (JsonException) { }
        return null;
    }

    internal static long? ReadLong(string? json, string property)
    {
        try
        {
            using var document = JsonDocument.Parse(json ?? "{}");
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var value in document.RootElement.EnumerateObject())
                if (value.Name.Equals(property, StringComparison.OrdinalIgnoreCase) && value.Value.ValueKind == JsonValueKind.Number
                    && value.Value.TryGetInt64(out var id) && id > 0) return id;
        }
        catch (JsonException) { }
        return null;
    }
}
