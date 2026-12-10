using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueOverallSummaryTests
{
    [Fact]
    public void CompletedParentWithActiveChildrenRemainsOverallRunning()
    {
        var children = Children(total: 53, pending: 46, completed: 7);

        var summary = ExecutionQueueOverallSummaryFactory.Create(
            ExecutionQueueStatuses.Completed,
            100,
            53,
            53,
            "Finalizado correctamente",
            children);

        Assert.Equal(ExecutionQueueStatuses.Running, summary.Status);
        Assert.False(summary.IsTerminal);
        Assert.Equal(13, summary.ProgressPercent);
        Assert.Equal(7, summary.ProgressCurrent);
        Assert.Equal(53, summary.ProgressTotal);
        Assert.Equal("Reconciliación en curso: 7 de 53 trabajos hijos finalizados.", summary.ProgressMessage);
    }

    [Fact]
    public void CompletedParentIsOverallCompletedOnlyWhenEveryChildCompleted()
    {
        var summary = ExecutionQueueOverallSummaryFactory.Create(
            ExecutionQueueStatuses.Completed,
            100,
            53,
            53,
            "Finalizado correctamente",
            Children(total: 53, completed: 53));

        Assert.Equal(ExecutionQueueStatuses.Completed, summary.Status);
        Assert.True(summary.IsTerminal);
        Assert.Equal(100, summary.ProgressPercent);
        Assert.Equal("Reconciliación finalizada correctamente: 53 de 53 trabajos hijos completados.", summary.ProgressMessage);
    }

    [Fact]
    public void CompletedParentReportsRejectedAndFailedChildrenAsOverallFailure()
    {
        var summary = ExecutionQueueOverallSummaryFactory.Create(
            ExecutionQueueStatuses.Completed,
            100,
            53,
            53,
            "Finalizado correctamente",
            Children(total: 53, completed: 51, failed: 1, rejected: 1));

        Assert.Equal(ExecutionQueueStatuses.Failed, summary.Status);
        Assert.True(summary.IsTerminal);
        Assert.Equal(100, summary.ProgressPercent);
        Assert.Equal("Reconciliación finalizada con errores: 51 correctos, 2 fallidos y 0 cancelados.", summary.ProgressMessage);
    }

    [Fact]
    public void HistoricalFailuresCountAsFinishedWithoutMarkingTheOperationAsFailed()
    {
        var children = Children(total: 13, completed: 1, failed: 12) with
        {
            FailedRequiringAttention = 0,
            HistoricalFailed = 12
        };
        var summary = ExecutionQueueOverallSummaryFactory.Create(ExecutionQueueStatuses.Completed, 100, 1, 1, "", children);

        Assert.Equal(ExecutionQueueStatuses.Completed, summary.Status);
        Assert.Equal(13, summary.ProgressCurrent);
        Assert.Contains("Historial de errores: 12.", summary.ProgressMessage);
    }

    private static ExecutionQueueChildSummaryDto Children(
        int total,
        int pending = 0,
        int running = 0,
        int paused = 0,
        int completed = 0,
        int failed = 0,
        int rejected = 0,
        int cancelled = 0)
        => new(
            total,
            pending,
            running,
            paused,
            completed,
            failed,
            rejected,
            cancelled,
            null,
            null);
}
