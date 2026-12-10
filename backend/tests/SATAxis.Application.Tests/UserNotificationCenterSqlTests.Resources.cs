using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RetryingAWorkerJobNeverReplacesTheExecutionOfAnEarlierNotice(bool originalRunExists)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var campaign = new CertificationCampaign { Code = "HIST", Name = "Campaña histórica" };
        db.CertificationCampaigns.Add(campaign); await db.SaveChangesAsync();
        var original = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "HIST-1" };
        var later = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "HIST-2" };
        db.CertificationCampaignRuns.AddRange(original, later); await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.CertificationCampaign, EntityType = nameof(CertificationCampaign),
            EntityId = campaign.Id, RequestedBySysUserId = user.Id, Status = ExecutionQueueStatuses.Queued,
            ResultJson = originalRunExists ? JsonSerializer.Serialize(new { id = original.PublicId }) : "{}" };
        db.ExecutionQueueItems.Add(queue); await db.SaveChangesAsync();
        var worker = new ExecutionQueueService(db);
        Assert.Equal(queue.Id, (await worker.ClaimNextAsync("historia194", TimeSpan.FromMinutes(5)))!.Id);
        await worker.CompleteByInternalIdAsync(queue.Id, new(false, ResultJson: queue.ResultJson, ErrorMessage: "Fallo del intento original"));
        var receipt = await db.UserNotifications.Include(x => x.Occurrence).SingleAsync(x =>
            x.Occurrence.SourceId == queue.PublicId && x.Occurrence.Kind == "ProcessResult");
        Assert.Equal("Error", receipt.Occurrence.Severity);
        Assert.NotNull(await worker.RetryByInternalIdAsync(queue.Id));
        Assert.Equal(queue.Id, (await worker.ClaimNextAsync("historia194", TimeSpan.FromMinutes(5)))!.Id);
        await worker.CompleteByInternalIdAsync(queue.Id, new(true, ResultJson: JsonSerializer.Serialize(new { id = later.PublicId })));
        var resources = (await Center(db, user).DetailAsync(receipt.PublicId, default))!.Resources!;
        Assert.DoesNotContain(resources, x => x.Id == later.PublicId);
        Assert.Equal(originalRunExists, resources.Any(x => x.Kind == "certificationRun" && x.Id == original.PublicId));
    }

    [Fact]
    public async Task CertificationResourceLinksRespectTheCurrentCompanyEvenWhenTheNoticeIsVisible()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var company = new Company { Code = "EMP", Name = "Empresa" };
        db.Companies.Add(company); await db.SaveChangesAsync();
        var person = new Person { EmployeeNumber = "LECTOR", FirstName = "Ana", LastName = "Lectura", CompanyId = company.Id };
        db.Persons.Add(person); await db.SaveChangesAsync(); user.PersonId = person.Id;
        var campaign = new CertificationCampaign { Code = "EMP-CAMP", Name = "Campaña de empresa", CompanyId = company.Id,
            ScopeJson = "{\"executionMode\":\"Recurring\"}" };
        db.CertificationCampaigns.Add(campaign); await db.SaveChangesAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "EMP-1" };
        db.CertificationCampaignRuns.Add(run); await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.CertificationCampaign, EntityType = nameof(CertificationCampaign),
            EntityId = campaign.Id, ResultJson = JsonSerializer.Serialize(new { id = run.PublicId }) };
        db.ExecutionQueueItems.Add(queue); await db.SaveChangesAsync();
        var occurrence = Occurrence("company-scope-link"); occurrence.SourceId = queue.PublicId; queue.FinishedAt = occurrence.OccurredAt;
        await new NotificationPublisher(db).PublishAsync(occurrence, [user.Id], "Solicitante", default); await db.SaveChangesAsync();
        var id = await db.UserNotifications.Select(x => x.PublicId).SingleAsync();
        var role = await db.SysRoles.SingleAsync(); role.Code = "LECTOR_EMPRESA";
        role.SysMenuPermissionsJson = "{\"permissions\":[{\"menuKey\":\"access-change-tasks\",\"view\":true},{\"menuKey\":\"certification-campaigns\",\"view\":true},{\"menuKey\":\"certification-process\",\"view\":true}]}";
        await db.SaveChangesAsync();
        Assert.Equal(2, (await Center(db, user).DetailAsync(id, default))!.Resources!.Count);
        var registered = Occurrence($"registered-run:{run.PublicId:D}:result"); registered.SourceType = "RegisteredRun";
        registered.SourceId = run.PublicId; registered.ResourceType = nameof(CertificationCampaignRun); registered.ResourceId = run.PublicId;
        registered.PermissionModule = "certification-campaigns";
        await new NotificationPublisher(db).PublishAsync(registered, [user.Id], "Responsable de la ejecución", default); await db.SaveChangesAsync();
        var registeredId = await db.UserNotifications.Where(x => x.NotificationOccurrenceId == registered.Id).Select(x => x.PublicId).SingleAsync();
        Assert.True((await Center(db, user).DetailAsync(registeredId, default))!.CanOpenOrigin);
        person.CompanyId = null; await db.SaveChangesAsync();
        Assert.Empty((await Center(db, user).DetailAsync(id, default))!.Resources!);
        Assert.False((await Center(db, user).DetailAsync(registeredId, default))!.CanOpenOrigin);
    }

    [Fact]
    public async Task CaptureFailureAndScheduledCompletionLinkTheExactCaptureAndItsConnector()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var platform = new TechnicalPlatform { Code = "PLAT", Name = "Plataforma" };
        db.TechnicalPlatforms.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CONN", Name = "Conexión", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        db.TechnicalConnections.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "CAPTURE", Name = "Conector", TechnicalConnectionId = connection.Id };
        db.Connectors.Add(connector); await db.SaveChangesAsync();
        var capture = new ConnectorRun { ConnectorId = connector.Id, TechnicalConnectionId = connection.Id, TechnicalPlatformId = platform.Id, RunNumber = "CAPTURA-1" };
        db.ConnectorRuns.Add(capture); await db.SaveChangesAsync();
        var failure = Occurrence($"connectorrun:{capture.PublicId}:failed"); failure.SourceType = "Connector"; failure.SourceId = connector.PublicId;
        await new NotificationPublisher(db).PublishAsync(failure, [user.Id], "Responsable", default); await db.SaveChangesAsync();
        var failureReceipt = await db.UserNotifications.Include(x => x.Occurrence).SingleAsync(x => x.Occurrence.EventKey == failure.EventKey);
        var links = (await Center(db, user).DetailAsync(failureReceipt.PublicId, default))!.Resources!;
        var captureLink = Assert.Single(links.Where(x => x.Kind == "connectorRun"));
        Assert.Equal(capture.PublicId, captureLink.Id); Assert.Equal(connector.PublicId, captureLink.ParentId);
        var job = new ScheduledJob { Code = "CAPTURA", Name = "Captura programada", JobType = ExecutionQueueTypes.ConnectorRead,
            ParametersJson = JsonSerializer.Serialize(new { connectorId = connector.PublicId }) };
        db.ScheduledJobs.Add(job); await db.SaveChangesAsync();
        var run = new ScheduledJobRun { ScheduledJobId = job.Id, DetailsJson = JsonSerializer.Serialize(new { connectorId = connector.PublicId, connectorRunId = capture.PublicId }) };
        db.ScheduledJobRuns.Add(run); await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ScheduledJob, EntityType = nameof(ScheduledJob), EntityId = job.Id,
            ResultJson = JsonSerializer.Serialize(new { RunId = run.Id }) };
        db.ExecutionQueueItems.Add(queue); await db.SaveChangesAsync();
        var completion = Occurrence("scheduled-capture-link"); completion.SourceId = queue.PublicId; queue.FinishedAt = completion.OccurredAt;
        await new NotificationPublisher(db).PublishAsync(completion, [user.Id], "Solicitante", default); await db.SaveChangesAsync();
        var receipt = await db.UserNotifications.Include(x => x.Occurrence).SingleAsync(x => x.Occurrence.EventKey == completion.EventKey);
        links = (await Center(db, user).DetailAsync(receipt.PublicId, default))!.Resources!;
        Assert.Equal(capture.PublicId, Assert.Single(links.Where(x => x.Kind == "connectorRun")).Id);
        Assert.Equal(job.PublicId, Assert.Single(links.Where(x => x.Kind == "scheduledJob")).Id);
        capture.IsDeleted = true; await db.SaveChangesAsync();
        links = (await Center(db, user).DetailAsync(receipt.PublicId, default))!.Resources!;
        Assert.DoesNotContain(links, x => x.Kind == "connectorRun");
        Assert.Single(links.Where(x => x.Kind == "connector"));
    }

    [Fact]
    public async Task ResourceLinksUsePublicIdsAndCurrentPermissionsAndDoNotReemitHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var agile = new AgileRole { Code = "ENLACE", Name = "Rol del aviso", Status = "Active" };
        db.AgileRoles.Add(agile); await db.SaveChangesAsync();
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AgileRoleModelApplication,
            EntityType = nameof(AgileRole), EntityId = agile.Id, RequestedBySysUserId = user.Id };
        db.ExecutionQueueItems.Add(item); await db.SaveChangesAsync();
        var occurrence = Occurrence("resource-model"); occurrence.SourceType = "Model"; occurrence.SourceId = item.PublicId;
        await new NotificationPublisher(db).PublishAsync(occurrence, [user.Id], "Solicitante", default); await db.SaveChangesAsync();
        var receipt = await db.UserNotifications.SingleAsync();
        var detail = (await Center(db, user).DetailAsync(receipt.PublicId, default))!;
        var link = Assert.Single(detail.Resources!); Assert.Equal("agileRole", link.Kind); Assert.Equal(agile.PublicId, link.Id);
        Assert.Equal(item.PublicId, detail.Notification.SourceId); Assert.False(receipt.IsRead);
        var role = await db.SysRoles.SingleAsync(); role.Code = "RECURSOS_RESTRINGIDOS";
        role.SysMenuPermissionsJson = "{\"permissions\":[{\"menuKey\":\"access-change-tasks\",\"view\":true}]}";
        await db.SaveChangesAsync();
        Assert.Empty((await Center(db, user).DetailAsync(receipt.PublicId, default))!.Resources!);
        role.SysMenuPermissionsJson = "{\"permissions\":[{\"menuKey\":\"access-change-tasks\",\"view\":true},{\"menuKey\":\"agile-roles\",\"view\":true}]}";
        await db.SaveChangesAsync();
        Assert.Single((await Center(db, user).DetailAsync(receipt.PublicId, default))!.Resources!);
        agile.IsDeleted = true; await db.SaveChangesAsync();
        Assert.Empty((await Center(db, user).DetailAsync(receipt.PublicId, default))!.Resources!);
        db.AgileRoles.Remove(agile); await db.SaveChangesAsync();
        Assert.Empty((await Center(db, user).DetailAsync(receipt.PublicId, default))!.Resources!);
        Assert.Equal(1, await db.UserNotifications.CountAsync());
    }

    [Theory]
    [InlineData("RunNow", false)]
    [InlineData("ScheduleOnce", true)]
    [InlineData("Recurring", true)]
    public async Task CertificationLinksIdentifyTheExactRunAndOnlyConsultableCampaigns(string mode, bool campaignLink)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var campaign = new CertificationCampaign { Code = "CAMP", Name = "Campaña", ScopeJson = JsonSerializer.Serialize(new { executionMode = mode }) };
        db.CertificationCampaigns.Add(campaign); await db.SaveChangesAsync();
        var older = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "EJEC-1", ScopeSnapshotJson = campaign.ScopeJson };
        var newer = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "EJEC-2", ScopeSnapshotJson = campaign.ScopeJson };
        db.CertificationCampaignRuns.AddRange(older, newer); await db.SaveChangesAsync();
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.CertificationCampaign, EntityType = nameof(CertificationCampaign),
            EntityId = campaign.Id, ResultJson = JsonSerializer.Serialize(new { Id = older.PublicId }) };
        db.ExecutionQueueItems.Add(item); await db.SaveChangesAsync();
        var occurrence = Occurrence("resource-certification"); occurrence.SourceId = item.PublicId; item.FinishedAt = occurrence.OccurredAt;
        await new NotificationPublisher(db).PublishAsync(occurrence, [user.Id], "Solicitante", default); await db.SaveChangesAsync();
        var receipt = await db.UserNotifications.SingleAsync();
        var resources = (await Center(db, user).DetailAsync(receipt.PublicId, default))!.Resources!;
        Assert.Equal(older.PublicId, Assert.Single(resources.Where(x => x.Kind == "certificationRun")).Id);
        Assert.Equal(campaignLink, resources.Any(x => x.Kind == "certificationCampaign"));
        Assert.DoesNotContain(resources, x => x.Id == newer.PublicId);
        item.ResultJson = JsonSerializer.Serialize(new { id = newer.PublicId }); item.FinishedAt = occurrence.OccurredAt.AddMinutes(1); await db.SaveChangesAsync();
        Assert.DoesNotContain((await Center(db, user).DetailAsync(receipt.PublicId, default))!.Resources!, x => x.Id == newer.PublicId);
        campaign.IsDeleted = true; await db.SaveChangesAsync();
        Assert.Empty((await Center(db, user).DetailAsync(receipt.PublicId, default))!.Resources!);
    }

    [Fact]
    public async Task ReportResultLinksToItsExportAndDefinition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var user = (await UsersAsync(db))[0];
        var definition = new ReportDefinition { Code = "REPORTE", Name = "Mi reporte" };
        db.ReportDefinitions.Add(definition); await db.SaveChangesAsync();
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ReportGeneration };
        db.ExecutionQueueItems.Add(item); await db.SaveChangesAsync();
        var export = new ReportRun { RunNumber = "EXPORT-1", ReportCode = definition.Code, ReportDefinitionId = definition.Id, ExportQueueItemPublicId = item.PublicId };
        db.ReportRuns.Add(export); await db.SaveChangesAsync();
        var occurrence = Occurrence("resource-report"); occurrence.SourceId = item.PublicId;
        await new NotificationPublisher(db).PublishAsync(occurrence, [user.Id], "Solicitante", default); await db.SaveChangesAsync();
        var resources = (await Center(db, user).DetailAsync(await db.UserNotifications.Select(x => x.PublicId).SingleAsync(), default))!.Resources!;
        Assert.Equal(export.PublicId, Assert.Single(resources.Where(x => x.Kind == "reportRun")).Id);
        Assert.Equal(definition.PublicId, Assert.Single(resources.Where(x => x.Kind == "reportDefinition")).Id);
    }
}
