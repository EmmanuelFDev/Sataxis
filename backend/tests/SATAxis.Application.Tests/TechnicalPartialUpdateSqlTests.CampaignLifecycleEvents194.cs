using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CampaignDefinitionEvents194CreateEditCloneAndDeleteWithoutInventingAnEvaluation()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(CertificationCampaign));
        var company = new Company { Code = "CAMP-EV194", Name = "Empresa de la Campaña" };
        setup.Add(company); await setup.SaveChangesAsync();
        var owner = await setup.Persons.SingleAsync(x => x.Id == actors.Owner.PersonId);
        owner.CompanyId = company.Id;
        setup.Add(new Account { Username = "camp194", PersonId = owner.Id, TechnicalPlatformId = await setup.TechnicalPlatforms.Select(x => x.Id).SingleAsync() });
        await setup.SaveChangesAsync();
        var actor = new GovernanceActor(actors.Requester);
        await using var db = new SataxisDbContext(fixture.Options, actor);
        var tasks = new AccessChangeTaskApplicationService(db, actor); var audit = PartialUpdateSqlFixture.Audit(db);
        var workbench = new CertificationWorkbenchApplicationService(new EfApplicationDataSession(db), null!, new ExecutionQueueService(db, actor),
            new CertificationScopeResolver(db, null!), new EffectiveAccessCalculationService(db), actor, audit, tasks: tasks);
        var payload = JsonSerializer.SerializeToElement(new { requestId = Guid.NewGuid(), companyId = company.PublicId,
            campaignName = "Campaña de aceptación 194", description = "Descripción privada", ownerPersonId = owner.PublicId,
            executionMode = "RunNow", scopeDefinition = new CertificationScopeDefinition("OrganizationalToTechnical",
                new(false, [new("Person", [owner.PublicId], [])]), new(true, [])), operationReason = "Motivo privado" }, Json);
        var response = await workbench.SaveDraftAsync(payload, default);
        Assert.True((int)response.Status < 400, JsonSerializer.Serialize(response));
        var campaign = await db.CertificationCampaigns.SingleAsync();
        Assert.True((int)(await workbench.SaveDraftAsync(payload, default)).Status < 400);
        async Task AssertFacts(int count)
        {
            var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceType == nameof(CertificationCampaign)).ToArrayAsync();
            Assert.Equal(count, facts.Length);
            foreach (var fact in facts)
            {
                Assert.Equal("ProcessResult", fact.Kind); Assert.DoesNotContain("privad", fact.Summary, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(new[] { actors.Requester.Id, actors.Owner.Id }.OrderBy(x => x), await db.UserNotifications
                    .Where(x => x.NotificationOccurrenceId == fact.Id).Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync());
            }
            Assert.Empty(await db.CertificationCampaignRuns.ToArrayAsync()); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun").ToArrayAsync());
        }
        await AssertFacts(1);
        async Task SaveDescription()
        {
            var version = await db.CertificationCampaigns.Where(x => x.Id == campaign.Id).Select(x => x.RowVersion).SingleAsync();
            Assert.True((int)(await workbench.PatchDraftAsync(campaign.PublicId, JsonSerializer.SerializeToElement(new {
                rowVersion = Convert.ToBase64String(version), operationReason = "Edición privada", changes = new { description = "Detalle actualizado" } }, Json))).Status < 400);
        }
        await SaveDescription(); await AssertFacts(2); await SaveDescription(); await AssertFacts(2);
        var currentVersion = await db.CertificationCampaigns.Where(x => x.Id == campaign.Id).Select(x => x.RowVersion).SingleAsync();
        var clonePayload = JsonSerializer.SerializeToNode(payload, Json)!;
        clonePayload["requestId"] = Guid.NewGuid(); clonePayload["campaignName"] = "Copia de aceptación 194";
        clonePayload["rowVersion"] = Convert.ToBase64String(currentVersion);
        var cloned = await workbench.CloneAsDraftAsync(campaign.PublicId, JsonSerializer.SerializeToElement(clonePayload, Json), default);
        Assert.True((int)cloned.Status < 400, JsonSerializer.Serialize(cloned));
        var clone = await db.CertificationCampaigns.SingleAsync(x => x.Id != campaign.Id);
        Assert.Equal(campaign.Id, clone.SourceCertificationCampaignId); await AssertFacts(3);
        var deletionTasks = new AccessChangeTaskApplicationService(db, new LocalModelChangeTestActor(actors.Requester).ForSubmission(), audit: audit);
        var campaigns = new CertificationCampaignApplicationService(db, new CertificationEvaluationEngine(), audit, null!, null!, actor, tasks: deletionTasks);
        Assert.True((int)(await campaigns.DeleteCampaignAsync(clone.PublicId, operationReason: "Baja del borrador de prueba")).Status < 400);
        await AssertFacts(4);
        Assert.True(await db.CertificationCampaigns.IgnoreQueryFilters().AnyAsync(x => x.Id == clone.Id && x.IsDeleted));
        Assert.True(await db.CertificationCampaigns.AnyAsync(x => x.Id == campaign.Id));
    }
}
