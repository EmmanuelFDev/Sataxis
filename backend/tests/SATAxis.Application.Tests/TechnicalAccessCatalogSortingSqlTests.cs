using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.LaborRoles;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class TechnicalAccessCatalogSortingSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CatalogSortsEveryColumnBeforePagingThroughHttp()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        string[] names = ["Zeta", "Beta", "Gamma", "Alpha", "Delta"];
        string[] levels = ["Low", "Critical", "Medium", "High", "None"];
        string[] statuses = ["Inactive", "Pending", "Active", "Inactive", "Active"];
        int[] platforms = [4, 1, 3, 5, 2], applications = [3, 4, 2, 1, 5], connectors = [2, 5, 1, 4, 3];
        await using (var db = fixture.CreateContext())
        {
            for (var index = 0; index < names.Length * 3; index++)
            {
                var sample = index % names.Length;
                var platform = new TechnicalPlatform { Code = $"P{index}", Name = $"Plataforma {platforms[sample]}" };
                var application = new BusinessApplication { Code = $"A{index}", Name = $"Aplicación {applications[sample]}" };
                db.AddRange(platform, application);
                await db.SaveChangesAsync();
                var connection = new TechnicalConnection
                {
                    Code = $"C{index}", Name = $"Conexión {index}", TechnicalPlatformId = platform.Id,
                    Type = TechnicalConnectionTypes.SqlServer,
                };
                db.Add(connection);
                await db.SaveChangesAsync();
                var connector = new Connector
                {
                    Code = $"K{index}", Name = $"Conector {connectors[sample]}", TechnicalConnectionId = connection.Id,
                };
                db.Add(connector);
                await db.SaveChangesAsync();
                var resource = new TechnicalAccessResource
                {
                    Code = $"X{index}", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
                    ExternalReference = $"GRUPO_FICTICIO_{index}", ExternalReferenceType = "SamAccountName",
                    BusinessApplicationId = application.Id, TechnicalConnectionId = connection.Id,
                };
                db.AddRange(resource, new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
                await db.SaveChangesAsync();
                db.AddRange(
                    new TechnicalRole { MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Code = $"R{index}", Name = names[sample], Criticality = levels[sample], Status = statuses[sample],
                        BusinessApplicationId = application.Id, ConnectorId = connector.Id },
                    new TechnicalPermission { Code = $"T{index}", Name = names[sample], Criticality = levels[sample], Status = statuses[sample],
                        BusinessApplicationId = application.Id, ConnectorId = connector.Id,
                        TechnicalAccessResourceId = resource.Id, Action = "AdGroupMembership" });
                await db.SaveChangesAsync();
            }
        }
        await fixture.StartAsync(provider => new TechnicalAccessCatalogController(
            new TechnicalAccessCatalogService(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        (string Field, int[] Asc, int[] Desc)[] cases =
        [
            ("name", [3, 1, 4, 2, 0], [0, 2, 4, 1, 3]),
            ("technicalPlatformName", [1, 4, 2, 0, 3], [3, 0, 2, 4, 1]),
            ("applicationName", [3, 2, 0, 1, 4], [4, 1, 0, 2, 3]),
            ("connectorName", [2, 0, 4, 3, 1], [1, 3, 4, 0, 2]),
            // Orden alfabético de Alta, Baja, Crítica, Media, Ninguna.
            ("criticality", [3, 0, 1, 2, 4], [4, 2, 1, 0, 3]),
            // Desempate por nombre ascendente dentro del mismo estado.
            ("status", [4, 2, 3, 0, 1], [1, 3, 0, 4, 2]),
        ];
        foreach (var kind in new[] { "technicalroles", "technicalpermissions" })
        {
            var route = $"/api/technicalaccesscatalog/{kind}?includeInactive=true";
            var catalog = await fixture.Client.GetFromJsonAsync<TechnicalAccessCatalogPage>($"{route}&pageSize=30");
            Assert.NotNull(catalog);
            var selected = catalog.Items.Where(item => item.Name is "Alpha" or "Zeta").ToArray();
            var byIds = await fixture.Client.GetFromJsonAsync<TechnicalAccessCatalogItem[]>(
                $"/api/technicalaccesscatalog/{kind}/byids?ids={selected[0].Id}");
            var expectedAction = kind == "technicalpermissions" ? "AdGroupMembership" : null;
            Assert.Equal(expectedAction, selected[0].Action);
            Assert.Equal(expectedAction, Assert.Single(byIds!).Action);
            var selectedIds = selected.Select(item => item.Id).Append(selected[0].Id)
                .Concat(Enumerable.Range(0, 1000).Select(_ => Guid.NewGuid())).ToArray();
            var filteredResponse = await fixture.Client.PostAsJsonAsync(
                $"{route}&search=Zeta&pageSize=1", selectedIds);
            filteredResponse.EnsureSuccessStatusCode();
            var filtered = await filteredResponse.Content.ReadFromJsonAsync<TechnicalAccessCatalogPage>();
            Assert.NotNull(filtered);
            Assert.Equal(3, filtered.Total);
            Assert.Equal(3, filtered.SelectedTotal);
            var scopedResponse = await fixture.Client.PostAsJsonAsync(
                $"{route}&businessApplicationId={selected[0].BusinessApplicationPublicId}", selectedIds);
            scopedResponse.EnsureSuccessStatusCode();
            var scoped = await scopedResponse.Content.ReadFromJsonAsync<TechnicalAccessCatalogPage>();
            Assert.NotNull(scoped);
            Assert.Equal(1, scoped.Total);
            Assert.Equal(1, scoped.SelectedTotal);
            foreach (var (field, asc, desc) in cases)
            foreach (var direction in new[] { "asc", "desc" })
            {
                var actual = new List<string>();
                for (var page = 1; page <= 2; page++)
                {
                    var result = await fixture.Client.GetFromJsonAsync<TechnicalAccessCatalogPage>(
                        $"{route}&sortBy={field}&sortDir={direction}&page={page}&pageSize=10");
                    Assert.NotNull(result);
                    Assert.Equal(15, result.Total);
                    Assert.Equal(page == 1 ? 10 : 5, result.Items.Count);
                    actual.AddRange(result.Items.Select(item => item.Name));
                }
                Assert.Equal((direction == "asc" ? asc : desc).SelectMany(index => Enumerable.Repeat(names[index], 3)), actual);
            }
            foreach (var suffix in new[] { "", "&sortBy=campoNoAdmitido&sortDir=valorNoAdmitido" })
            {
                var result = await fixture.Client.GetFromJsonAsync<TechnicalAccessCatalogPage>($"{route}{suffix}&pageSize=10");
                Assert.Equal(new[] { "Alpha", "Beta", "Delta", "Gamma", "Zeta" }.SelectMany(name => Enumerable.Repeat(name, 3)).Take(10), result!.Items.Select(item => item.Name));
            }
        }
    }
}
