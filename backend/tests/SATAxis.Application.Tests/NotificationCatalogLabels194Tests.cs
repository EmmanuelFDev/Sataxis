using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class NotificationCatalogLabels194Tests
{
    public static IEnumerable<object[]> CatalogTypes() => CatalogModelNotice.ResourceTypes.Select(type => new object[] { type });

    [Theory, MemberData(nameof(CatalogTypes))]
    public void EveryDeclaredCatalogHasAPublicResourceType(string type)
    {
        var notice = new NotificationOccurrence { ResourceType = type, Title = "Hecho histórico", Reference = "Nombre conservado" };
        var summary = CatalogModelNotice.Summary(notice);
        var fact = Assert.Single(summary.Facts);
        Assert.Equal("Tipo de recurso", fact.Label);
        Assert.NotEqual("Operación", fact.Value);
        Assert.NotEqual(type, fact.Value);
        Assert.Equal("Hecho histórico", summary.Operation);
        Assert.Equal("Nombre conservado", summary.Resource);
        Assert.Null(summary.PrimaryResource);
    }

    [Theory]
    [InlineData(nameof(CertificationCampaign), "Campaña de Certificación")]
    [InlineData(nameof(PersonAgileRoleAssignment), "Asignación Agile")]
    public void LabelsDoNotDependOnTheEventPhaseOrEnableNavigation(string type, string expected)
    {
        foreach (var kind in new[] { "ProcessStarted", "ProcessResult", "ProcessControl", "ProcessAttention" })
        {
            var notice = new NotificationOccurrence { ResourceType = type, Kind = kind, ContextJson = "Evidencia conservada" };
            Assert.Equal(expected, Assert.Single(CatalogModelNotice.Summary(notice).Facts).Value);
            Assert.Equal("Evidencia conservada", notice.ContextJson);
        }
    }
}
