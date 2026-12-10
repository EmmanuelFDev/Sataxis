using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueLogLevelPolicyTests
{
    [Theory]
    [InlineData("Debug", "Information", false)]
    [InlineData("Information", "Information", true)]
    [InlineData("Warning", "Information", true)]
    [InlineData("Error", "Information", true)]
    [InlineData("Trace", "Debug", false)]
    [InlineData("Debug", "Debug", true)]
    [InlineData("Information", "Warning", false)]
    [InlineData("Critical", "Warning", true)]
    [InlineData("Error", "None", false)]
    [InlineData("Debug", "invalid", false)]
    [InlineData("NovelLevel", "Information", true)]
    public void AppliesConfiguredThresholdWithoutHidingUnknownEvents(
        string level, string minimum, bool expected)
    {
        Assert.Equal(expected, ExecutionQueueLogLevelPolicy.ShouldWrite(level, minimum));
    }
}
