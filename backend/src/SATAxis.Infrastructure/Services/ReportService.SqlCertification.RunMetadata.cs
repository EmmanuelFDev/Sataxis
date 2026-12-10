using System.Data;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private async Task PrepareCertificationRunMetadataAsync(CertificationSqlState state, CancellationToken ct)
    {
        using var batch = new DataTable();
        batch.Columns.Add("Id", typeof(long)); batch.Columns.Add("PublicId", typeof(Guid)); batch.Columns.Add("CampaignId", typeof(long));
        foreach (var column in new[] { "CampaignName", "CampaignCode", "Status", "StatusLabel", "EvaluationVersion" }) batch.Columns.Add(column, typeof(string));
        foreach (var column in new[] { "StartedAt", "FinishedAt", "CreatedAt" }) batch.Columns.Add(column, typeof(DateTimeOffset));
        batch.Columns.Add("StartedLabel", typeof(string)); batch.Columns.Add("FinishedLabel", typeof(string)); batch.Columns.Add("CreatedLabel", typeof(string)); batch.Columns.Add("CampaignPublicId", typeof(Guid));
        using var bulk = CertificationBulkCopy(state.Table("RunMetadata"), batch);
        long cursor = -1; var size = 100;
        while (true)
        {
            var (rows, nextSize) = await CertificationWindowAsync(size, async take =>
            {
                var output = new List<object?[]>();
                var sql = "SELECT TOP(@take) r.Id,r.PublicId,r.CertificationCampaignId,c.Name,c.Code,r.Status,r.EvaluationVersion,r.StartedAt,r.FinishedAt,r.CreatedAt,c.PublicId "
                    + "FROM " + state.Table("Runs") + " selected JOIN " + ReportSqlTable<CertificationCampaignRun>("r") + " ON r.Id=selected.Id "
                    + "LEFT JOIN " + state.Table("Campaigns") + " selectedCampaign ON selectedCampaign.Id=r.CertificationCampaignId "
                    + "LEFT JOIN " + ReportSqlTable<CertificationCampaign>("c") + " ON c.Id=selectedCampaign.Id WHERE r.Id>@cursor ORDER BY r.Id;";
                await using var command = ProjectionCommand(sql, new Dictionary<string, object?> { ["@take"] = take, ["@cursor"] = cursor });
                await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
                while (await reader.ReadAsync(ct))
                {
                    var started = reader.GetFieldValue<DateTimeOffset>(7);
                    DateTimeOffset? finished = reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8);
                    var status = reader.GetString(5);
                    object?[] row = [reader.GetInt64(0), reader.GetGuid(1), reader.GetInt64(2), reader.IsDBNull(3) ? "Certificación de accesos" : reader.GetString(3),
                        reader.IsDBNull(4) ? "—" : reader.GetString(4), status, StatusLabel(status), reader.GetString(6), started,
                        (object?)finished ?? DBNull.Value, reader.GetFieldValue<DateTimeOffset>(9), FormatDate(started), FormatDate(finished),
                        FormatDate(reader.GetFieldValue<DateTimeOffset>(9)), reader.IsDBNull(10) ? DBNull.Value : reader.GetGuid(10)];
                    ReportReadBudget.Current?.Charge(row.OfType<string>().Sum(value => 2L * value.Length));
                    output.Add(row);
                }
                return output;
            });
            size = nextSize;
            if (rows.Count == 0) break;
            foreach (var row in rows) batch.Rows.Add(row);
            await bulk.WriteToServerAsync(batch, ct); batch.Clear(); cursor = (long)rows[^1][0]!;
        }
        var sqlFinalize = ";WITH Named AS(SELECT RunId,Name,Ordinal,ROW_NUMBER() OVER(PARTITION BY RunId,UPPER(Name) COLLATE Latin1_General_100_BIN2+NCHAR(31) ORDER BY Ordinal) AS occurrence "
            + "FROM " + state.Table("Sources") + " WHERE Name IS NOT NULL),Names AS(SELECT RunId,STRING_AGG(CONVERT(nvarchar(max),Name),N' || ') WITHIN GROUP(ORDER BY Ordinal) AS SourceNames "
            + "FROM Named WHERE occurrence=1 GROUP BY RunId) UPDATE m SET SourceNames=n.SourceNames FROM " + state.Table("RunMetadata") + " m JOIN Names n ON n.RunId=m.Id;"
            + "INSERT INTO " + state.Table("Applications") + "(RunId,Ordinal,ApplicationId,PlatformId,ApplicationName,PlatformName,ConnectorIdsJson,Available) "
            + "SELECT r.Id,-1,0,NULL,N'—',N'—',N'[]',CASE WHEN EXISTS(SELECT 1 FROM " + state.Table("Sources") + " s WHERE s.RunId=r.Id AND s.ConnectorId<>CONVERT(uniqueidentifier,'00000000-0000-0000-0000-000000000000')) "
            + "AND NOT EXISTS(SELECT 1 FROM " + state.Table("Sources") + " s WHERE s.RunId=r.Id AND s.ConnectorId<>CONVERT(uniqueidentifier,'00000000-0000-0000-0000-000000000000') "
            + "GROUP BY s.ConnectorId HAVING MAX(CONVERT(int,s.LooseAvailable))=0) THEN 1 ELSE 0 END "
            + "FROM " + state.Table("Runs") + " r WHERE NOT EXISTS(SELECT 1 FROM " + state.Table("Items") + " i WHERE i.RunId=r.Id) "
            + "AND NOT EXISTS(SELECT 1 FROM " + state.Table("Applications") + " app WHERE app.RunId=r.Id);";
        await using var finalize = ProjectionCommand(sqlFinalize, new Dictionary<string, object?>());
        await finalize.ExecuteNonQueryAsync(ct);
    }
}
