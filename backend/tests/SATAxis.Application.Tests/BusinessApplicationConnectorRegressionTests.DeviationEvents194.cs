using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationConnectorRegressionTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Grant", false), InlineData("Grant", true), InlineData("Revoke", false), InlineData("Revoke", true)]
    public async Task ManualDeviationEvents194WaitForTheirAccessAndKeepOneFinalAcrossItsOutcome(string operation, bool failed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta",
            fixture.CreateContext().Database.GetConnectionString());
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition); var service = ManualService(db, seed.Requester);
            var deviation = await db.AccessDeviations.SingleAsync();
            deviation.DeviationType = operation == "Grant" ? AccessDeviationTypes.MissingRequiredAccess : AccessDeviationTypes.UnauthorizedAccess;
            await db.SaveChangesAsync();
            var response = await service.RequestRemediationAsync(new(deviation.PublicId, null, null, operation + "TechnicalPermission",
                "Acceso directo", IsAutomatic: false, Justification: "Decisión privada de prueba"));
            Assert.NotNull(response.GovernedTask);
            var root = await db.ExecutionQueueItems.SingleAsync();
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceId == root.PublicId && x.Kind == "ProcessResult").ToArrayAsync());
            await ManualApproveAsync(db, root, seed.Approver);
            var result = await service.ApplyByInternalTaskIdAsync(root.Id); Assert.NotNull(result.AccessRemediationTaskId);
            await service.ApplyByInternalTaskIdAsync(root.Id);
            var access = await db.AccessRemediationTasks.SingleAsync();
            Assert.Equal(AccessRemediationStatuses.PendingApproval, access.Status);
            root.Status = ExecutionQueueStatuses.Completed; root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceId == root.PublicId && x.Kind == "ProcessResult").ToArrayAsync());
            var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == access.PublicId && x.IsCurrent);
            Assert.NotNull(await ManualRemediationService(db, seed.Approver).ApproveAsync(access.PublicId, "Acceso revisado", workflowId: flow.PublicId));
            // Frontera del productor: resultado técnico terminal, sin ejecutar el adaptador
            // CommandLine del fixture ni presentar esta simulación como verificación física.
            access = await db.AccessRemediationTasks.SingleAsync();
            access.Status = failed ? AccessRemediationStatuses.Failed : AccessRemediationStatuses.Verified;
            access.ExecutedAt = DateTimeOffset.UtcNow; access.IsDryRunOnly = false;
            if (failed) access.ErrorMessage = "Fallo técnico controlado";
            else access.VerifiedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(); await db.SaveChangesAsync();
            var final = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceId == root.PublicId && x.Kind == "ProcessResult").ToArrayAsync());
            Assert.Equal(failed ? "Error" : "Success", final.Severity);
            Assert.DoesNotContain("Decisión privada", final.Summary);
            Assert.Equal(seed.Requester.Id, Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == final.Id).ToArrayAsync()).RecipientSysUserId);
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessAttention").ToArrayAsync());
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceId == access.PublicId
                && (x.Kind == "AccessExecutionResult" || x.Kind == "AccessVerificationResult")).ToArrayAsync());
            Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
        }
    }
}
