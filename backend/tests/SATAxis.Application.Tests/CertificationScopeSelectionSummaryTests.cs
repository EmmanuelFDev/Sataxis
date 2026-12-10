using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Lookups;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationScopeSelectionSummaryTests
{
    [Fact]
    public async Task ExplicitPlatformsRemainExplicitWithoutExpandingApplicationsOrPeople()
    {
        var ad = Guid.NewGuid();
        var sql = Guid.NewGuid();
        var resolver = new SelectedNamesResolver(new Dictionary<Guid, string> { [ad] = "Windows AD", [sql] = "SQL Server" });
        var definition = Definition(true, [], false, [new("TechnicalPlatform", [ad, sql])]);

        var result = await CertificationScopeSelectionSummaryBuilder.BuildAsync(definition, resolver, true);

        Assert.Equal(new[] { "Todas las identidades activas" }, result.PersonPopulation);
        Assert.Equal(new[] { "Plataformas: Windows AD, SQL Server" }, result.SystemBoundary);
        Assert.False(result.UsesCurrentNames);
        var request = Assert.Single(resolver.Requests);
        Assert.Equal("TechnicalPlatform", request.Type);
        Assert.Equal(new[] { ad, sql }, request.Ids);
    }

    [Fact]
    public async Task GlobalSelectionsPreserveExclusionsAndDescendants()
    {
        var branch = Guid.NewGuid();
        var permission = Guid.NewGuid();
        var resolver = new SelectedNamesResolver(new Dictionary<Guid, string> { [branch] = "Sucursal 1", [permission] = "Administración" });
        var definition = Definition(true, [new("OrganizationUnit", [], [branch], true)],
            true, [new("TechnicalPermission", [], [permission])]);

        var result = await CertificationScopeSelectionSummaryBuilder.BuildAsync(definition, resolver, true);

        Assert.Equal(new[] { "Todas las identidades activas", "Excluir unidades organizativas: Sucursal 1 (incluye descendientes)" }, result.PersonPopulation);
        Assert.Equal(new[] { "Todo el catálogo técnico activo", "Excluir permisos técnicos: Administración" }, result.SystemBoundary);
    }

    [Fact]
    public async Task SnapshotWithoutSavedNamesUsesOnlyItsOriginalSelectionAndDoesNotRewriteIt()
    {
        var branch = Guid.NewGuid();
        var resolver = new SelectedNamesResolver(new Dictionary<Guid, string> { [branch] = "Sucursal 2" });
        var json = JsonSerializer.Serialize(new
        {
            scopeDefinition = Definition(false, [new("OrganizationUnit", [branch], IncludeDescendants: true)], true, []),
            personIds = new[] { 1, 2, 3 },
            technicalScopeApplications = new[] { new { ApplicationName = "Aplicación derivada" } }
        });

        var result = await CertificationScopeSelectionSummaryBuilder.ReadAsync(json, resolver);

        Assert.NotNull(result);
        Assert.Equal(new[] { "Unidades organizativas: Sucursal 2 (incluye descendientes)" }, result.PersonPopulation);
        Assert.Equal(new[] { "Todo el catálogo técnico activo" }, result.SystemBoundary);
        Assert.True(result.UsesCurrentNames);
        Assert.Equal(branch, Assert.Single(Assert.Single(resolver.Requests).Ids));
    }

    [Fact]
    public async Task FrozenNamesRemainHistoricalWithoutConsultingTheCurrentCatalog()
    {
        var summary = new CertificationScopeSelectionSummary(["Empresas: Empresa histórica"], ["Aplicaciones: Aplicación histórica"]);
        var json = JsonSerializer.Serialize(new { selectionSummary = summary });
        var resolver = new SelectedNamesResolver(new Dictionary<Guid, string>());

        var result = await CertificationScopeSelectionSummaryBuilder.ReadAsync(json, resolver);

        Assert.NotNull(result);
        Assert.Equal(summary.PersonPopulation, result.PersonPopulation);
        Assert.Equal(summary.SystemBoundary, result.SystemBoundary);
        Assert.False(result.UsesCurrentNames);
        Assert.Empty(resolver.Requests);
    }

    [Fact]
    public async Task MissingNamesRemainExplicitWithoutDiscardingSelectedElements()
    {
        var definition = Definition(true, [], false, [new("TechnicalPlatform", [Guid.NewGuid(), Guid.NewGuid()])]);

        var result = await CertificationScopeSelectionSummaryBuilder.BuildAsync(definition, null, false);

        Assert.Equal(new[] { "Plataformas: 2 elementos seleccionados sin nombre disponible" }, result.SystemBoundary);
        Assert.False(result.UsesCurrentNames);
    }

    [Fact]
    public async Task MissingOriginalSelectionDoesNotImplyAllPeopleOrAllSystems()
    {
        Assert.Null(await CertificationScopeSelectionSummaryBuilder.ReadAsync("{}", null));
    }

    private static CertificationScopeDefinition Definition(bool allPeople,
        IReadOnlyList<CertificationOrganizationalDimension> population, bool allTechnical,
        IReadOnlyList<CertificationTechnicalDimension> boundary) => new("OrganizationalToTechnical",
            new(allPeople, population), new(allTechnical, boundary));

    private sealed class SelectedNamesResolver(IReadOnlyDictionary<Guid, string> names) : ICertificationScopeResolver
    {
        public List<(string Type, IReadOnlyList<Guid> Ids)> Requests { get; } = [];

        public Task<IReadOnlyList<EnterpriseLookupItem>> GetOptionsByIdsAsync(string type,
            IReadOnlyList<Guid>? ids, CancellationToken cancellationToken = default)
        {
            Requests.Add((type, ids ?? []));
            return Task.FromResult<IReadOnlyList<EnterpriseLookupItem>>((ids ?? []).Where(names.ContainsKey)
                .Select(id => new EnterpriseLookupItem(0, id, "", names[id], "", "", "Active", type, null, null, null, null)).ToArray());
        }

        public Task<PagedResult<EnterpriseLookupItem>> SearchOptionsAsync(CertificationScopeOptionsRequest request,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<CertificationResolvedScope> ResolveAsync(IReadOnlyList<CertificationScopeDimension>? dimensions,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<CertificationResolvedDefinitionScope> ResolveDefinitionAsync(CertificationScopeDefinition definition,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
