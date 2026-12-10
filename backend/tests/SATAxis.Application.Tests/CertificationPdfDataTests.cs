using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationPdfDataTests
{
    [LiveSqlServerFact,Trait("Category","LiveSqlServer")]
    public async Task ExportReadsEntireFrozenPopulationAndHierarchyAndPreservesCompanyBoundary()
    {
        await using var fixture=new PartialUpdateSqlFixture();await fixture.InitializeAsync();
        await using var db=fixture.CreateContext();
        var company = new Company { Code = "PDF", Name = "Empresa PDF" };
        var otherCompany=new Company{Code="PDF-OTHER",Name="Empresa fuera del alcance"};
        db.AddRange(company,otherCompany); await db.SaveChangesAsync();
        var people = Enumerable.Range(1, 125).Select(index => new Person
        { CompanyId = company.Id, FirstName = $"Nombre actual {index}", LastName = "PDF", EmployeeNumber = $"PDF-{index}" }).ToArray();
        db.Persons.AddRange(people); await db.SaveChangesAsync();
        var user = new SysUser { Username = "pdf-reader", PersonId = people[0].Id, IsActive = true };
        var campaign = new CertificationCampaign { Code = "PDF", Name = "Todo PDF", CompanyId = company.Id };
        db.AddRange(user, campaign); await db.SaveChangesAsync();
        var at = new DateTimeOffset(2026, 10, 7, 15, 0, 0, TimeSpan.Zero);
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "PDF-1",
            Status = "Completed", StartedAt = at, FinishedAt = at.AddMinutes(1), EvidenceSourcesJson = "[]",
            ScopeSnapshotJson = JsonSerializer.Serialize(new {
                personContextsCapturedAt = at,
                personContexts = people.Select((person, index) => new CertificationPersonContextSnapshot(
                    person.Id, person.PublicId, company.Id, $"Nombre histórico {index + 1}", person.EmployeeNumber, at, [], [], [])),
                technicalScopeApplications = new[] { new CertificationHierarchyTechnicalApplication(1, "AD", "Plataforma histórica", 1, "APP", "Aplicación histórica", []) }
            }) };
        db.CertificationCampaignRuns.Add(run); await db.SaveChangesAsync();
        var service = new CertificationCampaignApplicationService(db, new CertificationEvaluationEngine(), null!, null!, null!, new Reader(user.PublicId));
        var data = Assert.IsType<CertificationRunPdfData>(await service.GetPdfDataAsync(run.PublicId));
        Assert.Equal(125, data.People.Count);
        Assert.Equal("Nombre histórico 1", data.People[0].PersonResult.Person.PersonName);
        Assert.All(data.People, person => Assert.True(person.PersonResult.HistoricalContextAvailable));
        Assert.False(data.IncludesDiscovery); Assert.Empty(data.Discovery);
        var visibleKeys = new HashSet<string>();
        var parents = new Queue<string>(); parents.Enqueue("");
        while (parents.TryDequeue(out var parent))
        {
            for (var page = 1; ; page++)
            {
                var interactive = (await service.GetHierarchyAsync(run.PublicId, new CertificationHierarchyQuery(parent, page, 100)))!;
                foreach (var node in interactive.Items)
                { Assert.True(visibleKeys.Add(node.Key)); if (node.HasChildren) parents.Enqueue(node.Key); }
                if (page * interactive.PageSize >= interactive.TotalCount) break;
            }
        }
        Assert.Equal(visibleKeys.Order(), data.Hierarchy.Select(row => row.Node.Key).Order());
        Assert.Contains(data.Hierarchy, row => row.Path.Contains("Aplicación histórica"));
        campaign.CompanyId = otherCompany.Id; await db.SaveChangesAsync();
        Assert.Null(await service.GetPdfDataAsync(run.PublicId));
        campaign.CompanyId = company.Id; run.Status = "Running"; run.FinishedAt = null; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetPdfDataAsync(run.PublicId));
    }
    private sealed class Reader(Guid id) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => id;
        public string Username => "pdf-reader";
        public IReadOnlyList<string> Roles => [SysRoleCodes.Auditor];
        public string IpAddress => ""; public string UserAgent => ""; public string CorrelationId => ""; public string RequestPath => ""; public string HttpMethod => "";
    }
}
