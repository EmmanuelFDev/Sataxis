using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private sealed record CertificationRenderedPerson(string Name, string EmployeeNumber, string Organizations, string PrimaryPosition,
        string Positions, string LaborRoles, string Hierarchies);
    private sealed record CertificationRenderedApplication(string Name, string PlatformName);
    private sealed record CertificationItemWindow(long[] ItemIds, long[] DeviationIds, long[] RemediationIds,
        List<CertificationCampaign> Campaigns, Dictionary<long, CertificationCampaignRun> Runs, Dictionary<long, string> SourceNames,
        Dictionary<(long RunId, long PersonId), CertificationRenderedPerson> People,
        Dictionary<(long RunId, long ApplicationId, long? PlatformId), CertificationRenderedApplication> Applications,
        Dictionary<(long RunId, Guid ConnectorId), bool> SourceAvailability);

    private async Task<CertificationItemWindow> ReadCertificationItemWindowAsync(CertificationSqlState state, long[] ids, CancellationToken ct)
    {
        var parameters = new Dictionary<string, object?> { ["@itemIds"] = JsonSerializer.Serialize(ids) };
        var selected = "SELECT Id FROM OPENJSON(@itemIds) WITH(Id bigint '$')";
        var deviations = new List<long>(); var remediations = new List<long>();
        await using (var command = ProjectionCommand($"SELECT DeviationId,RemediationId FROM {state.Table("Items")} WHERE Id IN({selected});", parameters))
        await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
            while (await reader.ReadAsync(ct))
            {
                if (!reader.IsDBNull(0)) deviations.Add(reader.GetInt64(0));
                if (!reader.IsDBNull(1)) remediations.Add(reader.GetInt64(1));
            }
        var campaigns = new List<CertificationCampaign>();
        var sql = "SELECT c.Id,c.PublicId,c.Name,c.Code FROM " + state.Table("Campaigns") + " selectedCampaign JOIN " + ReportSqlTable<CertificationCampaign>("c")
            + " ON c.Id=selectedCampaign.Id WHERE EXISTS(SELECT 1 FROM " + ReportSqlTable<CertificationItem>("i") + $" WHERE i.Id IN({selected}) AND i.CertificationCampaignId=c.Id);";
        await using (var command = ProjectionCommand(sql, parameters))
        await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
            while (await reader.ReadAsync(ct)) campaigns.Add(new CertificationCampaign { Id = reader.GetInt64(0), PublicId = reader.GetGuid(1), Name = reader.GetString(2), Code = reader.GetString(3) });
        var runs = new Dictionary<long, CertificationCampaignRun>(); var sources = new Dictionary<long, string>();
        sql = "SELECT r.Id,r.PublicId,r.CampaignId,r.Status,r.EvaluationVersion,r.StartedAt,r.FinishedAt,r.CreatedAt,r.SourceNames FROM " + state.Table("RunMetadata")
            + $" r WHERE EXISTS(SELECT 1 FROM {state.Table("Items")} i WHERE i.RunId=r.Id AND i.Id IN({selected}));";
        await using (var command = ProjectionCommand(sql, parameters))
        await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
            while (await reader.ReadAsync(ct))
            {
                var run = new CertificationCampaignRun { Id = reader.GetInt64(0), PublicId = reader.GetGuid(1), CertificationCampaignId = reader.GetInt64(2),
                    Status = reader.GetString(3), EvaluationVersion = reader.GetString(4), StartedAt = reader.GetFieldValue<DateTimeOffset>(5),
                    FinishedAt = reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6), CreatedAt = reader.GetFieldValue<DateTimeOffset>(7) };
                runs.Add(run.Id, run); sources.Add(run.Id, reader.GetString(8));
            }
        var people = new Dictionary<(long, long), CertificationRenderedPerson>();
        sql = "SELECT DISTINCT i.RunId,i.PersonId,c.PersonName,c.EmployeeNumber,c.Organizations,c.PrimaryPosition,c.Positions,c.LaborRoles,c.Hierarchies FROM " + state.Table("Items")
            + " i CROSS APPLY(SELECT TOP(1) * FROM " + state.Table("Contexts") + " c WHERE c.RunId=i.RunId AND c.PersonId=i.PersonId ORDER BY c.Ordinal) c "
            + $"WHERE i.Id IN({selected});";
        await using (var command = ProjectionCommand(sql, parameters))
        await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
            while (await reader.ReadAsync(ct)) people.Add((reader.GetInt64(0), reader.GetInt64(1)),
                new(reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetString(7), reader.GetString(8)));
        var applications = new Dictionary<(long, long, long?), CertificationRenderedApplication>();
        sql = "SELECT DISTINCT i.RunId,i.ApplicationId,i.PlatformId,app.ApplicationName,app.PlatformName FROM " + state.Table("Items")
            + " i CROSS APPLY(SELECT TOP(1) * FROM " + state.Table("Applications") + " app WHERE app.RunId=i.RunId AND app.ApplicationId=i.ApplicationId "
            + "AND(i.PlatformId IS NULL OR app.PlatformId=i.PlatformId) ORDER BY app.Ordinal) app " + $"WHERE i.Id IN({selected});";
        await using (var command = ProjectionCommand(sql, parameters))
        await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
            while (await reader.ReadAsync(ct)) applications.Add((reader.GetInt64(0), reader.GetInt64(1), reader.IsDBNull(2) ? null : reader.GetInt64(2)), new(reader.GetString(3), reader.GetString(4)));
        var items = await _db.CertificationItems.AsNoTracking().IgnoreQueryFilters().Where(item => ids.Contains(item.Id))
            .Select(item => new { item.CertificationCampaignRunId, item.AccessEvaluationEvidenceJson }).ToListAsync(ct);
        var wanted = items.Select(item => (RunId: item.CertificationCampaignRunId, Recipient: CertificationAccessEvaluationEvidenceReader.ReadRecipientResolution(item.AccessEvaluationEvidenceJson)))
            .Where(item => item.Recipient is not null).Select(item => new { runId = item.RunId, connectorId = item.Recipient!.ConnectorId }).Distinct().ToArray();
        var availability = new Dictionary<(long, Guid), bool>();
        if (wanted.Length > 0)
        {
            sql = "SELECT wanted.RunId,wanted.ConnectorId,ISNULL((SELECT TOP(1) s.StrictAvailable FROM " + state.Table("Sources")
                + " s WHERE s.RunId=wanted.RunId AND s.ConnectorId=wanted.ConnectorId ORDER BY s.Ordinal),CONVERT(bit,0)) "
                + "FROM OPENJSON(@wanted) WITH(RunId bigint '$.runId',ConnectorId uniqueidentifier '$.connectorId') wanted;";
            await using var command = ProjectionCommand(sql, new Dictionary<string, object?> { ["@wanted"] = JsonSerializer.Serialize(wanted) });
            await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
            while (await reader.ReadAsync(ct)) availability.Add((reader.GetInt64(0), reader.GetGuid(1)), reader.GetBoolean(2));
        }
        return new(ids, deviations.Distinct().ToArray(), remediations.Distinct().ToArray(), campaigns, runs, sources, people, applications, availability);
    }
}
