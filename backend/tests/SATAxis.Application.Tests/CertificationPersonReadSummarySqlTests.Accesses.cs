using System.Globalization;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationPersonReadSummarySqlTests
{
    private static async Task AssertAccessPagesAsync(CertificationCampaignApplicationService service,Guid run,Guid person,
        CertificationPersonAccessDetail nominal,CertificationHierarchyPersonAccessDetail branch)
    {
        var first=await service.GetPersonAccessPageAsync(run,person,new(PageSize:100));Assert.NotNull(first);
        Assert.Equal(nominal.Accesses.Count,first.Total);Assert.Equal(100,first.Items.Count);
        Assert.Equal(nominal.Accesses.Take(100).Select(value=>value.CanonicalKey),first.Items.Select(value=>value.Key));
        Assert.Equal(JsonSerializer.Serialize(nominal.Accesses.Take(100)),JsonSerializer.Serialize(first.Items.Select(value=>value.Evaluation)));
        var last=await service.GetPersonAccessPageAsync(run,person,new(Page:99,PageSize:100));Assert.NotNull(last);
        Assert.Equal(2,last.Page);Assert.Equal(nominal.Accesses.Skip(100).Select(value=>value.CanonicalKey),last.Items.Select(value=>value.Key));
        var comparer=StringComparer.Create(CultureInfo.GetCultureInfo("es-AR"),CompareOptions.IgnoreCase|CompareOptions.IgnoreNonSpace);
        var expected=nominal.Accesses.OrderByDescending(value=>string.IsNullOrWhiteSpace(value.AccessDisplayName)?value.AccessCode:value.AccessDisplayName,comparer)
            .ThenByDescending(value=>value.AccessCode,comparer).ThenBy(value=>value.CanonicalKey,comparer).Skip(20).Take(20);
        var sorted=await service.GetPersonAccessPageAsync(run,person,new(Page:2,PageSize:20,SortBy:"access",SortDir:"desc"));
        Assert.Equal(expected.Select(value=>value.CanonicalKey),sorted!.Items.Select(value=>value.Key));
        var finding=await service.GetPersonAccessPageAsync(run,person,new(ResultFilter:"deviation",SortBy:"comparison"));
        Assert.Equal(nominal.Accesses.Where(value=>value.AccessComparisonResult is "Missing" or "Excess" or "Forbidden" or "Orphan")
            .Select(value=>value.CanonicalKey),finding!.Items.Select(value=>value.Key));
        var accent=await service.GetPersonAccessPageAsync(run,person,new(Search:"árbol"));
        Assert.Single(accent!.Items);Assert.Equal("Árbol 2",accent.Items[0].Evaluation.AccessDisplayName);
        var noAccent=await service.GetPersonAccessPageAsync(run,person,new(Search:"arbol"));
        Assert.Single(noAccent!.Items);Assert.Equal("arbol 10",noAccent.Items[0].Evaluation.AccessDisplayName);
        var empty=await service.GetPersonAccessPageAsync(run,person,new(Search:"no existe este acceso"));
        Assert.Empty(empty!.Items);Assert.Equal(0,empty.Total);Assert.Equal(nominal.Accesses.Count,empty.UnfilteredTotal);
        var scoped=await service.GetPersonAccessPageAsync(run,person,new(PageSize:100),branch.NodeKey);
        Assert.Equal(branch.Accesses.Count,scoped!.Total);
        Assert.Equal(branch.Accesses.Select(value=>value.Key),scoped.Items.Select(value=>value.Key));
        Assert.Equal(branch.Accesses.Select(value=>value.IncidentId),scoped.Items.Select(value=>value.Evaluation.IncidentId));
        Assert.Equal(branch.Accesses.Select(value=>value.EvaluationExplanation),scoped.Items.Select(value=>value.Evaluation.EvaluationExplanation));
        Assert.All(scoped.Items,value=>Assert.Equal("Aplicación A histórica",value.Evaluation.ApplicationName));
        var missingCases=await service.GetPersonFindingsPageAsync(run,person,new(Grouping:"none"));
        Assert.Equal(nominal.AccessDeviations.Count,missingCases!.Total);
        Assert.Equal(nominal.AccessDeviations.Select(value=>value.Id),missingCases.Items.Select(value=>value.Deviation.Id));
        var scopedCases=await service.GetPersonFindingsPageAsync(run,person,new(Grouping:"none"),branch.NodeKey);
        Assert.Equal(branch.AccessDeviations.Count,scopedCases!.Total);
        var incidents=await service.GetPersonIncidentsPageAsync(run,person,new(PageSize:100));
        Assert.Equal(JsonSerializer.Serialize(nominal.Incidents),JsonSerializer.Serialize(incidents!.Items));
        var branchIncidents=await service.GetPersonIncidentsPageAsync(run,person,new(PageSize:100),branch.NodeKey);
        Assert.Equal(JsonSerializer.Serialize(branch.Incidents),JsonSerializer.Serialize(branchIncidents!.Items));
        var firstIncident=nominal.Incidents!.Last();
        var focus=await service.GetPersonIncidentsPageAsync(run,person,new(PageSize:1,SelectedIncidentId:firstIncident.Id));
        Assert.Equal(firstIncident.Id,focus!.Items.Single().Id);
        var noIncidents=await service.GetPersonIncidentsPageAsync(run,person,new(Search:"texto ausente de incidencias"));
        Assert.Equal(0,noIncidents!.Total);Assert.Equal(nominal.Incidents!.Count,noIncidents.UnfilteredTotal);
        Assert.Null(await service.GetPersonAccessPageAsync(run,person,new(),"rama inválida"));
        await Assert.ThrowsAsync<ArgumentException>(()=>service.GetPersonAccessPageAsync(run,person,new(ResultFilter:"otro")));
    }
}
