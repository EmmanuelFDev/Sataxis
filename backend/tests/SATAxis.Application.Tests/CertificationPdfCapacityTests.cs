using System.Text.Json;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationPdfCapacityTests
{
    [Fact]
    public void RejectsLargeCoverageProductsBeforeBuildingTheirHierarchy()
    {
        var scope = JsonSerializer.Serialize(new { PersonContexts = Enumerable.Range(0, 1000).Select(id => new { PersonId = id }),
            TechnicalScopeApplications = Enumerable.Range(0, 1000).Select(id => new { BusinessApplicationId = id }) });
        var error = Assert.Throws<InvalidOperationException>(() => CertificationCampaignApplicationService.EnsurePdfScopeCapacity(scope));
        Assert.Contains("combinaciones", error.Message);
    }

    [Fact]
    public void CountsRepeatedWideContextsEvenWhenThereAreFewRootObjects()
    {
        var scope = JsonSerializer.Serialize(new { PersonContexts = Enumerable.Range(0, 10).Select(id => new { PersonId = id, Name = new string('x', 100_000) }),
            TechnicalScopeApplications = Enumerable.Range(0, 10).Select(id => new { BusinessApplicationId = id }) });
        Assert.Throws<InvalidOperationException>(() => CertificationCampaignApplicationService.EnsurePdfScopeCapacity(scope));
        CertificationCampaignApplicationService.EnsurePdfScopeCapacity("{}");
        CertificationCampaignApplicationService.EnsurePdfScopeCapacity("instantánea inválida");
    }
}
