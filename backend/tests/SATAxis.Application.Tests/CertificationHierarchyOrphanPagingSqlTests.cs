using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationHierarchyOrphanPagingSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task PagesConsolidateAccountsAcrossWindowsWithHistoricalLabelsAndExcludePersonBodies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var campaign = new CertificationCampaign { Code = "ORPHAN-PAGE", Name = "Cuentas por página" };
        var platform = new TechnicalPlatform { Code = "ORPHAN-PL", Name = "Plataforma actual" };
        var app = new BusinessApplication { Code = "ORPHAN-APP", Name = "Aplicación actual" };
        var excludedApp = new BusinessApplication { Code = "ORPHAN-OUT", Name = "Aplicación fuera del alcance" };
        var person = new Person { EmployeeNumber = "ORPHAN-P", FirstName = "Persona ajena al panel" };
        setup.AddRange(campaign, platform, app, excludedApp, person); await setup.SaveChangesAsync();
        var accounts = Enumerable.Range(0, 125).Select(index => new Account
        {
            Username = (index % 3 == 0 ? "áccount-" : "Account-") + index,
            TechnicalPlatformId = platform.Id
        }).ToArray();
        var scope = new[] { new CertificationHierarchyTechnicalApplication(platform.Id, platform.Code,
            "Plataforma histórica", app.Id, app.Code, "Aplicación histórica", []) };
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "ORPHAN-1",
            ScopeSnapshotJson = JsonSerializer.Serialize(new { technicalScopeApplications = scope }) };
        var otherRun = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "ORPHAN-OTHER" };
        setup.AddRange(accounts); setup.AddRange(run, otherRun); await setup.SaveChangesAsync();
        var results = new[] { "Compliant", "Missing", "NotEvaluable", "NotApplicable", "Excess" };
        var items = Enumerable.Range(0, 401).Select(index => new CertificationItem
        {
            CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, SequenceNumber = index + 1,
            CanonicalAccessKey = "orphan-" + index, AccountId = index < 399 ? accounts[index % accounts.Length].Id : null,
            TechnicalPlatformId = platform.Id, BusinessApplicationId = app.Id, AccessKind = "TechnicalPermission",
            AccessCode = "PERM-" + index, AccessDisplayName = "Permiso histórico " + index,
            AccessComparisonResult = results[index % results.Length]
        }).ToArray();
        var personItem = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            SequenceNumber = 402, CanonicalAccessKey = "person-not-orphan", PersonId = person.Id,
            TechnicalPlatformId = platform.Id, BusinessApplicationId = app.Id };
        var foreignScope = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            SequenceNumber = 403, CanonicalAccessKey = "outside-scope", TechnicalPlatformId = platform.Id,
            BusinessApplicationId = excludedApp.Id };
        var deleted = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            SequenceNumber = 404, CanonicalAccessKey = "deleted-orphan", IsDeleted = true };
        var foreignRun = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = otherRun.Id,
            SequenceNumber = 1, CanonicalAccessKey = "foreign-run" };
        setup.AddRange(items); setup.AddRange(personItem, foreignScope, deleted, foreignRun); await setup.SaveChangesAsync();
        await using var db = fixture.CreateContext();
        var service = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, PartialUpdateSqlFixture.CurrentUser());
        var original = await service.GetRunAsync(run.PublicId); Assert.NotNull(original);
        var expected = CertificationHierarchyProjection.BuildOrphanAccountPage(run.PublicId, 1, 100, original.Evaluations, scope);
        Assert.Equal(126, expected.TotalCount);
        // Un cuerpo ajeno al panel no puede descargarse ni disparar su guardián de capacidad.
        await db.CertificationItems.Where(item => item.Id == personItem.Id).ExecuteUpdateAsync(update => update
            .SetProperty(item => item.AccessEvaluationEvidenceJson, new string('x', 6_100_000)));
        await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection(); connection.StatisticsEnabled = true; connection.ResetStatistics();
        var actual = await service.GetHierarchyOrphanAccountsAsync(run.PublicId, pageSize: 100);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 4_000_000,
            "La consulta de Cuentas sin Persona no debe descargar cuerpos de las Personas.");
        Assert.All(actual!.Items, row =>
        {
            Assert.Equal("Plataforma histórica", row.TechnicalPlatformName);
            Assert.Equal("Aplicación histórica", row.ApplicationName);
        });
        foreach (var field in new string?[] { null, "platform", "application", "account", "state" })
        {
            var expectedLast = CertificationHierarchyProjection.BuildOrphanAccountPage(run.PublicId, 999, 50,
                original.Evaluations, scope, field, "desc");
            var actualLast = await service.GetHierarchyOrphanAccountsAsync(run.PublicId, 999, 50, sortBy: field, sortDir: "desc");
            Assert.Equal(JsonSerializer.Serialize(expectedLast), JsonSerializer.Serialize(actualLast));
        }
        Assert.Null(await service.GetHierarchyOrphanAccountsAsync(Guid.NewGuid()));
        var empty = await service.GetHierarchyOrphanAccountsAsync(otherRun.PublicId);
        Assert.Single(empty!.Items);
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetHierarchyOrphanAccountsAsync(run.PublicId,
            cancellationToken: cancelled.Token));
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
