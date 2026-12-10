using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class ReportRunPresentationCatalogTests
{
    [Fact]
    public void Resolve_SeparatesReportNameFromSubjectEntity()
    {
        var presentation = ReportRunPresentationCatalog.Resolve("LIST_AGILE_SQUADS");

        Assert.Equal("Listado de Squads", presentation.ReportName);
        Assert.Equal("AgileSquad", presentation.EntityType);
        Assert.Equal("Squad", presentation.EntityLabel);
    }

    [Fact]
    public void EntityOptions_ExposeEachEntityTypeOnlyOnce()
    {
        var options = ReportRunPresentationCatalog.EntityOptions;

        Assert.Equal(
            options.Count,
            options.Select(option => option.EntityType).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains(options, option => option.EntityType == "BusinessApplication" && option.EntityLabel == "Aplicación");
    }
}
