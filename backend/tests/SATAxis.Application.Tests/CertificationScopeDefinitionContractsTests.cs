using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.AspNetCore.Http;
using SATAxis.Api.Diagnostics;
using SATAxis.Application.Certification;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationScopeDefinitionContractsTests
{
    [Fact]
    public void InvalidScopeReturnsItsFunctionalMessageAndCertificationCode()
    {
        var exception = Assert.Throws<ValidationException>(() => CertificationScopeDefinitionParser.Parse("{}"));
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/certificationworkbench/campaigns";
        var error = SataxisErrorCatalog.Resolve(context, exception, HttpStatusCode.InternalServerError);
        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal("CRT0000003E", error.Code);
        Assert.Equal("La definición de certificación está vacía.", error.UserMessage);
    }

    [Theory]
    [InlineData(CertificationScopeOrientations.OrganizationalToTechnical)]
    [InlineData(CertificationScopeOrientations.TechnicalToOrganizational)]
    public void AcceptsExclusionsAfterAnInclusionInEachSelection(string orientation)
    {
        var result = CertificationScopeDefinitionParser.Parse($$"""
            {
              "orientation": "{{orientation}}",
              "organizationalSelection": { "all": false, "dimensions": [
                { "type": "Company", "includedIds": ["{{Id(1)}}"] },
                { "type": "Position", "excludedIds": ["{{Id(2)}}"] }
              ] },
              "technicalSelection": { "all": false, "dimensions": [
                { "type": "TechnicalPlatform", "includedIds": ["{{Id(3)}}"] },
                { "type": "Application", "excludedIds": ["{{Id(4)}}"] }
              ] }
            }
            """);
        Assert.Empty(result.OrganizationalSelection.Dimensions![1].IncludedIds!);
        Assert.Equal([Id(2)], result.OrganizationalSelection.Dimensions[1].ExcludedIds);
        Assert.Empty(result.TechnicalSelection.Dimensions![1].IncludedIds!);
        Assert.Equal([Id(4)], result.TechnicalSelection.Dimensions[1].ExcludedIds);
    }

    [Theory]
    [InlineData("organizationalSelection", "Position", "Company", "Posición laboral")]
    [InlineData("technicalSelection", "Application", "TechnicalPlatform", "Aplicación")]
    [InlineData("technicalSelection", "Connector", "Application", "Conector")]
    public void RejectsExclusionsBeforeTheFirstInclusion(string selection, string excludedType, string includedType, string label)
    {
        var other = selection == "organizationalSelection" ? "technicalSelection" : "organizationalSelection";
        var error = Assert.Throws<ValidationException>(() => CertificationScopeDefinitionParser.Parse($$"""
            {
              "orientation": "OrganizationalToTechnical",
              "{{selection}}": { "all": false, "dimensions": [
                { "type": "{{excludedType}}", "excludedIds": ["{{Id(1)}}"] },
                { "type": "{{includedType}}", "includedIds": ["{{Id(2)}}"] }
              ] },
              "{{other}}": { "all": true, "dimensions": [] }
            }
            """));
        Assert.Contains("incluí elementos en una dimensión anterior o en la actual", error.Message);
        Assert.StartsWith($"Para excluir en la dimensión '{label}'", error.Message);
    }

    private static Guid Id(int value)
    {
        return Guid.Parse($"00000000-0000-0000-0000-{value:D12}");
    }

    [Fact]
    public void ParsesSeparatedSelectionsAndNormalizesValues()
    {
        var result = CertificationScopeDefinitionParser.Parse($$"""
            {
              "orientation": "OrganizationalToTechnical",
              "organizationalSelection": {
                "all": false,
                "dimensions": [
                  {
                    "type": "Posicion",
                    "includedIds": ["{{Id(15)}}", "{{Id(15)}}", "{{Id(16)}}"],
                    "excludedIds": ["{{Id(18)}}"]
                  },
                  {
                    "type": "UnidadOrganizativa",
                    "includedIds": ["{{Id(4)}}"],
                    "includeDescendants": true
                  }
                ]
              },
              "technicalSelection": {
                "all": false,
                "dimensions": [
                  {
                    "type": "PlataformaTecnica",
                    "includedIds": ["{{Id(2)}}"]
                  },
                  {
                    "type": "Aplicacion",
                    "includedIds": ["{{Id(9)}}", "{{Id(9)}}"],
                    "excludedIds": ["{{Id(12)}}"]
                  }
                ]
              }
            }
            """);

        Assert.Equal(CertificationScopeOrientations.OrganizationalToTechnical, result.Orientation);
        Assert.Equal(new[] { "Position", "OrganizationUnit" }, result.OrganizationalSelection.Dimensions!.Select(x => x.Type));
        Assert.Equal(new[] { Id(15), Id(16) }, result.OrganizationalSelection.Dimensions![0].IncludedIds);
        Assert.Equal(new[] { Id(18) }, result.OrganizationalSelection.Dimensions[0].ExcludedIds);
        Assert.True(result.OrganizationalSelection.Dimensions[1].IncludeDescendants);
        Assert.Equal(new[] { "TechnicalPlatform", "Application" }, result.TechnicalSelection.Dimensions!.Select(x => x.Type));
        Assert.Equal(new[] { Id(9) }, result.TechnicalSelection.Dimensions![1].IncludedIds);
        Assert.Equal(new[] { Id(12) }, result.TechnicalSelection.Dimensions[1].ExcludedIds);
    }

    [Theory]
    [InlineData("OrganizationalToTechnical")]
    [InlineData("TechnicalToOrganizational")]
    public void AcceptsBothOrientationsWithoutChangingTheTwoSelections(string orientation)
    {
        var result = CertificationScopeDefinitionParser.Parse($$"""
            {
              "orientation": "{{orientation}}",
              "organizationalSelection": {
                "all": false,
                "dimensions": [{ "type": "Person", "includedIds": ["{{Id(5)}}"] }]
              },
              "technicalSelection": {
                "all": false,
                "dimensions": [{ "type": "TechnicalPermission", "includedIds": ["{{Id(8)}}"] }]
              }
            }
            """);

        Assert.Equal(orientation, result.Orientation);
        Assert.Equal(new[] { Id(5) }, Assert.Single(result.OrganizationalSelection.Dimensions!).IncludedIds);
        Assert.Equal(new[] { Id(8) }, Assert.Single(result.TechnicalSelection.Dimensions!).IncludedIds);
    }

    [Fact]
    public void AcceptsTodosOnlyWhenItIsExplicit()
    {
        var result = CertificationScopeDefinitionParser.Parse($$"""
            {
              "orientation": "OrganizationalToTechnical",
              "organizationalSelection": { "all": true, "dimensions": [] },
              "technicalSelection": {
                "all": false,
                "dimensions": [{ "type": "Application", "includedIds": ["{{Id(3)}}"] }]
              }
            }
            """);

        Assert.True(result.OrganizationalSelection.All);
        Assert.Empty(result.OrganizationalSelection.Dimensions!);
    }

    [Fact]
    public void AllowsExplicitTodosWithTypedExclusions()
    {
        var result = CertificationScopeDefinitionParser.Parse($$"""
            {
              "orientation": "TechnicalToOrganizational",
              "organizationalSelection": {
                "all": true,
                "dimensions": [{ "type": "Person", "includedIds": [], "excludedIds": ["{{Id(8)}}", "{{Id(8)}}", "{{Id(9)}}"] }]
              },
              "technicalSelection": {
                "all": true,
                "dimensions": [{ "type": "Application", "excludedIds": ["{{Id(3)}}"] }]
              }
            }
            """);

        var organizationalExclusion = Assert.Single(result.OrganizationalSelection.Dimensions!);
        Assert.Empty(organizationalExclusion.IncludedIds!);
        Assert.Equal(new[] { Id(8), Id(9) }, organizationalExclusion.ExcludedIds);
        var technicalExclusion = Assert.Single(result.TechnicalSelection.Dimensions!);
        Assert.Empty(technicalExclusion.IncludedIds!);
        Assert.Equal(new[] { Id(3) }, technicalExclusion.ExcludedIds);
    }

    [Fact]
    public void RejectsAnEmptySelectionBecauseItDoesNotMeanTodos()
    {
        var error = Assert.Throws<ValidationException>(() => CertificationScopeDefinitionParser.Parse($$"""
            {
              "orientation": "OrganizationalToTechnical",
              "organizationalSelection": { "all": false, "dimensions": [] },
              "technicalSelection": {
                "all": false,
                "dimensions": [{ "type": "Application", "includedIds": ["{{Id(3)}}"] }]
              }
            }
            """));

        Assert.Contains("vacía no significa Todos", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsCostCenter()
    {
        var error = Assert.Throws<ValidationException>(() => CertificationScopeDefinitionParser.Parse($$"""
            {
              "orientation": "OrganizationalToTechnical",
              "organizationalSelection": {
                "all": false,
                "dimensions": [{ "type": "CostCenter", "includedIds": ["{{Id(7)}}"] }]
              },
              "technicalSelection": {
                "all": false,
                "dimensions": [{ "type": "Application", "includedIds": ["{{Id(3)}}"] }]
              }
            }
            """));

        Assert.Contains("Centro de Costos", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsTechnicalDimensionsInTheOrganizationalSelection()
    {
        var error = Assert.Throws<ValidationException>(() => CertificationScopeDefinitionParser.Parse($$"""
            {
              "orientation": "OrganizationalToTechnical",
              "organizationalSelection": {
                "all": false,
                "dimensions": [{ "type": "TechnicalPlatform", "includedIds": ["{{Id(2)}}"] }]
              },
              "technicalSelection": {
                "all": false,
                "dimensions": [{ "type": "Application", "includedIds": ["{{Id(3)}}"] }]
              }
            }
            """));

        Assert.Contains("no pertenece a la selección organizativa", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsOrganizationalDimensionsInTheTechnicalSelection()
    {
        var error = Assert.Throws<ValidationException>(() => CertificationScopeDefinitionParser.Parse($$"""
            {
              "orientation": "TechnicalToOrganizational",
              "organizationalSelection": {
                "all": false,
                "dimensions": [{ "type": "Guild", "includedIds": ["{{Id(2)}}"] }]
              },
              "technicalSelection": {
                "all": false,
                "dimensions": [{ "type": "Person", "includedIds": ["{{Id(3)}}"] }]
              }
            }
            """));

        Assert.Contains("no pertenece a la selección técnica", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsRepeatedDimensionTypesInsteadOfGivingThemAmbiguousMeaning()
    {
        var error = Assert.Throws<ValidationException>(() => CertificationScopeDefinitionParser.Parse($$"""
            {
              "orientation": "OrganizationalToTechnical",
              "organizationalSelection": {
                "all": false,
                "dimensions": [
                  { "type": "Position", "includedIds": ["{{Id(2)}}"] },
                  { "type": "Posicion", "includedIds": ["{{Id(3)}}"] }
                ]
              },
              "technicalSelection": {
                "all": false,
                "dimensions": [{ "type": "Application", "includedIds": ["{{Id(4)}}"] }]
              }
            }
            """));

        Assert.Contains("está repetida", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsDescendantsOutsideOrganizationUnit()
    {
        var error = Assert.Throws<ValidationException>(() => CertificationScopeDefinitionParser.Parse($$"""
            {
              "orientation": "OrganizationalToTechnical",
              "organizationalSelection": {
                "all": false,
                "dimensions": [
                  { "type": "Position", "includedIds": ["{{Id(2)}}"], "includeDescendants": true }
                ]
              },
              "technicalSelection": {
                "all": false,
                "dimensions": [{ "type": "Application", "includedIds": ["{{Id(4)}}"] }]
              }
            }
            """));

        Assert.Contains("sólo se admite para la dimensión Unidad organizativa", error.Message, StringComparison.Ordinal);
    }
}
