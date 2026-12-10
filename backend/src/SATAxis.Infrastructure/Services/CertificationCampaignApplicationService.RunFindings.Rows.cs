using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task PrepareRunFindingRowsAsync(string table,PersonRunHeader header,PersonQueryTables contexts,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> scope,IReadOnlyList<CertificationEvidenceSourceResult> sources,CancellationToken ct,
        string? selectedItemsTable=null)
    {
        using var output=new DataTable();
        output.Columns.Add("Ordinal",typeof(long));
        foreach(var name in new[]{"Id","Body","Category"}) output.Columns.Add(name,typeof(string));
        output.Columns.Add("CategoryOrder",typeof(int));
        foreach(var name in new[]{"Criticality","CriticalityLabel"}) output.Columns.Add(name,typeof(string));
        output.Columns.Add("ApplicationId",typeof(Guid));output.Columns.Add("PersonId",typeof(Guid));
        output.Columns.Add("PersonLabel",typeof(string));output.Columns.Add("PersonEmployeeNumber",typeof(string));
        output.Columns.Add("StatusGroup",typeof(int));
        output.Columns.Add("SearchText",typeof(string));
        foreach(var name in new[]{"PersonOrder","ApplicationOrder","ResultOrder","RecommendationOrder","CriticalityOrder","StatusOrder"})
            output.Columns.Add(name,typeof(byte[]));
        foreach(var name in new[]{"CreatedOrder","UpdatedOrder","DueOrder"}) output.Columns.Add(name,typeof(long));
        long cursor=0;var size=64;
        while(true)
        {
            output.Clear();
            using var budget=ReportReadBudget.Begin();
            try
            {
                long[] ids;
                if(selectedItemsTable is null) ids=await(from deviation in _db.AccessDeviations.AsNoTracking()
                    join item in _db.CertificationItems.AsNoTracking() on deviation.CertificationItemId equals item.Id
                    where item.CertificationCampaignRunId==header.Id && deviation.Id>cursor
                    orderby deviation.Id select deviation.Id).Take(size).ToArrayAsync(ct);
                else
                {
                    var selected=new List<long>(size);
                    await using var command=PersonQueryCommand($"""
                        SELECT TOP(@size) d.Id FROM sataxis.AccessDeviation d JOIN {selectedItemsTable} i ON i.Id=d.CertificationItemId
                        WHERE i.IsFinding=1 AND d.IsDeleted=0 AND d.Id>@cursor ORDER BY d.Id;
                        """,("@size",size),("@cursor",cursor));
                    await using var reader=await ReportReadBudget.ExecuteReaderAsync(command,ct);
                    while(await reader.ReadAsync(ct)) selected.Add(reader.GetInt64(0));
                    ids=selected.ToArray();
                }
                if(ids.Length==0) break;
                var cases=await _db.AccessDeviations.AsNoTracking().Where(row=>ids.Contains(row.Id)).OrderBy(row=>row.Id).ToArrayAsync(ct);
                var source=await ReadRunProjectionSourceBatchAsync(header,cases.Select(row=>row.CertificationItemId!.Value).Distinct().ToArray(),
                    contexts,scope,sources,ct,cases);
                var views=CertificationRunItemViewProjector.ProjectDeviations(source);
                var byId=cases.ToDictionary(row=>row.PublicId,row=>row.Id);
                var kinds=source.Items.ToDictionary(item=>item.PublicId,item=>item.AccessKind);
                long characters=0;
                foreach(var view in views)
                {
                    var row=CertificationRunFindingPresenter.Project(view,kinds.GetValueOrDefault(view.ItemId));
                    var body=JsonSerializer.Serialize(row);
                    if(body.Length*2L>ReportReadBudget.RowBytes) throw ReportReadBudget.Capacity();
                    characters+=body.Length;
                    if(characters>8_388_608) break;
                    output.Rows.Add(byId[view.Id],view.Id.ToString("D"),body,row.Category,
                        row.Category=="access"?0:row.Category=="account"?1:2,
                        CertificationRunFindingPresenter.Criticality(view.Severity),row.CriticalityLabel,
                        (object?)view.BusinessApplicationPublicId??DBNull.Value,(object?)view.PersonPublicId??DBNull.Value,
                        view.PersonDisplayName,view.EmployeeNumber,CertificationRunFindingPresenter.StatusGroup(view.Status),row.SearchText,
                        CertificationSummaryOrdering.LabelKey($"{view.PersonDisplayName} {view.AccountName} {view.EmployeeNumber}"),
                        CertificationSummaryOrdering.LabelKey(row.ApplicationLabel),CertificationSummaryOrdering.LabelKey(row.ResultTitle),
                        CertificationSummaryOrdering.LabelKey(row.RecommendationLabel),CertificationSummaryOrdering.LabelKey(row.CriticalityLabel),
                        CertificationSummaryOrdering.LabelKey(row.StatusLabel),view.CreatedAt?.ToUnixTimeMilliseconds()??0,
                        view.UpdatedAt?.ToUnixTimeMilliseconds()??0,view.DueDate?.ToUnixTimeMilliseconds()??0);
                }
                if(characters>8_388_608)
                {
                    if(size==1) throw ReportReadBudget.Capacity();
                    size=Math.Max(1,size/2);continue;
                }
                await WritePersonQueryBatchAsync(table,output,ct);
                cursor=ids[^1];
            }
            catch(InvalidOperationException) when(budget.WindowExceeded&&size>1) { size=Math.Max(1,size/2); }
        }
    }
}
