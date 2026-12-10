using System.Data;
using System.Globalization;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task PrepareIncidentAccessRowsAsync(string table,IncidentReadTables index,string incidentId,
        PersonRunHeader run,PersonQueryTables contexts,IReadOnlyList<CertificationEvidenceSourceResult> sources,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> scope,CancellationToken ct)
    {
        using var output=new DataTable();
        output.Columns.Add("Ordinal",typeof(long)); output.Columns.Add("Body",typeof(string));
        output.Columns.Add("SearchValues",typeof(string)); output.Columns.Add("FilterGroup",typeof(int));
        foreach(var column in new[]{"AccessOrder","AccountOrder","ApplicationOrder","ResultOrder"}) output.Columns.Add(column,typeof(byte[]));
        output.Columns.Add("Evidence",typeof(bool));
        long cursor=0; var size=64;
        while(true)
        {
            output.Clear();
            var keys=new List<(long Ordinal,long Id)>(size);
            using var budget=ReportReadBudget.Begin();
            try
            {
                await using(var command=PersonQueryCommand($"""
                    SELECT TOP(@size) h.Ordinal,k.Id FROM {index.Links} h JOIN {index.Keys} k ON k.Ordinal=h.Ordinal
                    WHERE h.IncidentId=@incident AND h.IsAccess=1 AND h.Ordinal>@cursor ORDER BY h.Ordinal;
                    """,("@incident",incidentId),("@cursor",cursor),("@size",size)))
                await using(var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct))
                    while(await reader.ReadAsync(ct)) keys.Add((reader.GetInt64(0),reader.GetInt64(1)));
                if(keys.Count==0) break;
                var evaluations=await ReadRunEvaluationBatchAsync(run,keys.Select(key=>key.Id).ToArray(),contexts,scope,sources,ct);
                long characters=0;
                foreach(var key in keys)
                {
                    var value=evaluations.GetValueOrDefault(key.Id)?.Evaluation
                        ??throw new InvalidOperationException("El acceso relacionado no pertenece a la ejecución consultada.");
                    var body=JsonSerializer.Serialize(value);
                    if(body.Length*2L>ReportReadBudget.RowBytes) throw ReportReadBudget.Capacity();
                    characters+=body.Length;
                    if(characters>8_388_608) break;
                    var filter=value.AccessComparisonResult switch {
                        "Compliant"=>1,"Missing" or "Excess" or "Forbidden" or "Orphan"=>2,
                        "NotEvaluable" or "Unmapped" or "NotApplicable"=>3,_=>0 };
                    var search=JsonSerializer.Serialize(new[]{value.AccessDisplayName,value.AccessCode,value.AccountName,
                        value.ApplicationName,value.ConnectorName,value.TechnicalPlatformName}
                        .Select(text=>(text??"").ToLower(CultureInfo.GetCultureInfo("es-AR"))));
                    output.Rows.Add(key.Ordinal,body,search,filter,
                        CertificationSummaryOrdering.LabelKey(value.AccessDisplayName),CertificationSummaryOrdering.LabelKey(value.AccountName),
                        CertificationSummaryOrdering.LabelKey(value.ApplicationName),CertificationSummaryOrdering.LabelKey(value.AccessComparisonResult),value.EvidenceAvailable);
                }
                if(characters>8_388_608)
                { if(size==1) throw ReportReadBudget.Capacity(); size=Math.Max(1,size/2);continue; }
                await WritePersonQueryBatchAsync(table,output,ct);
                cursor=keys[^1].Ordinal;
            }
            catch(InvalidOperationException) when(budget.WindowExceeded&&size>1)
            { size=Math.Max(1,size/2); }
        }
    }
}
