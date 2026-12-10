using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task AuthorizedScheduledEvent194UsesItsRealChildAndInheritsTheOriginalRequesterWithoutDuplicateControls(bool connectorCapture)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var job = new ScheduledJob { Code = "EV194-AUTHJOB", Name = "Programado autorizado 194", JobType = "Report", ScheduleType = "Manual",
            NotificationRecipientUserIds = [actors.Owner.PublicId] };
        if (connectorCapture)
        {
            job.JobType = ExecutionQueueTypes.ConnectorRead;
            job.ParametersJson = JsonSerializer.Serialize(new { connectorId = await setup.Connectors.Select(x => x.PublicId).SingleAsync() });
        }
        setup.AddRange(job, new ActionGovernancePolicy { Code = "EV194-AUTHJOB", Name = "Ejecución gobernada", EntityType = nameof(ScheduledJob),
            OperationType = ExecutionOperationTypes.RunManually, Status = GovernancePolicyStatuses.Active, ExecutionMode = ActionExecutionModes.Governed, RequiredApprovalCount = 0 });
        await setup.SaveChangesAsync(); Guid authorizationId;
        await using (var requestDb = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester)))
        {
            var actor = new GovernanceActor(actors.Requester); var tasks = new AccessChangeTaskApplicationService(requestDb, actor);
            var jobs = new ScheduledJobService(requestDb, new ExecutionQueueService(requestDb, actor), tasks, PartialUpdateSqlFixture.Audit(requestDb));
            var manual = new ManualBusinessActionService(requestDb, PartialUpdateSqlFixture.Audit(requestDb), tasks, null!, null!, null!, null!, jobs, null!);
            var receipt = await manual.RequestJobExecutionAsync(job.PublicId, operationReason: "Ejecución de prueba");
            authorizationId = receipt!.GovernedTask!.Id;
            Assert.Empty(await requestDb.NotificationOccurrences.Where(x => x.Kind == "ProcessStarted" || x.Kind == "ProcessResult").ToArrayAsync());
        }
        await using var db = fixture.CreateContext();
        var workerQueue = new ExecutionQueueService(db); var workerTasks = new AccessChangeTaskApplicationService(db, new GovernanceActor(actors.Requester));
        var workerJobs = new ScheduledJobService(db, workerQueue, workerTasks, PartialUpdateSqlFixture.Audit(db));
        var workerManual = new ManualBusinessActionService(db, PartialUpdateSqlFixture.Audit(db), workerTasks, null!, null!, null!, null!, workerJobs, null!);
        var authorization = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == authorizationId);
        authorization.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await workerManual.ApplyByInternalTaskIdAsync(authorization.Id);
        await workerQueue.CompleteByInternalIdAsync(authorization.Id, new(true));
        var child = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == authorization.Id);
        Assert.Null(child.RequestedBySysUserId);
        var controls = new ExecutionQueueService(db, new GovernanceActor(actors.Requester));
        await controls.PauseAsync(child.PublicId, "Pausa privada"); await controls.ResumeAsync(child.PublicId, "Continuar");
        Assert.Equal(child.Id, (await workerQueue.ClaimNextAsync("ev194", TimeSpan.FromMinutes(5)))!.Id);
        await workerQueue.CompleteByInternalIdAsync(child.Id, new(false, ErrorMessage: "Diagnóstico privado"));
        var facts = await db.NotificationOccurrences.Where(x => x.SourceId == child.PublicId).ToArrayAsync();
        Assert.Single(facts, x => x.Kind == "ProcessStarted"); Assert.Single(facts, x => x.Kind == (connectorCapture ? "ConnectorFailure" : "ProcessResult"));
        Assert.Equal(2, facts.Count(x => x.Kind == "ProcessControl"));
        Assert.DoesNotContain(facts, x => x.Summary.Contains("privado"));
        foreach (var fact in facts) Assert.Equal(2, await db.UserNotifications.CountAsync(x => x.NotificationOccurrenceId == fact.Id));
        var control = facts.First(x => x.Kind == "ProcessControl");
        var ownerCopy = await db.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == control.Id && x.RecipientSysUserId == actors.Owner.Id);
        var detail = await new UserNotificationCenterService(db, new GovernanceActor(actors.Owner)).DetailAsync(ownerCopy.PublicId, default);
        Assert.NotNull(detail); Assert.Null(detail.Context); Assert.False(detail.CanOpenOrigin);
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceId == authorizationId && (x.Kind == "ProcessResult" || x.Kind == "ProcessControl")).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IndependentAccessEvent194WaitsForVerificationInALaterContext()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var access = new AccessRemediationTask { TaskNumber = "RMD-SOLO194", CreatedBySysUserId = actors.Requester.Id, ResponsibleSysUserId = actors.Owner.Id,
            Status = AccessRemediationStatuses.Approved, IsDryRunOnly = false };
        setup.Add(access); await setup.SaveChangesAsync();
        Guid cause;
        await using (var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester)))
        {
            var queue = new ExecutionQueueService(db, new GovernanceActor(actors.Requester));
            var task = await queue.EnqueueAsync(new(ExecutionQueueTypes.AccessRemediationExecution, ExecutionQueueNames.PlatformRemediation,
                "{}", EntityType: nameof(AccessRemediationTask), InternalEntityId: access.Id, MaxAttempts: 1)); cause = task.PublicId;
            Assert.NotNull(await queue.ClaimNextAsync("ev194", TimeSpan.FromMinutes(5)));
            var current = await db.AccessRemediationTasks.SingleAsync(); current.Status = AccessRemediationStatuses.VerificationPending;
            current.ExecutedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
            await queue.CompleteByInternalIdAsync(task.Id, new(true));
            Assert.Single(await db.NotificationOccurrences.Where(x => x.ExecutionId == cause && x.EventKey.StartsWith("independent-process:")).ToArrayAsync());
        }
        await using (var later = fixture.CreateContext())
        {
            var current = await later.AccessRemediationTasks.SingleAsync(); current.Status = AccessRemediationStatuses.Verified;
            current.VerifiedAt = DateTimeOffset.UtcNow; await later.SaveChangesAsync();
        }
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.Where(x => x.ExecutionId == cause && x.EventKey.StartsWith("independent-process:")).ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.Single(facts, x => x.Kind == "ProcessResult" && x.Severity == "Success");
        Assert.Empty(await verify.NotificationOccurrences.Where(x => x.Kind == "AccessVerificationResult").ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReportCancellationEvent194DoesNotInventAStartAndKeepsControlSeparate()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var report = new ReportRun { RunNumber = "RPT-CANCEL194", Status = "Pending", Format = "CSV" }; setup.Add(report); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var queue = new ExecutionQueueService(db, new GovernanceActor(actors.Requester));
        var task = await queue.EnqueueAsync(new(ExecutionQueueTypes.ReportGeneration, ExecutionQueueNames.Reports, JsonSerializer.Serialize(new { reportId = report.PublicId }),
            EntityType: nameof(ReportRun), InternalEntityId: report.Id, MaxAttempts: 1));
        await queue.PauseAsync(task.PublicId, "Pausa privada"); await queue.ResumeAsync(task.PublicId, "Continuar");
        await queue.CancelByInternalIdAsync(task.Id, "Cancelación privada");
        var facts = await db.NotificationOccurrences.Where(x => x.ExecutionId == task.PublicId && x.EventKey.StartsWith("independent-process:")).ToArrayAsync();
        Assert.DoesNotContain(facts, x => x.Kind == "ProcessStarted"); Assert.Equal(2, facts.Count(x => x.Kind == "ProcessControl"));
        var result = Assert.Single(facts, x => x.Kind == "ProcessResult"); Assert.Equal("Warning", result.Severity);
        Assert.DoesNotContain(facts, x => x.Summary.Contains("privada"));
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task DeviationDecisionEvent194PreservesItsAudienceAndDoesNotRepeatANoOp(bool acceptRisk)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var deviation = new AccessDeviation { DeviationNumber = "DESV194", Status = AccessDeviationStatuses.Open,
            BusinessApplicationId = await setup.BusinessApplications.Select(x => x.Id).SingleAsync(),
            ConnectorId = await setup.Connectors.Select(x => x.Id).SingleAsync(), AssignedSysUserId = actors.Owner.Id };
        setup.Add(deviation); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var service = new AccessReconciliationService(db, PartialUpdateSqlFixture.Audit(db));
        var current = await db.AccessDeviations.SingleAsync();
        var review = new AccessDeviationActionRequest(Comment: "Comentario privado de revisión") { RowVersion = current.RowVersion, AssignedSysUserPublicId = actors.Requester.PublicId };
        await service.AssignAccessDeviationAsync(current.PublicId, review);
        await service.AssignAccessDeviationAsync(current.PublicId, review with { RowVersion = current.RowVersion });
        var request = new AccessDeviationActionRequest(Comment: "Motivo privado de decisión") { RowVersion = current.RowVersion };
        if (acceptRisk) await service.AcceptRiskAsync(current.PublicId, request); else await service.MarkFalsePositiveAsync(current.PublicId, request);
        request = request with { RowVersion = current.RowVersion };
        if (acceptRisk) await service.AcceptRiskAsync(current.PublicId, request); else await service.MarkFalsePositiveAsync(current.PublicId, request);
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceType == nameof(AccessDeviation)).ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.DoesNotContain(facts, x => x.Summary.Contains("privado"));
        foreach (var fact in facts) Assert.Equal(2, await verify.UserNotifications.CountAsync(x => x.NotificationOccurrenceId == fact.Id));
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ScheduledDefinitionEvent194DoesNotNotifyItsExecutionRecipientsAboutConfiguration()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, new LocalModelChangeTestActor(actors.Requester).ForSubmission(), audit: audit);
        var service = new ScheduledJobService(db, new ExecutionQueueService(db), tasks, audit);
        var response = await service.CreateConfigurationAsync(new() { Code = "EV194-JOB", Name = "Programado 194", JobType = "Report", ScheduleType = "Manual",
            ParametersJson = "{\"reportCode\":\"AUD_ACTIVITY\",\"format\":\"CSV\"}", NotificationRecipientUserIds = [actors.Owner.PublicId] });
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var fact = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceType == nameof(ScheduledJob)).ToArrayAsync());
        var copy = Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync());
        Assert.Equal(actors.Requester.Id, copy.RecipientSysUserId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ScheduledRunEvent194FreezesRecipientsAndLinksRecoveryToTheFailedAttempt()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var job = new ScheduledJob { Code = "EV194-JOB", Name = "Programado 194", JobType = "Report", ScheduleType = "Manual", NotificationRecipientUserIds = [actors.Owner.PublicId] };
        setup.Add(job); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var queue = new ExecutionQueueService(db, new GovernanceActor(actors.Requester));
        var task = await queue.EnqueueAsync(new(ExecutionQueueTypes.ScheduledJob, ExecutionQueueNames.Scheduled,
            "{}", EntityType: nameof(ScheduledJob), InternalEntityId: job.Id, MaxAttempts: 1));
        Assert.NotNull(await queue.ClaimNextAsync("ev194", TimeSpan.FromMinutes(5)));
        (await db.ScheduledJobs.SingleAsync()).NotificationRecipientUserIds = []; await db.SaveChangesAsync();
        await queue.CompleteByInternalIdAsync(task.Id, new(false, ErrorMessage: "Diagnóstico privado 194"));
        var failure = Assert.Single(await db.NotificationOccurrences.Where(x => x.ExecutionId == task.PublicId && x.Kind == "ProcessResult").ToArrayAsync());
        Assert.Equal("Error", failure.Severity); Assert.Equal(2, await db.UserNotifications.CountAsync(x => x.NotificationOccurrenceId == failure.Id));
        (await db.ScheduledJobs.SingleAsync()).NotificationRecipientUserIds = [actors.Owner.PublicId]; await db.SaveChangesAsync();
        Assert.NotNull(await queue.RetryByInternalIdAsync(task.Id)); Assert.NotNull(await queue.ClaimNextAsync("ev194", TimeSpan.FromMinutes(5)));
        var report = new ReportRun { RunNumber = "RPT-SCHED194", Status = "Completed", Format = "CSV", CompletedAt = DateTimeOffset.UtcNow, Content = "Resultado" };
        var run = new ScheduledJobRun { ScheduledJobId = job.Id, Status = "Completed", ResultMessage = report.RunNumber };
        db.AddRange(report, run); await db.SaveChangesAsync();
        await queue.CompleteByInternalIdAsync(task.Id, new(true, ResultJson: JsonSerializer.Serialize(new { runId = run.Id })));
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.Where(x => x.ExecutionId == task.PublicId && x.EventKey.StartsWith("independent-process:")).ToArrayAsync();
        Assert.Equal(4, facts.Length); Assert.Equal(2, facts.Count(x => x.Kind == "ProcessStarted"));
        var end = Assert.Single(facts, x => x.Kind == "ProcessResult" && x.Severity == "Success"); Assert.Equal(report.PublicId, end.ResourceId);
        Assert.DoesNotContain(facts, x => x.Summary.Contains("Diagnóstico privado"));
        Assert.NotEmpty(await verify.NotificationFollowUps.Where(x => x.NotificationOccurrenceId == failure.Id).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MatrixCreationEvent194CommitsItsOwnerReceiptWithTheRealDefinition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var group = new MatrixGroup { Code = "EV194-GROUP", Name = "Grupo 194" }; setup.Add(group); await setup.SaveChangesAsync();
        var owner = await setup.Persons.SingleAsync(x => x.Id == actors.Owner.PersonId);
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var service = new SecurityMatrixService(db, new GovernanceActor(actors.Requester), PartialUpdateSqlFixture.Audit(db), new MatrixPublicBoundaryService(db));
        var response = await service.CreateDefinitionAsync(new(group.PublicId, "EV194-MATRIX", "Matriz 194", "Descripción privada 194", "ByUser",
            null, null, null, owner.PublicId, null, null, "Notas privadas 194"));
        Assert.Equal(OperationStatus.Success, response.Status);
        await using var verify = fixture.CreateContext();
        var fact = Assert.Single(await verify.NotificationOccurrences.Where(x => x.ResourceType == nameof(SecurityMatrix)).ToArrayAsync());
        Assert.Equal(response.Value!.Id, fact.ResourceId); Assert.DoesNotContain("privad", fact.Summary);
        Assert.Equal(2, await verify.UserNotifications.CountAsync(x => x.NotificationOccurrenceId == fact.Id));
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerTheory, InlineData("apply"), InlineData("cancel"), InlineData("concurrent"), Trait("Category", "LiveConnector")]
    public async Task ExceptionBatchEvent194KeepsOneCauseAndWaitsForEveryRealReconciliation(string scenario)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var campaign = new CertificationCampaign { Code = "EV194-EXBATCH", Name = "Excepciones 194", OwnerPersonId = actors.Owner.PersonId };
        setup.Add(campaign); await setup.SaveChangesAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-EX194", Status = CertificationCampaignRunStatuses.PendingVerification,
            OwnerPersonIdSnapshot = actors.Owner.PersonId, FinishedAt = DateTimeOffset.UtcNow };
        var account = new Account { Username = "EXBATCH194", PersonId = actors.Requester.PersonId, Status = "Active",
            TechnicalPlatformId = await setup.TechnicalPlatforms.Select(x => x.Id).SingleAsync() };
        setup.AddRange(run, account); await setup.SaveChangesAsync();
        var secondAccount = new Account { Username = "EXBATCH194-2", PersonId = actors.Owner.PersonId, Status = "Active", TechnicalPlatformId = account.TechnicalPlatformId };
        setup.Add(secondAccount); await setup.SaveChangesAsync();
        var permission = await setup.TechnicalPermissions.SingleAsync();
        var items = new[] { account, secondAccount }.Select((entry, number) => new CertificationItem { SequenceNumber = number + 1,
            CanonicalAccessKey = $"account:{entry.Id}:permission:{permission.Id}", CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, AccountId = entry.Id,
            PersonId = entry.PersonId, TechnicalPermissionId = permission.Id, BusinessApplicationId = permission.BusinessApplicationId }).ToArray();
        setup.AddRange(items); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var actor = new GovernanceActor(actors.Requester); var tasks = new AccessChangeTaskApplicationService(db, actor);
        var service = new CertificationCampaignApplicationService(db, null!, PartialUpdateSqlFixture.Audit(db), null!, null!, actor, tasks: tasks);
        var request = new CertificationExceptionRequest("Motivo privado del lote", items.Select(x => x.PublicId).ToArray(), 2);
        Assert.Equal(2, (await service.CreateExceptionsAsync(run.PublicId, request)).Created);
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun" && x.Kind == "ProcessStarted").ToArrayAsync());
        var roots = await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessPolicyException)).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, roots.Length);
        if (scenario == "cancel")
        {
            var queue = new ExecutionQueueService(db, actor);
            foreach (var root in roots) await queue.CancelByInternalIdAsync(root.Id, "Cancelar antes de ejecutar");
            await using var cancelled = fixture.CreateContext();
            var notices = await cancelled.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun").ToArrayAsync();
            Assert.Single(notices); Assert.Equal("ProcessResult", notices[0].Kind); Assert.Equal("Warning", notices[0].Severity);
            Assert.Contains("canceladas: 2", notices[0].Summary);
            return;
        }
        if (scenario == "concurrent")
        {
            var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var readers = 0;
            async Task Start(long id)
            {
                await using var worker = new SataxisDbContext(fixture.Options, actor);
                await worker.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
                {
                    await using var transaction = await worker.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
                    var root = await worker.ExecutionQueueItems.SingleAsync(x => x.Id == id);
                    if (Interlocked.Increment(ref readers) == 2) ready.TrySetResult();
                    await ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
                    root.Status = ExecutionQueueStatuses.Running; root.StartedAt = DateTimeOffset.UtcNow;
                    await worker.SaveChangesAsync(); await transaction.CommitAsync();
                });
            }
            await Task.WhenAll(roots.Select(root => Start(root.Id)));
            await using var concurrent = fixture.CreateContext();
            var notices = await concurrent.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun").ToArrayAsync();
            Assert.Single(notices); Assert.Equal("ProcessStarted", notices[0].Kind);
            Assert.Equal(2, await concurrent.ExecutionQueueItems.CountAsync(x => x.EntityType == nameof(AccessPolicyException) && x.Status == ExecutionQueueStatuses.Running));
            return;
        }
        var lifecycle = new AccessPolicyExceptionLifecycleService(db, tasks, PartialUpdateSqlFixture.Audit(db));
        foreach (var root in roots)
        {
            root.Status = ExecutionQueueStatuses.Running; root.StartedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
            Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun" && x.Kind == "ProcessStarted").ToArrayAsync());
            Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyChangeByInternalIdAsync(root.EntityId!.Value, root.Id)).Status);
            await FinishTechnicalNotice194Async(db, root);
        }
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun" && x.Kind == "ProcessResult").ToArrayAsync());
        var consequence = new AccessRemediationTask { TaskNumber = "RMD-EXBATCH194", Status = AccessRemediationStatuses.VerificationPending,
            IsDryRunOnly = false, CreatedBySysUserId = actors.Requester.Id, ExecutedAt = DateTimeOffset.UtcNow };
        db.Add(consequence); await db.SaveChangesAsync();
        db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId = consequence.Id, ExecutionQueueItemId = roots[0].Id }); await db.SaveChangesAsync();
        foreach (var child in await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId.HasValue).ToArrayAsync())
            await FinishTechnicalNotice194Async(db, child);
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun" && x.Kind == "ProcessResult").ToArrayAsync());
        consequence.Status = AccessRemediationStatuses.Verified; consequence.VerifiedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun").ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.Single(facts, x => x.Kind == "ProcessResult" && x.Severity == "Success");
        Assert.DoesNotContain(facts, x => x.Summary.Contains("Motivo privado"));
        Assert.Empty(await verify.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
        Assert.Empty(await verify.NotificationOccurrences.Where(x => x.Kind == "AccessVerificationResult").ToArrayAsync());
        Assert.Equal(2, await verify.ExecutionQueueItems.CountAsync(x => x.EntityType.StartsWith("AccessPolicyExceptionExpiration:") && x.Status == ExecutionQueueStatuses.Scheduled));
    }

    [LiveSqlServerTheory, InlineData("ReportDefinition", false), InlineData("ReportDefinition", true),
        InlineData("MatrixGroup", false), InlineData("MatrixGroup", true), InlineData("MatrixTemplate", false), InlineData("MatrixTemplate", true),
        Trait("Category", "LiveConnector")]
    public async Task RemainingCatalogEvent194PublishesOnlyAfterItsWholeDefinition(string kind, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        if (!governed) await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, kind);
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var tasks = new AccessChangeTaskApplicationService(db, kind == nameof(ReportDefinition) && !governed
            ? new LocalModelChangeTestActor(actors.Requester).ForSubmission() : new GovernanceActor(actors.Requester),
            audit: PartialUpdateSqlFixture.Audit(db));
        if (kind == nameof(ReportDefinition))
        {
            var service = new ReportService(db, tasks: tasks, audit: PartialUpdateSqlFixture.Audit(db));
            var response = await service.CreateDefinitionAsync(new() { Code = "EV194-REPORT", Name = "Reporte 194", Description = "Dato privado 194", QueryType = "LIST_PERSONS" });
            Assert.Equal(UseCaseHttpStatus.Created, response.Status);
            if (governed)
            {
                Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
                var root = await db.ExecutionQueueItems.SingleAsync(); root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
                await service.ApplyDefinitionByInternalTaskIdAsync(root.Id); await service.ApplyDefinitionByInternalTaskIdAsync(root.Id);
                await FinishTechnicalNotice194Async(db, root);
            }
        }
        else if (kind == nameof(MatrixGroup))
        {
            var service = new MatrixGroupManagementService(db, tasks, PartialUpdateSqlFixture.Audit(db));
            Assert.Equal(OperationStatus.Success, (await service.CreateAsync(new MatrixGroup { Name = "Grupo 194", Description = "Dato privado 194" })).Status);
            if (governed)
            {
                Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
                var root = await db.ExecutionQueueItems.SingleAsync(); root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
                await service.ApplyDefinitionByInternalTaskIdAsync(root.Id); await service.ApplyDefinitionByInternalTaskIdAsync(root.Id);
                await FinishTechnicalNotice194Async(db, root);
            }
        }
        else
        {
            var service = new MatrixTemplateApplicationService(db, new MatrixPublicBoundaryService(db), tasks, PartialUpdateSqlFixture.Audit(db));
            Assert.Equal(OperationStatus.Success, (await service.SaveDefinitionAsync(null, new SaveMatrixTemplateRequest(
                "EV194-TEMPLATE", "Plantilla 194", "Dato privado 194", "ByUser", null, null))).Status);
            if (governed)
            {
                Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
                var root = await db.ExecutionQueueItems.SingleAsync(); root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
                await service.ApplyDefinitionByInternalTaskIdAsync(root.Id); await service.ApplyDefinitionByInternalTaskIdAsync(root.Id);
                await FinishTechnicalNotice194Async(db, root);
            }
        }
        await using var verify = fixture.CreateContext();
        var fact = Assert.Single(await verify.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceType == kind).ToArrayAsync());
        Assert.Equal("ProcessResult", fact.Kind); Assert.DoesNotContain("privado", fact.Summary);
        Assert.Single(await verify.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).ToArrayAsync());
        Assert.Empty(await verify.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task ReportGenerationEvent194SeparatesStartFromItsActualDocumentResult(bool fail)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var directory = Directory.CreateTempSubdirectory("sataxis-report-notice-");
        ReportRunDto response;
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = directory.FullName }).Build());
            var service = new ReportService(db, audit: PartialUpdateSqlFixture.Audit(db), artifactStore: store);
            response = await service.GenerateAsync(new("AUD_ACTIVITY", "CSV", FiltersJson: fail ? "{\"reportTimeZone\":\"Zona/Inexistente/194\"}" : "{}"));
            Assert.True(response.Status == (fail ? "Failed" : "Completed"), response.Error);
        }
        finally { directory.Delete(recursive: true); }
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun").ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.Single(facts, x => x.Kind == "ProcessStarted");
        var end = Assert.Single(facts, x => x.Kind == "ProcessResult"); Assert.Equal(fail ? "Error" : "Success", end.Severity);
        Assert.Equal(response.Id, end.ResourceId);
        Assert.DoesNotContain(facts, x => x.Summary.Contains("Zona/Inexistente"));
        Assert.Equal(2, await verify.UserNotifications.CountAsync(x => facts.Select(y => y.Id).Contains(x.NotificationOccurrenceId)));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReportQueueEvent194DoesNotFinishBeforeItsPublishedDocumentAndDoesNotRepeat()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var report = new ReportRun { RunNumber = "RPT-EV194", ReportCode = "LIST_PERSONS", Format = "CSV", Status = "Pending" };
        setup.Add(report); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var queue = new ExecutionQueueService(db, new GovernanceActor(actors.Requester));
        var receipt = await queue.EnqueueAsync(new(ExecutionQueueTypes.ReportGeneration, ExecutionQueueNames.Reports,
            JsonSerializer.Serialize(new { reportId = report.PublicId }), EntityType: nameof(ReportRun), InternalEntityId: report.Id, MaxAttempts: 1));
        Assert.Equal(receipt.Id, (await queue.ClaimNextAsync("evento194", TimeSpan.FromMinutes(5)))!.Id);
        await queue.CompleteByInternalIdAsync(receipt.Id, new(true));
        Assert.Single(await db.NotificationOccurrences.Where(x => x.ExecutionId == receipt.PublicId).ToArrayAsync());
        var current = await db.ReportRuns.SingleAsync(); current.Status = "Completed"; current.Content = "Nombre\r\nPrueba"; current.CompletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(); current.UpdatedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.Where(x => x.ExecutionId == receipt.PublicId).ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.Single(facts, x => x.Kind == "ProcessResult" && x.Severity == "Success");
        Assert.All(facts, x => Assert.StartsWith("independent-process:", x.EventKey));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RemediationBatchEvent194WaitsForItsSelectedTasksWithoutWaitingForAnotherRun()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var campaign = new CertificationCampaign { Code = "EV194-BATCH", Name = "Campaña 194", OwnerPersonId = actors.Owner.PersonId };
        setup.Add(campaign); await setup.SaveChangesAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-EV194", Status = CertificationCampaignRunStatuses.PendingVerification,
            OwnerPersonIdSnapshot = actors.Owner.PersonId, FinishedAt = DateTimeOffset.UtcNow };
        setup.Add(run); await setup.SaveChangesAsync();
        var task = new AccessRemediationTask { TaskNumber = "RMD-EV194", Status = AccessRemediationStatuses.Approved, IsDryRunOnly = false };
        var unrelated = new AccessRemediationTask { TaskNumber = "RMD-OTRO", Status = AccessRemediationStatuses.PendingApproval };
        setup.AddRange(task, unrelated); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var queue = new ExecutionQueueService(db, new GovernanceActor(actors.Requester));
        var receipt = await queue.EnqueueAsync(new(CertificationCampaignQueueJobTypes.RemediateRun, ExecutionQueueNames.PlatformRemediation,
            JsonSerializer.Serialize(new { runId = run.PublicId, taskIds = new[] { task.PublicId } }),
            EntityType: nameof(CertificationCampaignRun), InternalEntityId: run.Id, MaxAttempts: 1));
        Assert.Equal(receipt.Id, (await queue.ClaimNextAsync("evento194", TimeSpan.FromMinutes(5)))!.Id);
        var start = Assert.Single(await db.NotificationOccurrences.Where(x => x.ExecutionId == receipt.PublicId).ToArrayAsync());
        var ownerCopy = await db.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == start.Id && x.RecipientSysUserId == actors.Owner.Id);
        var detail = await new UserNotificationCenterService(db, new GovernanceActor(actors.Owner)).DetailAsync(ownerCopy.PublicId, default);
        Assert.NotNull(detail); Assert.Null(detail.Context); Assert.False(detail.CanOpenOrigin);
        Assert.Equal("Started", detail.Notification.State!.Code);
        await queue.CompleteByInternalIdAsync(receipt.Id, new(true));
        Assert.Single(await db.NotificationOccurrences.Where(x => x.ExecutionId == receipt.PublicId).ToArrayAsync());
        var selected = await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
        selected.Status = AccessRemediationStatuses.VerificationPending; selected.ExecutedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Single(await db.NotificationOccurrences.Where(x => x.ExecutionId == receipt.PublicId).ToArrayAsync());
        selected.Status = AccessRemediationStatuses.Verified; selected.VerifiedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.Where(x => x.ExecutionId == receipt.PublicId).ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.Single(facts, x => x.Kind == "ProcessResult");
        Assert.Equal(AccessRemediationStatuses.PendingApproval, (await verify.AccessRemediationTasks.SingleAsync(x => x.Id == unrelated.Id)).Status);
        Assert.DoesNotContain(await verify.NotificationOccurrences.ToArrayAsync(), x => x.EventKey.StartsWith("queue:"));
    }
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RemediationBatchSingleFinal194IncludesTerminalVerificationFailureWithoutLosingSafety()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(db);
        var campaign = new CertificationCampaign { Code = "BATCH-FAIL194", Name = "Lote con verificación fallida", OwnerPersonId = actors.Owner.PersonId };
        db.Add(campaign); await db.SaveChangesAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-FAIL194",
            Status = CertificationCampaignRunStatuses.PendingVerification, OwnerPersonIdSnapshot = actors.Owner.PersonId, FinishedAt = DateTimeOffset.UtcNow };
        db.Add(run); await db.SaveChangesAsync();
        var access = new AccessRemediationTask { TaskNumber = "RMD-FAIL194", Status = AccessRemediationStatuses.VerificationPending,
            ExecutedAt = DateTimeOffset.UtcNow, IsDryRunOnly = false };
        db.Add(access); await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, new GovernanceActor(actors.Requester));
        var receipt = await queue.EnqueueAsync(new(CertificationCampaignQueueJobTypes.RemediateRun, ExecutionQueueNames.PlatformRemediation,
            JsonSerializer.Serialize(new { runId = run.PublicId, taskIds = new[] { access.PublicId } }),
            EntityType: nameof(CertificationCampaignRun), InternalEntityId: run.Id, MaxAttempts: 1));
        Assert.Equal(receipt.Id, (await queue.ClaimNextAsync("lote194", TimeSpan.FromMinutes(5)))!.Id);
        var verification = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationObservation,
            EntityType = nameof(AccessRemediationTask), EntityId = access.Id, ParentExecutionQueueItemId = receipt.Id, Status = "Retry" };
        db.Add(verification); await db.SaveChangesAsync();
        db.Add(new ExecutionQueueItemResource { ExecutionQueueItemId = verification.Id, ResourceKey = "batch194-verification", ResourceSequence = 1 });
        await db.SaveChangesAsync(); await queue.CompleteByInternalIdAsync(receipt.Id, new(true));
        Assert.False(await db.NotificationOccurrences.AnyAsync(x => x.ExecutionId == receipt.PublicId && x.Kind == "ProcessResult"));
        verification.Status = "Failed"; verification.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var final = Assert.Single(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessResult").ToArrayAsync());
        Assert.Equal(receipt.PublicId, final.SourceId); Assert.Equal("Error", final.Severity);
        Assert.Equal(AccessRemediationStatuses.VerificationPending, access.Status); Assert.Null(access.VerifiedAt);
        Assert.False((await db.Set<ExecutionQueueItemResource>().SingleAsync()).IsDeleted);
        Assert.False(await db.NotificationOccurrences.AnyAsync(x => x.Kind == "ProcessAttention" || x.Kind == "AccessVerificationResult"));
        verification.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Single(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessResult").ToArrayAsync());
    }

}
