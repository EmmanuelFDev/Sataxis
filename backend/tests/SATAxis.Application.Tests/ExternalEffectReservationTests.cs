using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ExternalEffectReservationTests
{
    [Fact]
    public void UncertaintySurvivesFailureButNotVerificationOrReadOnlyResolution()
    {
        var work = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            Status = ExecutionQueueStatuses.Running, ResultJson = "{}", Attempts = 1 };
        var task = new AccessRemediationTask { IsDryRunOnly = false, Status = AccessRemediationStatuses.Running };
        Assert.True(ModelChangeAdmissionGuard.HoldsDestination(work, task));
        task.Status = AccessRemediationStatuses.Failed;
        work.Status = ExecutionQueueStatuses.Failed;
        Assert.True(ModelChangeAdmissionGuard.HoldsDestination(work, task));
        task.Status = AccessRemediationStatuses.Verified;
        Assert.False(ModelChangeAdmissionGuard.HoldsDestination(work, task));
        task.Status = AccessRemediationStatuses.VerificationPending;
        work.Status = ExecutionQueueStatuses.Completed;
        Assert.True(ModelChangeAdmissionGuard.HoldsDestination(work, task));
        task.RemediationType = "GovernedAccountResolveOrLink";
        Assert.False(ModelChangeAdmissionGuard.HoldsDestination(work, task));
    }

    [Fact]
    public void AdministrativeClosureDoesNotProveThatTheExternalWriteWasAbsent()
    {
        var work = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            Status = ExecutionQueueStatuses.Cancelled, ResultJson = "{\"externalMutationStarted\":true}", Attempts = 1 };
        var task = new AccessRemediationTask { IsDryRunOnly = false, Status = AccessRemediationStatuses.Cancelled };
        Assert.True(ModelChangeAdmissionGuard.HoldsDestination(work, task));
        work.Status = ExecutionQueueStatuses.Scheduled;
        task.Status = AccessRemediationStatuses.Closed;
        Assert.True(ModelChangeAdmissionGuard.HoldsDestination(work, task));
        work.ResultJson = "{\"externalMutationStarted\":false}";
        Assert.False(ModelChangeAdmissionGuard.HoldsDestination(work, task));
    }

    [Fact]
    public void DestinationSharesPersonAndTargetOrAnExplicitPhysicalWrite()
    {
        var task = new AccessRemediationTask { PersonId = 1, TechnicalPermissionId = 10, AccountTechnicalConnectionId = 11 };
        ModelChangeAdmissionScope[] model = [new(nameof(Position), 3, true), new(nameof(TechnicalPermission), 10, false)];
        Assert.True(ModelChangeAdmissionGuard.TouchesDestination(model, [1], task));
        Assert.False(ModelChangeAdmissionGuard.TouchesDestination(model, [2], task));
        Assert.False(ModelChangeAdmissionGuard.TouchesDestination([new(nameof(TechnicalPermission), 12, false)], [1], task));
        Assert.False(ModelChangeAdmissionGuard.TouchesDestination([new(nameof(Person), 1, true, "person-notes")], [], task));
        Assert.True(ModelChangeAdmissionGuard.TouchesDestination([new(nameof(AccountTechnicalConnection), 11, true)], [], task));
    }
}
