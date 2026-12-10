using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class DeviationRemediationResolutionSqlTests
{
    [Theory]
    [InlineData(AccessRemediationStatuses.Cancelled, AccessRemediationStatuses.Created)]
    [InlineData(AccessRemediationStatuses.Rejected, AccessRemediationStatuses.Approved)]
    public async Task ExactDeviationFilterAndPendingTaskProtectResolution(string withdrawnStatus, string reopenedStatus)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var deviation = new AccessDeviation { DeviationNumber = "SAP-RES-1", Status = "PendingRemediation" };
        var other = new AccessDeviation { DeviationNumber = "SAP-RES-2", Status = "Open" };
        db.AddRange(deviation, other);
        await db.SaveChangesAsync();
        var task = new AccessRemediationTask { TaskNumber = "SAP-RES-T1", AccessDeviationId = deviation.Id, Status = "PendingApproval" };
        db.AddRange(task, new AccessRemediationTask { TaskNumber = "SAP-RES-T2", AccessDeviationId = other.Id, Status = "PendingExecution" });
        await db.SaveChangesAsync();
        var tasks = new AccessRemediationTaskService(db, null!, null!, null!);
        var page = await tasks.ListOperationalPageAsync(new(AccessDeviationId: deviation.PublicId), 1, 1);
        Assert.Equal(task.PublicId, Assert.Single(page.Items).Id);
        Assert.Equal(1, page.Total);
        Assert.Empty((await tasks.ListOperationalPageAsync(new(AccessDeviationId: Guid.NewGuid()), 1, 1)).Items);
        var service = new AccessReconciliationService(db, PartialUpdateSqlFixture.Audit(db));
        var request = new AccessDeviationActionRequest(Comment: "Fundamento de prueba") { RowVersion = deviation.RowVersion };
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.AcceptRiskAsync(deviation.PublicId, request));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.MarkFalsePositiveAsync(deviation.PublicId, request));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.AssignAccessDeviationAsync(deviation.PublicId, request));
        Assert.Equal("PendingRemediation", (await db.AccessDeviations.SingleAsync(x => x.Id == deviation.Id)).Status);
        Assert.Empty(await db.AuditLogs.ToArrayAsync());
        // El rollback del comando limpia el tracker; representar la siguiente solicitud con datos actuales.
        foreach (var (status, expected) in new[]
        {
            (withdrawnStatus, AccessDeviationStatuses.Open),
            (reopenedStatus, AccessDeviationStatuses.PendingRemediation),
            (withdrawnStatus, AccessDeviationStatuses.Open)
        })
        {
            db.ChangeTracker.Clear();
            // Cargar la detección sin su Caso reproduce una solicitud independiente.
            var trackedDeviation = await db.AccessDeviations.SingleAsync(x => x.Id == deviation.Id);
            var currentTask = await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
            currentTask.Status = status;
            await db.SaveChangesAsync();
            Assert.Equal(expected, trackedDeviation.Status);
            Assert.Equal(expected, (await db.AccessDeviationCases.SingleAsync(x => x.Id == trackedDeviation.AccessDeviationCaseId)).Status);
            Assert.Equal(2, await db.AccessDeviationDetections.CountAsync());
        }
        var currentDeviation = await db.AccessDeviations.SingleAsync(x => x.Id == deviation.Id);
        Assert.Equal("Open", currentDeviation.Status);
        request = request with { RowVersion = currentDeviation.RowVersion };
        await service.AssignAccessDeviationAsync(deviation.PublicId, request);
        Assert.Equal("InReview", (await db.AccessDeviations.SingleAsync(x => x.Id == deviation.Id)).Status);
        var audit = Assert.Single(await db.AuditLogs.ToArrayAsync());
        Assert.Equal("AccessDeviationInReview", audit.Action);
        Assert.Equal(request.Comment, audit.Justification);
        Assert.NotEqual("{}", audit.OperationReasonContextJson);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }
}
