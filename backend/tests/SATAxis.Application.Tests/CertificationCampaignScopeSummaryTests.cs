using System.Reflection;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationCampaignScopeSummaryTests
{
    [Fact]
    public void ModernScopeDefinitionDoesNotExposeRequestMetadataAsScope()
    {
        var payload = JsonSerializer.Serialize(new
        {
            requestId = Guid.NewGuid(),
            scopeDefinition = new
            {
                orientation = CertificationScopeOrientations.OrganizationalToTechnical,
                organizationalSelection = new { all = true, dimensions = Array.Empty<object>() },
                technicalSelection = new { all = true, dimensions = Array.Empty<object>() }
            },
            campaignName = "Certificación multidimensional de accesos"
        });

        var summary = DescribeScope(payload, CertificationScopeOrientations.OrganizationalToTechnical);

        Assert.Equal(CertificationScopeOrientations.OrganizationalToTechnical, summary.Type);
        Assert.Equal("Todas las Identidades → Todos los elementos técnicos", summary.Name);
    }

    [Fact]
    public void LegacyExplicitScopeDescriptionRemainsSupported()
    {
        var payload = JsonSerializer.Serialize(new
        {
            scopeType = "Application",
            scopeName = "Gestión Comercial"
        });

        var summary = DescribeScope(payload, "ByApplication");

        Assert.Equal("Application", summary.Type);
        Assert.Equal("Gestión Comercial", summary.Name);
    }

    private static (string Type, string Name) DescribeScope(
        string json,
        string campaignType
    )
    {
        var method = typeof(CertificationCampaignApplicationService).GetMethod(
            "DescribeScope",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("No se encontró el descriptor de alcance de campañas.");
        return ((string Type, string Name))method.Invoke(null, new object?[] { json, campaignType })!;
    }
}
