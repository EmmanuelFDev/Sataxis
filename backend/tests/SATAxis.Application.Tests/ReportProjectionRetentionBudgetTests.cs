using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class ReportProjectionRetentionBudgetTests
{
    [Fact]
    public void ReaderWindowsCannotResetTheLimitOnRetainedResults()
    {
        var value=new string('x',3_000_000);
        using var retained=ReportProjectionRetentionBudget.Begin();
        using(ReportReadBudget.Begin()) ReportProjectionRetentionBudget.Charge(value);
        using(ReportReadBudget.Begin()) ReportProjectionRetentionBudget.Charge(value);
        using(ReportReadBudget.Begin()) Assert.Throws<InvalidOperationException>(()=>ReportProjectionRetentionBudget.Charge(value));
        Assert.True(retained.Exceeded);
    }

    [Fact]
    public void InputAndRetainedJsonHaveIndependentBudgets()
    {
        using var input=ReportReadBudget.Begin();
        using var retained=ReportProjectionRetentionBudget.Begin();
        input.Charge(12*1024*1024);
        retained.ChargeBytes(12*1024*1024);
        Assert.False(input.WindowExceeded);
        Assert.False(retained.Exceeded);
        Assert.Throws<InvalidOperationException>(()=>retained.ChargeBytes(5*1024*1024));
        Assert.False(input.WindowExceeded);
    }

    [Fact]
    public void SharedProjectorsKeepTheCallersLimitAndAlsoHaveAFallbackLimit()
    {
        using(var outer=ReportProjectionRetentionBudget.Begin())
        {
            using var nested=ReportProjectionRetentionBudget.BeginIfNone();
            Assert.Null(nested);
            outer.ChargeBytes(12*1024*1024);
            Assert.Throws<InvalidOperationException>(()=>ReportProjectionRetentionBudget.Charge(new string('x',3_000_000)));
            Assert.True(outer.Exceeded);
        }
        using var fallback=ReportProjectionRetentionBudget.BeginIfNone();
        Assert.NotNull(fallback);
        Assert.Throws<InvalidOperationException>(()=>fallback.ChargeBytes(17*1024*1024));
    }
}
