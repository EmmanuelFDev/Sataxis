using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerFact]
    public async Task RejectingAccessApprovalRestoresPreviousReviewStateAndReopeningResumesRemediation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await using var db = fixture.CreateContext();
        var prepared = await PrepareRequesterCaseAsync(db, seed, "Parent", false);
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == prepared.TaskId);
        var deviation = await TrackRemediationDeviationAsync(db, task, "RECHAZO", AccessDeviationStatuses.InReview);
        var sibling = await TrackRemediationDeviationAsync(db, task, "SEGUNDA-DETECCION", AccessDeviationStatuses.InReview);
        task.AccessDeviationId = deviation.Id;
        deviation.Status = AccessDeviationStatuses.PendingRemediation;
        await db.SaveChangesAsync();
        Assert.Equal(deviation.AccessDeviationCaseId, sibling.AccessDeviationCaseId);
        var workflow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);
        var service = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, new RequesterActor(prepared.Other));

        var rejected = await service.RejectAsync(task.PublicId, "Rechazo de prueba", workflowId: workflow.PublicId, expectedLevel: 1);

        Assert.Equal(AccessRemediationStatuses.Rejected, rejected!.Status);
        Assert.Equal("Rejected", (await db.ApprovalWorkflowDecisions.SingleAsync()).Decision);
        await using var check = fixture.CreateContext();
        var tracking = await check.AccessDeviationCases.SingleAsync(x => x.Id == deviation.AccessDeviationCaseId);
        Assert.Equal(AccessDeviationStatuses.InReview, tracking.Status);
        Assert.Equal(deviation.ResolutionNotes, tracking.ResolutionNotes);
        Assert.Equal(sibling.SourceEvidenceAt!.Value, tracking.LastEvidenceAt);
        Assert.Null(tracking.ResolvedAt);
        var history = JsonSerializer.Deserialize<AccessDeviationStateChange[]>(tracking.StateHistoryJson)!;
        Assert.Equal(AccessDeviationStatuses.PendingRemediation, history[^1].PreviousStatus);
        Assert.Equal(AccessDeviationStatuses.InReview, history[^1].Status);
        var detections = await check.AccessDeviations.Where(x => x.AccessDeviationCaseId == tracking.Id).ToArrayAsync();
        Assert.Equal(2, detections.Length);
        Assert.All(detections, item => Assert.Equal(AccessDeviationStatuses.InReview, item.Status));

        await service.ReopenAsync(task.PublicId, "Reapertura de prueba");
        await check.Entry(tracking).ReloadAsync();
        Assert.Equal(AccessDeviationStatuses.PendingRemediation, tracking.Status);
    }

    [Theory]
    [InlineData("None", AccessDeviationStatuses.PendingRemediation, AccessDeviationStatuses.Open)]
    [InlineData("Active", AccessDeviationStatuses.PendingRemediation, AccessDeviationStatuses.PendingRemediation)]
    [InlineData("UnknownEffect", AccessDeviationStatuses.PendingRemediation, AccessDeviationStatuses.PendingRemediation)]
    [InlineData("None", AccessDeviationStatuses.AcceptedRisk, AccessDeviationStatuses.AcceptedRisk)]
    public async Task CancellingQueuedRemediationRestoresOnlyAnUnblockedDeviation(
        string siblingState, string beforeCancellation, string expected)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        await using var db = fixture.CreateContext();
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var job = await db.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
        var deviation = await TrackRemediationDeviationAsync(db, task, "CANCELACION", AccessDeviationStatuses.Open);
        task.AccessDeviationId = deviation.Id;
        task.Status = AccessRemediationStatuses.PendingExecution;
        job.Status = ExecutionQueueStatuses.Queued;
        job.Attempts = 0;
        deviation.Status = beforeCancellation;
        if (siblingState != "None")
        {
            var sibling = await TrackRemediationDeviationAsync(db, task, "SEGUNDA-DETECCION", beforeCancellation);
            db.AccessRemediationTasks.Add(new AccessRemediationTask
            {
                TaskNumber = "TAREA-RELACIONADA",
                AccessDeviationId = sibling.Id,
                Status = siblingState == "Active" ? AccessRemediationStatuses.Approved : AccessRemediationStatuses.Failed,
                IsDryRunOnly = false,
                ResultSummary = "{}"
            });
        }
        await db.SaveChangesAsync();

        var cancelled = await new ExecutionQueueService(db).CancelByInternalIdAsync(job.Id, "Cancelación de prueba");

        Assert.Equal(ExecutionQueueStatuses.Cancelled, cancelled!.Status);
        Assert.Equal(AccessRemediationStatuses.Cancelled, task.Status);
        await using var check = fixture.CreateContext();
        Assert.Equal(expected, (await check.AccessDeviationCases.SingleAsync(x => x.Id == deviation.AccessDeviationCaseId)).Status);
        Assert.All(await check.AccessDeviations.Where(x => x.AccessDeviationCaseId == deviation.AccessDeviationCaseId).ToArrayAsync(),
            item => Assert.Equal(expected, item.Status));
    }

    private static async Task<AccessDeviation> TrackRemediationDeviationAsync(
        SATAxis.Infrastructure.Data.SataxisDbContext db, AccessRemediationTask task, string number, string status)
    {
        var evidenceAt = DateTimeOffset.UtcNow.AddMinutes(-2);
        var deviation = new AccessDeviation
        {
            DeviationNumber = number,
            DeviationType = AccessDeviationTypes.UnauthorizedAccess,
            Status = status,
            PersonId = task.PersonId,
            AccountId = task.AccountId,
            ConnectorId = task.ConnectorId,
            BusinessApplicationId = task.BusinessApplicationId,
            TechnicalPermissionId = task.TechnicalPermissionId,
            SourceEvidenceAt = evidenceAt,
            SourceDetectedAt = evidenceAt,
            ResolutionNotes = "Revisión previa de prueba."
        };
        db.AccessDeviations.Add(deviation);
        await db.SaveChangesAsync();
        return deviation;
    }

    [Theory]
    [InlineData(false, false, true, AccessDeviationStatuses.PendingRemediation, AccessDeviationStatuses.Remediated)]
    [InlineData(true, false, true, AccessDeviationStatuses.PendingRemediation, AccessDeviationStatuses.Remediated)]
    [InlineData(false, false, false, AccessDeviationStatuses.PendingRemediation, AccessDeviationStatuses.PendingRemediation)]
    [InlineData(false, true, true, AccessDeviationStatuses.PendingRemediation, AccessDeviationStatuses.PendingRemediation)]
    [InlineData(false, false, true, AccessDeviationStatuses.AcceptedRisk, AccessDeviationStatuses.AcceptedRisk)]
    [InlineData(false, false, true, AccessDeviationStatuses.FalsePositive, AccessDeviationStatuses.FalsePositive)]
    [InlineData(false, false, true, AccessDeviationStatuses.Closed, AccessDeviationStatuses.Closed)]
    public async Task CompletionResolvesOnlyActiveDeviationAfterProductiveVerification(
        bool role, bool dryRun, bool verified, string initialStatus, string expectedStatus)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role);
        await using var db = fixture.CreateContext();
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var deviation = new AccessDeviation
        {
            DeviationNumber = "DES-" + Guid.NewGuid().ToString("N"),
            DeviationType = AccessDeviationTypes.UnauthorizedAccess,
            Status = initialStatus,
            AccountId = task.AccountId,
            BusinessApplicationId = task.BusinessApplicationId,
            ConnectorId = task.ConnectorId,
            TechnicalRoleId = task.TechnicalRoleId,
            TechnicalPermissionId = task.TechnicalPermissionId,
            SourceDetectedAt = DateTimeOffset.UtcNow.AddMinutes(-2),
            SourceEvidenceAt = DateTimeOffset.UtcNow.AddMinutes(-2),
            ResolutionNotes = "Decisión anterior que debe conservarse cuando no corresponde cerrar."
        };
        db.Add(deviation);
        await db.SaveChangesAsync();
        task.AccessDeviationId = deviation.Id;
        task.IsDryRunOnly = dryRun;
        await db.SaveChangesAsync();
        var verifiedAt = DateTimeOffset.UtcNow;
        var writes = 0;
        var completion = new AccessImpactService.AccessRemediationCompletion(
            AccessImpactService.CompletionAuthority(task), seed.AccountId, async (current, ct) =>
            {
                writes++;
                if (verified)
                    await ApplyVerifiedAsync(db, current, seed, verifiedAt, ct);
                else
                    current.Status = AccessRemediationStatuses.Failed;
                if (writes == 1 && verified && !dryRun && initialStatus == AccessDeviationStatuses.PendingRemediation)
                {
                    await using var writer = fixture.CreateContext();
                    var concurrent = await writer.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId, ct);
                    concurrent.Comment = "Nota concurrente preservada.";
                    await writer.SaveChangesAsync(ct);
                }
            });
        var service = Service(db);
        var request = Request(seed) with { IsDryRun = dryRun };
        var first = await service.PersistAccessRemediationCompletionAsync(seed.TaskId, completion, request, Owner(seed), CreateRun);
        var repeated = await service.PersistAccessRemediationCompletionAsync(seed.TaskId, completion, request, Owner(seed), CreateRun);
        Assert.Equal(first.Run.Id, repeated.Run.Id);

        await using var check = fixture.CreateContext();
        var saved = await check.AccessDeviations.SingleAsync(x => x.Id == deviation.Id);
        var tracking = await check.AccessDeviationCases.SingleAsync(x => x.Id == saved.AccessDeviationCaseId);
        Assert.Equal(expectedStatus, saved.Status);
        Assert.Equal(expectedStatus, tracking.Status);
        Assert.Single(await check.AutomatedRemediationRuns.Where(x => x.AccessRemediationTaskId == seed.TaskId).ToArrayAsync());
        if (expectedStatus == AccessDeviationStatuses.Remediated)
        {
            Assert.Equal(2, writes);
            Assert.Equal(verifiedAt, saved.SourceEvidenceAt);
            Assert.Equal(verifiedAt, tracking.LastEvidenceAt);
            Assert.NotNull(tracking.ResolvedAt);
            Assert.Contains("evidencia-externa", saved.ResolutionNotes);
        }
        else
            Assert.Equal("Decisión anterior que debe conservarse cuando no corresponde cerrar.", saved.ResolutionNotes);
    }
}
