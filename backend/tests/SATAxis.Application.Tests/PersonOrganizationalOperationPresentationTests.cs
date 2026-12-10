using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class PersonOrganizationalOperationPresentationTests
{
    [Theory]
    [InlineData("Scheduled", "OrganizationalAccessScheduled", "Aplicación de accesos en espera")]
    [InlineData("Queued", "OrganizationalAccessPending", "Aplicación de accesos pendiente")]
    [InlineData("Paused", "OrganizationalAccessPending", "Aplicación de accesos pendiente")]
    [InlineData("Running", "OrganizationalAccessRunning", "Aplicando accesos")]
    [InlineData("Retry", "OrganizationalAccessRetry", "Reintentando aplicación de accesos")]
    public void CancelledOldWorkDoesNotMaskRemainingAccessWork(string status, string state, string label)
    {
        var failed = status is "Failed" or "Rejected";
        var summary = GovernedOperationSummaryFactory.Create(Task("Completed"), Guid.NewGuid(), null, null,
            new(2, failed ? 0 : 1, failed ? 1 : 0, 0, 1), ["Cancelled", status]);
        Assert.Equal(state, summary.PresentationState);
        Assert.Equal("Traslado · " + label, summary.Summary);
        Assert.Equal(summary.Summary, GovernedOperationPresentation.Label(summary));
        Assert.True(GovernedOperationSummaryFactory.ShouldExpose(summary));
        Assert.DoesNotContain("Aplicado", summary.Summary);
    }

    [Theory]
    [InlineData("Completed")]
    [InlineData("Cancelled")]
    [InlineData("Rejected")]
    public void TerminalOrganizationalWorkWithoutRemainingEffectsLeavesPendingTasks(string status)
    {
        var summary = GovernedOperationSummaryFactory.Create(Task(status), Guid.NewGuid(), null, null,
            new(2, 0, 0, 1, 1), ["Completed", "Cancelled"]);
        Assert.False(GovernedOperationSummaryFactory.ShouldExpose(summary));
    }

    [Theory]
    [InlineData("PrimaryMovement", "Traslado")]
    [InlineData("CompensateMovement", "Vuelta")]
    [InlineData("CancelMovement", "Cancelación del traslado")]
    [InlineData("CancelScheduledReturn", "Cancelación de la vuelta")]
    [InlineData("CancelScheduledClosure", "Cancelación del retiro")]
    [InlineData("PhysicalFutureCancellation", "Cancelación de la asignación")]
    public void PendingApprovalNamesTheActualOrganizationalAction(string variant, string action)
    {
        var task = Task("Paused");
        task.PayloadJson = System.Text.Json.JsonSerializer.Serialize(new { operationVariant = variant });
        var summary = GovernedOperationSummaryFactory.Create(task, Guid.NewGuid(), null, null,
            new GovernedOperationChildSummaryDto(0, 0, 0, 0, 0));
        Assert.Equal(action, summary.ActionLabel);
        Assert.Equal(action + " · Pendiente de aprobación",
            PersonOrganizationalOperationPresentation.Summary(task, "PendingApproval"));
    }

    [Theory]
    [InlineData("Delete", "Retiro")]
    [InlineData("RemoveRelation", "Retiro")]
    [InlineData("UpdateAttributes", "Asignación principal")]
    [InlineData("AssignRelation", "Asignación")]
    public void GenericPersistenceOperationsExposeTheAssignmentDomainVerb(string operationType, string action)
    {
        var task = Task("Queued");
        task.OperationType = operationType;
        var summary = GovernedOperationSummaryFactory.Create(task, Guid.NewGuid(), null, null,
            new GovernedOperationChildSummaryDto(0, 0, 0, 0, 0));

        Assert.Equal(action, summary.ActionLabel);
    }

    [Theory]
    [InlineData(false, "Traslado")]
    [InlineData(true, "Vuelta")]
    public void ScheduledTransitionDoesNotClaimPhysicalAccessWasApplied(bool returning, string action)
    {
        var task = Task("Scheduled");
        task.JobType = ExecutionQueueTypes.AccessModelReconciliation;
        task.PayloadJson = System.Text.Json.JsonSerializer.Serialize(new { isReturn = returning });
        var summary = GovernedOperationSummaryFactory.Create(task, Guid.NewGuid(), null, null, new(0, 0, 0, 0, 0));
        Assert.Equal(action + " · Programado", summary.Summary);
        Assert.False(summary.Applied);
        Assert.True(summary.IsPending);
    }

    [Fact]
    public void ConcurrentFailureAndExecutionKeepBothFactsVisible()
    {
        var summary = GovernedOperationSummaryFactory.Create(Task("Completed"), Guid.NewGuid(), null, null,
            new(3, 1, 1, 0, 1), ["Running", "Failed", "Cancelled"]);
        Assert.Equal("OrganizationalAccessFailedRunning", summary.PresentationState);
        Assert.Equal("Traslado · Aplicando accesos; hay errores", summary.Summary);
        Assert.True(GovernedOperationSummaryFactory.ShouldExpose(summary));
    }

    [Fact]
    public void TechnicalCatalogCancelledChildrenLeavePendingTasksWithoutDiscardingTheirResult()
    {
        var task = Task("Completed");
        task.EntityType = nameof(TechnicalRole);
        task.JobType = ExecutionQueueTypes.RoleModelApplication;
        var summary = GovernedOperationSummaryFactory.Create(task, Guid.NewGuid(), null, null, new(1, 0, 0, 0, 1));
        Assert.Equal("AppliedWithChildren", summary.PresentationState);
        Assert.False(GovernedOperationSummaryFactory.ShouldExpose(summary));
        Assert.Equal("Aplicado con trabajos cancelados", GovernedOperationPresentation.Label(summary));
    }

    [Fact]
    public void QueuedTechnicalProposalNamesTheQueueInsteadOfFallingBackToPending()
    {
        var task = Task(ExecutionQueueStatuses.Queued);
        task.EntityType = nameof(TechnicalRole);
        task.JobType = ExecutionQueueTypes.RoleModelApplication;
        task.OperationType = ExecutionOperationTypes.Create;
        var summary = GovernedOperationSummaryFactory.Create(task, Guid.NewGuid(), null, null,
            new GovernedOperationChildSummaryDto(0, 0, 0, 0, 0));

        Assert.Equal("Queued", summary.PresentationState);
        Assert.Equal("Creación en cola", GovernedOperationPresentation.Label(summary));
    }

    [Theory]
    [InlineData("Failed")]
    [InlineData("Rejected")]
    [InlineData("Cancelled")]
    public void TerminalDerivedResultsRemainHistoricalWhenNoWorkIsLeft(string status)
    {
        var children = new GovernedOperationChildSummaryDto(1, 0, status == "Failed" ? 1 : 0, 0, status == "Cancelled" ? 1 : 0)
        { Rejected = status == "Rejected" ? 1 : 0 };
        var summary = GovernedOperationSummaryFactory.Create(Task("Completed"), Guid.NewGuid(), null, null, children, [status]);
        Assert.False(GovernedOperationSummaryFactory.ShouldExpose(summary));
        Assert.Equal(status, GovernedOperationSummaryFactory.FinalOutcome(summary));
        Assert.True(summary.Applied);
    }

    [Theory]
    [InlineData("RoleModelApplication")]
    [InlineData("PermissionModelApplication")]
    public void FailedTechnicalProposalsStillBlockAndRequireAttention(string jobType)
    {
        var task = Task("Failed"); task.JobType = jobType; task.EntityType = nameof(TechnicalRole);
        var summary = GovernedOperationSummaryFactory.Create(task, Guid.NewGuid(), null, null, new(0, 0, 0, 0, 0));
        Assert.True(GovernedOperationSummaryFactory.ShouldExpose(summary));
        Assert.True(GovernedOperationPresentation.BlocksTechnicalModel(summary));
        Assert.Equal("RequiresAttention", summary.PresentationState);
        Assert.False(summary.Applied);
    }

    [Fact]
    public void PendingVerificationStaysVisibleWithoutClaimingAnUnappliedModelWasApplied()
    {
        var task = Task("Failed"); task.JobType = ExecutionQueueTypes.AccessRemediationExecution;
        var summary = GovernedOperationSummaryFactory.Create(task, Guid.NewGuid(), null, null,
            new GovernedOperationChildSummaryDto(1, 0, 0, 1, 0) { VerificationPending = 1 });
        Assert.True(GovernedOperationSummaryFactory.ShouldExpose(summary));
        Assert.Equal("PendingVerification", summary.PresentationState);
        Assert.False(summary.Applied);
        Assert.DoesNotContain("se aplicó", summary.Summary);
    }

    public static IEnumerable<object[]> ModelProposalJobs => GovernedExecutionQueueJobTypes.All.Select(job => new object[] { job });

    [Theory]
    [MemberData(nameof(ModelProposalJobs))]
    public void FailedGovernedProposalsRemainVisibleUntilTheirResolution(string jobType)
    {
        var task = Task("Failed"); task.JobType = jobType;
        var summary = GovernedOperationSummaryFactory.Create(task, Guid.NewGuid(), null, null, new(0, 0, 0, 0, 0));
        Assert.True(GovernedOperationSummaryFactory.ShouldExpose(summary));
        Assert.Equal("RequiresAttention", summary.PresentationState);
        Assert.False(summary.IsPending);
    }

    [Fact]
    public void FinalTechnicalFailureWithoutAProposalOrVerificationLeavesThePendingProjection()
    {
        var task = Task("Failed"); task.JobType = ExecutionQueueTypes.AccessRemediationExecution;
        var summary = GovernedOperationSummaryFactory.Create(task, Guid.NewGuid(), null, null, new(0, 0, 0, 0, 0));
        Assert.False(GovernedOperationSummaryFactory.ShouldExpose(summary));
        Assert.Equal("Failed", GovernedOperationSummaryFactory.FinalOutcome(summary));
    }

    private static ExecutionQueueItem Task(string status) => new()
    {
        EntityType = nameof(PersonOrganizationalAssignment), JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
        OperationType = ExecutionOperationTypes.Move, Status = status, PayloadJson = "{}"
    };
}
