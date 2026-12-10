using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, "retry"), InlineData(true, "retry")]
    [InlineData(false, "pause"), InlineData(true, "pause")]
    [InlineData(false, "lease"), InlineData(true, "lease")]
    public async Task ProcessCycleEvent194KeepsItsFirstStartThroughTechnicalRecovery(bool connectorCapture, string recovery)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var connector = await setup.Connectors.SingleAsync();
        var report = new ReportRun { RunNumber = "RPT-CYCLE194", ReportCode = "LIST_PERSONS", Format = "CSV", Status = "Pending" };
        setup.Add(report); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var queue = new ExecutionQueueService(db, new GovernanceActor(actors.Requester));
        var receipt = await queue.EnqueueAsync(new(connectorCapture ? ExecutionQueueTypes.ConnectorRead : ExecutionQueueTypes.ReportGeneration,
            connectorCapture ? ExecutionQueueNames.Imports : ExecutionQueueNames.Reports,
            connectorCapture ? JsonSerializer.Serialize(new { connectorId = connector.PublicId }) : JsonSerializer.Serialize(new { reportId = report.PublicId }),
            EntityType: connectorCapture ? nameof(Connector) : nameof(ReportRun), InternalEntityId: connectorCapture ? connector.Id : report.Id, MaxAttempts: 3));
        Assert.Equal(receipt.Id, (await queue.ClaimNextAsync("cycle194", TimeSpan.FromMinutes(5)))!.Id);
        var first = Assert.Single(await db.NotificationOccurrences.Where(x => x.ExecutionId == receipt.PublicId && x.Kind == "ProcessStarted").ToArrayAsync());
        var copy = await db.UserNotifications.FirstAsync(x => x.NotificationOccurrenceId == first.Id);
        copy.IsRead = true; copy.IsArchived = true; copy.ReadAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var readAt = copy.ReadAt;
        if (recovery == "retry")
        {
            await queue.CompleteByInternalIdAsync(receipt.Id, new(false, ErrorMessage: "Fallo transitorio de prueba", Retryable: true));
            Assert.Equal(ExecutionQueueStatuses.Retry, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == receipt.Id)).Status);
        }
        else if (recovery == "pause")
        {
            await queue.PauseAsync(receipt.PublicId, "Pausa durante ejecución");
            await queue.CompleteOwnedByInternalIdAsync(receipt.Id, "cycle194", new(false, ErrorCode: "EXECUTION_CONTROL_REQUESTED"));
            Assert.Equal(ExecutionQueueStatuses.Paused, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == receipt.Id)).Status);
            await queue.ResumeAsync(receipt.PublicId, "Continuar el mismo proceso");
        }
        else
        {
            var expired = await db.ExecutionQueueItems.SingleAsync(x => x.Id == receipt.Id);
            expired.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-1); expired.LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-10);
            await db.SaveChangesAsync();
            Assert.Equal(1, await queue.RecoverStaleRunningItemsAsync());
        }
        var pending = await db.ExecutionQueueItems.SingleAsync(x => x.Id == receipt.Id);
        Assert.NotEqual(ExecutionQueueStatuses.Failed, pending.Status);
        pending.AvailableAt = DateTimeOffset.UtcNow.AddSeconds(-1); await db.SaveChangesAsync();
        var reclaimed = await queue.ClaimNextAsync("cycle194", TimeSpan.FromMinutes(5));
        Assert.NotNull(reclaimed); Assert.Equal(receipt.Id, reclaimed.Id);
        Assert.Equal(2, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == receipt.Id)).Attempts);
        Assert.Single(await db.NotificationOccurrences.Where(x => x.ExecutionId == receipt.PublicId && x.Kind == "ProcessStarted").ToArrayAsync());
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.ExecutionId == receipt.PublicId && (x.Kind == "ProcessResult" || x.Kind == "ConnectorFailure")).ToArrayAsync());
        if (!connectorCapture)
        {
            var document = await db.ReportRuns.SingleAsync(x => x.Id == report.Id);
            document.Status = "Completed"; document.Content = "Nombre\r\nJuan"; document.CompletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        await queue.CompleteOwnedByInternalIdAsync(receipt.Id, "cycle194", new(true));
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.Where(x => x.ExecutionId == receipt.PublicId).ToArrayAsync();
        Assert.Single(facts, x => x.Kind == "ProcessStarted"); Assert.Single(facts, x => x.Kind == "ProcessResult");
        Assert.Equal(recovery == "pause" ? 2 : 0, facts.Count(x => x.Kind == "ProcessControl"));
        var retained = await verify.UserNotifications.SingleAsync(x => x.PublicId == copy.PublicId);
        Assert.True(retained.IsRead); Assert.True(retained.IsArchived); Assert.Equal(readAt, retained.ReadAt);
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task RemediationSummaryEvent194CountsAccountsOnceAndKeepsEveryTaskResult(bool mixed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var campaign = new CertificationCampaign { Code = "COUNT194", Name = "Remediación por Cuenta", OwnerPersonId = actors.Owner.PersonId };
        setup.Add(campaign); await setup.SaveChangesAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-COUNT194",
            Status = CertificationCampaignRunStatuses.PendingVerification, FinishedAt = DateTimeOffset.UtcNow, OwnerPersonIdSnapshot = actors.Owner.PersonId };
        var platform = await setup.TechnicalPlatforms.SingleAsync();
        var accounts = Enumerable.Range(0, 50).Select(i => new Account { Username = "count194-" + i, PersonId = actors.Requester.PersonId, TechnicalPlatformId = platform.Id }).ToArray();
        setup.Add(run); setup.AddRange(accounts); await setup.SaveChangesAsync();
        var selected = accounts.SelectMany((account, i) => Enumerable.Range(0, 2).Select(j => new AccessRemediationTask {
            TaskNumber = $"COUNT194-{i}-{j}", AccountId = account.Id, Status = AccessRemediationStatuses.Approved, IsDryRunOnly = false })).ToArray();
        var unrelated = new AccessRemediationTask { TaskNumber = "COUNT194-UNRELATED", Status = AccessRemediationStatuses.PendingApproval };
        setup.AddRange(selected); setup.Add(unrelated); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var queue = new ExecutionQueueService(db, new GovernanceActor(actors.Requester));
        var receipt = await queue.EnqueueAsync(new(CertificationCampaignQueueJobTypes.RemediateRun, ExecutionQueueNames.PlatformRemediation,
            JsonSerializer.Serialize(new { runId = run.PublicId, taskIds = selected.Select(x => x.PublicId).ToArray() }),
            EntityType: nameof(CertificationCampaignRun), InternalEntityId: run.Id, MaxAttempts: 1));
        Assert.Equal(receipt.Id, (await queue.ClaimNextAsync("counts194", TimeSpan.FromMinutes(5)))!.Id);
        await queue.CompleteOwnedByInternalIdAsync(receipt.Id, "counts194", new(true));
        var tasks = await db.AccessRemediationTasks.Where(x => x.Id != unrelated.Id).OrderBy(x => x.Id).ToArrayAsync();
        foreach (var task in tasks)
        {
            var index = Array.FindIndex(accounts, x => x.Id == task.AccountId);
            task.Status = mixed ? (index % 6) switch {
                0 or 5 => AccessRemediationStatuses.Verified, 1 => AccessRemediationStatuses.Failed,
                2 => AccessRemediationStatuses.Rejected, 3 => AccessRemediationStatuses.Cancelled, _ => AccessRemediationStatuses.Closed
            } : index < 45 ? AccessRemediationStatuses.Verified : AccessRemediationStatuses.Failed;
            task.IsDryRunOnly = mixed && index % 6 == 5;
            if (task.Status == AccessRemediationStatuses.Verified) task.VerifiedAt = DateTimeOffset.UtcNow;
        }
        await db.SaveChangesAsync();
        await using var verify = fixture.CreateContext();
        var result = Assert.Single(await verify.NotificationOccurrences.Where(x => x.ExecutionId == receipt.PublicId && x.Kind == "ProcessResult").ToArrayAsync());
        Assert.Equal("Error", result.Severity);
        Assert.Contains(mixed ? "Cuentas: 50; correctas: 9; con errores: 9; rechazadas: 8; canceladas: 8; con advertencias: 16"
            : "Cuentas: 50; correctas: 45; con errores: 5; rechazadas: 0; canceladas: 0; con advertencias: 0", result.Summary);
        Assert.Contains(mixed ? "Tareas: 100; correctas: 18; con errores: 18; rechazadas: 16; canceladas: 16; con advertencias: 32"
            : "Tareas: 100; correctas: 90; con errores: 10", result.Summary);
        Assert.Equal(2, await verify.NotificationOccurrences.CountAsync(x => x.ExecutionId == receipt.PublicId));
        Assert.Equal(2, await verify.NotificationOccurrences.CountAsync());
        Assert.Equal(AccessRemediationStatuses.PendingApproval, (await verify.AccessRemediationTasks.SingleAsync(x => x.Id == unrelated.Id)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task HumanCertificationReviewEvent194HasItsOwnFactWithoutAnotherEvaluationOrPhysicalVerification()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var campaign = new CertificationCampaign { Code = "HUMAN194", Name = "Revisión humana", OwnerPersonId = actors.Owner.PersonId };
        setup.Add(campaign); await setup.SaveChangesAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-HUMAN194",
            OwnerPersonIdSnapshot = actors.Owner.PersonId, Status = CertificationCampaignRunStatuses.PendingVerification, FinishedAt = DateTimeOffset.UtcNow };
        setup.Add(run); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var current = await db.CertificationCampaignRuns.SingleAsync(x => x.Id == run.Id);
        current.VerifiedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var fact = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun").ToArrayAsync());
        Assert.Equal("Verificación humana de Certificación registrada - CERT-HUMAN194", fact.Title); Assert.Equal("ProcessResult", fact.Kind);
        Assert.Equal(run.PublicId, fact.ResourceId); Assert.Contains("verificación humana", fact.Summary);
        var copy = await db.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == fact.Id && x.RecipientSysUserId == actors.Owner.Id);
        copy.IsRead = true; copy.IsArchived = true; copy.ReadAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        current.NotEvaluableCount = 1; await db.SaveChangesAsync();
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun").ToArrayAsync());
        Assert.Equal(2, await verify.UserNotifications.CountAsync(x => x.NotificationOccurrenceId == fact.Id));
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        var retained = await verify.UserNotifications.SingleAsync(x => x.PublicId == copy.PublicId);
        Assert.True(retained.IsRead); Assert.True(retained.IsArchived);
    }
}
