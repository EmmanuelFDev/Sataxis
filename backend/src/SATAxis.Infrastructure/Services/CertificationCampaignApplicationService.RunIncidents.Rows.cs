using System.Data;
using System.Globalization;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private sealed record IncidentReadHeader(string Id, long ItemId, int RelatedItems, int Affected, int RelatedDeviations);

    private async Task PrepareRunIncidentRowsAsync(string rows, IncidentReadTables index, PersonRunHeader run,
        PersonQueryTables contexts, IReadOnlyList<CertificationEvidenceSourceResult> sources,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> scope, CancellationToken ct,PersonReadScope? personScope=null)
    {
        var historicalNames = scope.GroupBy(application => application.BusinessApplicationId).ToDictionary(group => group.Key,
            group => group.Select(application => application.ApplicationName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? "");
        if(personScope is{Branch:null}) historicalNames.Clear();
        using var output = new DataTable();
        foreach (var column in new[] { "Id", "Body", "Reason", "SearchText" }) output.Columns.Add(column, typeof(string));
        foreach (var column in new[] { "PersonOrder", "TitleOrder", "ConnectorOrder" }) output.Columns.Add(column, typeof(byte[]));
        output.Columns.Add("Affected", typeof(int));
        output.Columns.Add("DefaultPerson", typeof(byte[])); output.Columns.Add("DefaultConnector", typeof(byte[]));
        output.Columns.Add("SubjectPerson", typeof(long));
        output.Columns.Add("DefaultTitle", typeof(byte[]));
        foreach (var column in new[] { "CauseConnectorOrder", "CauseAccountOrder", "CauseIdOrder" })
            output.Columns.Add(column, typeof(byte[]));
        if(personScope is not null)
        {
            output.Columns.Add("PersonSearch",typeof(string));output.Columns.Add("Severity",typeof(string));
            foreach(var column in new[]{"PersonTitleOrder","PersonAccountOrder","PersonMessageOrder"}) output.Columns.Add(column,typeof(byte[]));
        }
        var cursor = ""; var size = 64;
        while (true)
        {
            output.Clear();
            var headers = new List<IncidentReadHeader>(size);
            using var budget = ReportReadBudget.Begin();
            try
            {
                await using (var command = PersonQueryCommand($"""
                    SELECT TOP(@size) IncidentId,RootItemId,RelatedItemCount,AffectedAccessCount,RelatedDeviationCount
                    FROM {index.Headers} WHERE IncidentId>@cursor ORDER BY IncidentId;
                    """, ("@size", size), ("@cursor", cursor)))
                await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
                    while (await reader.ReadAsync(ct)) headers.Add(new(reader.GetString(0), reader.GetInt64(1),
                        reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4)));
                if (headers.Count == 0) break;
                IReadOnlyDictionary<long,RunEvaluationReadRow> evaluations;
                var rootIds=headers.Select(header=>header.ItemId).Distinct().ToArray();
                if(personScope is null) evaluations=await ReadRunEvaluationBatchAsync(run,rootIds,contexts,scope,sources,ct,accessMetadata:true);
                else evaluations=(await ReadPersonAccessEvaluationsAsync(personScope,rootIds,true,ct,includeDiscovery:false))
                    .ToDictionary(pair=>pair.Key,pair=>new RunEvaluationReadRow(pair.Value,personScope.Person));
                var names = await ReadIncidentApplicationNamesAsync(index, headers.Select(header => header.Id).ToArray(), historicalNames, ct);
                long characters = 0;
                foreach (var header in headers)
                {
                    var source = evaluations.GetValueOrDefault(header.ItemId)
                        ?? throw new InvalidOperationException("La causa de la incidencia no pertenece a la ejecución consultada.");
                    var evaluation = source.Evaluation;
                    var incident = CertificationPersonIncidentProjector.FromRoot(header.Id, evaluation,
                        names.GetValueOrDefault(header.Id) ?? [], header.Affected, scope);
                    var row = new CertificationRunIncidentSummary(evaluation.CertificationItemId!.Value, source.Person?.PersonPublicId,
                        source.Person?.PersonName ?? evaluation.PersonName, source.Person?.EmployeeNumber ?? evaluation.EmployeeNumber,
                        incident, CertificationRunIncidentProjector.NextStep(incident.ReasonCode), header.RelatedItems, header.RelatedDeviations);
                    var body = JsonSerializer.Serialize(row);
                    if (body.Length * 2L > ReportReadBudget.RowBytes) throw ReportReadBudget.Capacity();
                    characters += body.Length;
                    if (characters > 8_388_608) break;
                    var search = string.Join(' ', new[] { row.PersonName, row.EmployeeNumber, incident.AccountName,
                        incident.ConnectorName, incident.Title }.Concat(incident.Applications)).ToLower(CultureInfo.GetCultureInfo("es"));
                    var cells=new List<object?>{row.Id, body, incident.ReasonCode, search,
                        CertificationSummaryOrdering.LabelKey(row.PersonName), CertificationSummaryOrdering.LabelKey(incident.Title),
                        CertificationSummaryOrdering.LabelKey(incident.ConnectorName), incident.AffectedAccessCount,
                        CertificationSummaryOrdering.OrdinalIgnoreCaseKey(row.PersonName),
                        CertificationSummaryOrdering.OrdinalIgnoreCaseKey(incident.ConnectorName),
                        (object?)evaluation.PersonId ?? DBNull.Value,
                        CertificationSummaryOrdering.OrdinalIgnoreCaseKey(incident.Title),
                        CultureInfo.CurrentCulture.CompareInfo.GetSortKey(incident.ConnectorName).KeyData,
                        CultureInfo.CurrentCulture.CompareInfo.GetSortKey(incident.AccountName).KeyData,
                        CultureInfo.CurrentCulture.CompareInfo.GetSortKey(incident.Id).KeyData};
                    if(personScope is not null)
                    {
                        cells.Add(JsonSerializer.Serialize(new[]{incident.Title,incident.AccountName,incident.ConnectorName,incident.Message}
                            .Concat(incident.Applications).Select(value=>value.ToLower(CultureInfo.GetCultureInfo("es-AR")))));
                        cells.Add(incident.Severity);
                        foreach(var text in new[]{incident.Title,incident.AccountName,incident.Message})
                            cells.Add(CultureInfo.GetCultureInfo("es-AR").CompareInfo.GetSortKey(text).KeyData);
                    }
                    output.Rows.Add(cells.ToArray());
                }
                if (characters > 8_388_608)
                {
                    if (size == 1) throw ReportReadBudget.Capacity();
                    size = Math.Max(1, size / 2); continue;
                }
                await WritePersonQueryBatchAsync(rows, output, ct);
                cursor = headers[^1].Id;
            }
            catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
            { size = Math.Max(1, size / 2); }
        }
    }

    private async Task<Dictionary<string, List<string>>> ReadIncidentApplicationNamesAsync(IncidentReadTables index,
        string[] incidentIds, IReadOnlyDictionary<long, string> historicalNames, CancellationToken ct)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        await using var command = PersonQueryCommand($"""
            SELECT a.IncidentId,a.ApplicationId,COALESCE(currentName.Name,N'') FROM {index.Applications} a
            LEFT JOIN sataxis.BusinessApplication currentName ON currentName.Id=a.ApplicationId AND currentName.IsDeleted=0
            WHERE a.IncidentId IN(SELECT CONVERT(varchar(64),[value]) COLLATE Latin1_General_100_BIN2 FROM OPENJSON(@ids))
            ORDER BY a.IncidentId,a.FirstOrdinal,a.ApplicationId;
            """, ("@ids", JsonSerializer.Serialize(incidentIds)));
        await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct);
        while (await reader.ReadAsync(ct))
        {
            var id = reader.GetString(0);
            var historical = historicalNames.GetValueOrDefault(reader.GetInt64(1));
            var name = string.IsNullOrWhiteSpace(historical) ? reader.GetString(2) : historical;
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (!result.TryGetValue(id, out var names)) result[id] = names = [];
            names.Add(name);
        }
        return result;
    }
}
