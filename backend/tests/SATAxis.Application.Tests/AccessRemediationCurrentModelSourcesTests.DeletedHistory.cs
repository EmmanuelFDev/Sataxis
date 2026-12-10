using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCurrentModelSourcesTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DeletedCampaignHistoryKeepsQueriesReportsEvidenceExceptionsAndAuthorizedLinks()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var deviation = await SeedAsync(db, "SqlEntitlementTable", false);
        var campaign = await db.CertificationCampaigns.SingleAsync();
        var run = await db.CertificationCampaignRuns.SingleAsync();
        var item = await db.CertificationItems.SingleAsync();
        var person = await db.Persons.SingleAsync();
        var company = new Company { Code = "HISTORIA", Name = "Empresa del historial" };
        var otherCompany = new Company { Code = "OTRA", Name = "Otra empresa" };
        db.AddRange(company, otherCompany);
        await db.SaveChangesAsync();
        person.CompanyId = company.Id;
        campaign.CompanyId = company.Id;
        campaign.Status = CertificationCampaignStatuses.PendingVerification;
        campaign.ScopeJson = "{\"executionMode\":\"Once\"}";
        run.Status = CertificationCampaignRunStatuses.PendingVerification;
        run.StartedAt = DateTimeOffset.UtcNow.AddHours(-1);
        run.FinishedAt = DateTimeOffset.UtcNow.AddMinutes(-30);
        run.TotalItems = 1;
        run.OwnerPersonIdSnapshot = person.Id;
        item.AccessKind = CertificationAccessKinds.TechnicalPermission;
        item.AccessComparisonResult = CertificationAccessComparisonResults.Missing;
        item.AccessCode = "QA";
        item.AccessDisplayName = "Permiso del historial";
        item.CanonicalAccessKey = "permiso-historico";
        var otherPerson = new Person { EmployeeNumber = "OTRO", FirstName = "Otra", LastName = "Persona", CompanyId = otherCompany.Id };
        db.Add(otherPerson);
        await db.SaveChangesAsync();
        var user = new SysUser { Username = "historia", Email = "historia@example.invalid", PersonId = person.Id, IsActive = true };
        var otherUser = new SysUser { Username = "otra-empresa", Email = "otra-empresa@example.invalid", PersonId = otherPerson.Id, IsActive = true };
        var readCode = SysRoleCodes.ReadRoles.Split(',').First(code => code != SysRoleCodes.SuperAdministrator && code != SysRoleCodes.IamAdministrator);
        var role = new SysRole { Code = readCode, Name = "Consulta", IsActive = true, SysMenuPermissionsJson = "{}" };
        db.AddRange(user, otherUser, role);
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id },
            new SysUserRole { SysUserId = otherUser.Id, SysRoleId = role.Id },
            new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        var deletedItem = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            SequenceNumber = 2, PersonId = person.Id, IsDeleted = true, AccessDisplayName = "Ítem eliminado" };
        var deletedRun = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "ELIMINADA",
            StartedAt = DateTimeOffset.UtcNow, IsDeleted = true };
        var task = new AccessRemediationTask { TaskNumber = "HISTORIA", CertificationCampaignId = campaign.Id,
            CertificationItemId = item.Id, AccessDeviationId = deviation.Id, PersonId = person.Id, AccountId = item.AccountId,
            BusinessApplicationId = item.BusinessApplicationId, TechnicalPermissionId = item.TechnicalPermissionId,
            RemediationType = "ManualReview", RecommendedAction = "Revisar", Status = AccessRemediationStatuses.Created };
        db.AddRange(deletedItem, deletedRun, task,
            new CertificationCampaignEvent { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
                Stage = "PruebaHistorial", Message = "Resultado histórico conservado" });
        campaign.IsDeleted = true;
        campaign.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var actor = await CertificationPdfRequester.ReadAsync(db, user.PublicId, CancellationToken.None);
        var otherActor = await CertificationPdfRequester.ReadAsync(db, otherUser.PublicId, CancellationToken.None);
        var legacy = new CertificationService(db, new Audit(), actor);
        Assert.Equal(item.Id, Assert.Single(await legacy.GetItemsAsync(campaign.PublicId)).Id);
        Assert.Equal(item.PublicId, Assert.Single(await legacy.GetPublicItemsAsync(campaign.PublicId)).Id);
        Assert.NotNull(await legacy.GetItemAsync(item.PublicId));
        Assert.NotNull(await legacy.GetPublicItemAsync(item.PublicId));
        Assert.Null(await legacy.GetItemAsync(deletedItem.PublicId));
        Assert.Null(await legacy.GetPublicItemAsync(deletedItem.PublicId));
        Assert.Single(await legacy.GetCampaignEventsAsync(campaign.PublicId));
        Assert.Single(await legacy.GetPublicCampaignEventsAsync(campaign.PublicId));
        Assert.Empty(await new CertificationService(db, new Audit(), otherActor).GetItemsAsync(campaign.PublicId));
        Assert.Null(await new CertificationService(db, new Audit(), otherActor).GetPublicItemAsync(item.PublicId));

        var admin = new CertificationPdfRequester(user.Id, user.PublicId, user.Username, [SysRoleCodes.SuperAdministrator]);
        var history = new CertificationCampaignApplicationService(db, new CertificationEvaluationEngine(),
            new Audit(), null!, null!, actor);
        Assert.True((await history.GetRunAsync(run.PublicId))!.Run.CampaignDeleted);
        Assert.Null(await history.GetRunAsync(deletedRun.PublicId));
        Assert.Equal(run.PublicId, Assert.Single((await history.ListRunsAsync()).Items).Id);
        Assert.Equal(run.PublicId, (await history.GetLatestRunAsync())!.Run.Id);
        Assert.Null(await new CertificationCampaignApplicationService(db, new CertificationEvaluationEngine(),
            new Audit(), null!, null!, otherActor).GetRunAsync(run.PublicId));
        Assert.Empty(await history.ListOperationalAsync());
        await Assert.ThrowsAsync<KeyNotFoundException>(() => history.ValidateExecutionAsync(campaign.PublicId));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => history.GetExecutionQueuePlanAsync(campaign.PublicId));
        var workbench = new CertificationWorkbenchApplicationService(new EfApplicationDataSession(db), null!, null!, null!,
            new EffectiveAccessCalculationService(db), actor, new Audit());
        var detail = await workbench.GetCampaignDetailAsync(campaign.PublicId, CancellationToken.None);
        Assert.Equal(UseCaseHttpStatus.Ok, detail.Status);
        var detailJson = JsonSerializer.SerializeToElement(detail.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.True(detailJson.GetProperty("campaign").GetProperty("isDeleted").GetBoolean());
        Assert.Equal(UseCaseHttpStatus.NotFound, (await workbench.GetDraftForEditAsync(campaign.PublicId, CancellationToken.None)).Status);
        Assert.Equal(UseCaseHttpStatus.NotFound, (await workbench.GetCampaignForCloneAsync(campaign.PublicId, CancellationToken.None)).Status);
        Assert.NotEqual(UseCaseHttpStatus.Ok, (await new CertificationWorkbenchApplicationService(
            new EfApplicationDataSession(db), null!, null!, null!, new EffectiveAccessCalculationService(db), otherActor, new Audit())
            .GetCampaignDetailAsync(campaign.PublicId, CancellationToken.None)).Status);

        var boundary = new AccessCatalogPublicBoundaryService(db);
        var exceptionRequest = new SaveAccessPolicyExceptionRequest(campaign.PublicId, item.PublicId, deviation.PublicId,
            "Excepción sobre un hallazgo conservado", DateTimeOffset.UtcNow.AddDays(3));
        var resolved = await boundary.ResolveAsync(exceptionRequest);
        Assert.NotNull(resolved.Value);
        Assert.Equal(campaign.Id, resolved.Value.CertificationCampaignId);
        Assert.Null((await boundary.ResolveAsync(exceptionRequest with { CertificationCampaignId = Guid.NewGuid() })).Value);

        var reports = new ReportService(db, currentSysUser: actor);
        foreach (var filters in new[] { "{}", JsonSerializer.Serialize(new { campaignId = campaign.PublicId }),
                     JsonSerializer.Serialize(new { runId = run.PublicId }) })
        {
            var report = await reports.QueryAsync(new ReportQueryRequest("CERT_CAMPAIGN_RESULTS", FiltersJson: filters));
            Assert.Contains(report.Items, row => row.Values.Contains(campaign.Name));
        }
        var remediationReport = await reports.QueryAsync(new ReportQueryRequest("REMEDIATION",
            FiltersJson: JsonSerializer.Serialize(new { campaignId = campaign.PublicId })));
        Assert.Contains(remediationReport.Items, row => row.Values.Contains(campaign.Name));

        var package = await new CertificationEvidencePackageService(db, new Audit())
            .GenerateAsync(new CertificationEvidencePackageRequest(campaign.PublicId, "Evidencia histórica"));
        Assert.NotEqual(Guid.Empty, package.PackageId);
        var pdf = new ReportRun { RunNumber = "PDF-HISTORIA", ReportCode = "CERT_RUN_DETAIL", Format = "PDF",
            ContentType = "application/pdf", CertificationRunPublicId = run.PublicId };
        var deletedPdf = new ReportRun { RunNumber = "PDF-ELIMINADO", ReportCode = "CERT_RUN_DETAIL", Format = "PDF",
            ContentType = "application/pdf", CertificationRunPublicId = run.PublicId, IsDeleted = true };
        db.AddRange(pdf, deletedPdf);
        await db.SaveChangesAsync();
        Assert.NotNull(await reports.GetRunAsync(pdf.PublicId));
        Assert.Null(await reports.GetRunAsync(deletedPdf.PublicId));
        Assert.Null(await new ReportService(db, currentSysUser: otherActor).GetRunAsync(pdf.PublicId));

        var occurrence = new NotificationOccurrence { SourceType = "Access", SourceId = task.PublicId };
        var links = await new NotificationResourceLinkQuery(db, [role], user.Id).ReadAsync(occurrence, CancellationToken.None);
        Assert.Contains(links, link => link.Kind == "certificationRun" && link.Id == run.PublicId);
        Assert.DoesNotContain(links, link => link.Kind == "certificationCampaign");
        var otherLinks = await new NotificationResourceLinkQuery(db, [role], otherUser.Id).ReadAsync(occurrence, CancellationToken.None);
        Assert.DoesNotContain(otherLinks, link => link.Kind == "certificationRun");

        var batch = new CertificationCampaignApplicationService(db, new CertificationEvaluationEngine(),
            new Audit(), null!, null!, admin, tasks: new AccessChangeTaskApplicationService(db, admin));
        var exceptions = await batch.CreateExceptionsAsync(run.PublicId,
            new CertificationExceptionRequest(Reason: "Justificación histórica con aprobación gobernada",
                ItemIds: [item.PublicId], ExpiresInDays: 3));
        Assert.Equal(1, exceptions.Created);
        var proposal = await db.AccessPolicyExceptions.SingleAsync();
        var change = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(AccessPolicyException)
            && x.OperationType == ExecutionOperationTypes.Grant);
        var applied = await new AccessPolicyExceptionLifecycleService(db, new AccessChangeTaskApplicationService(db, admin))
            .ApplyChangeByInternalIdAsync(proposal.Id, change.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        Assert.Equal("Active", (await db.AccessPolicyExceptions.SingleAsync(x => x.Id == proposal.Id)).Status);

        var queuedRun = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "COLA" };
        db.Add(queuedRun);
        await db.SaveChangesAsync();
        Assert.NotEqual(campaign.Id, queuedRun.Id);
        var queued = new ExecutionQueueItem { QueueName = ExecutionQueueNames.Certification,
            JobType = CertificationCampaignQueueJobTypes.RemediateRun, EntityType = nameof(CertificationCampaignRun),
            EntityId = queuedRun.Id, Status = ExecutionQueueStatuses.Queued };
        db.Add(queued);
        await db.SaveChangesAsync();
        var overview = await new ScheduledJobService(db, new ExecutionQueueService(db, admin)).GetQueueOverviewAsync(paused: false);
        Assert.Equal(campaign.Name, Assert.Single(overview.Items.Where(row => row.Id == queued.PublicId)).Name);
        Assert.True((await db.CertificationCampaigns.IgnoreQueryFilters().SingleAsync(x => x.Id == campaign.Id)).IsDeleted);
    }
}
