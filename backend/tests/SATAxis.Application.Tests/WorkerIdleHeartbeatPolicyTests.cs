using SATAxis.Worker;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class WorkerIdleHeartbeatPolicyTests
{
    [Fact]
    public void IdleHeartbeatWaitsTwentySecondsWithoutStateChange()
    {
        var policy = new WorkerIdleHeartbeatPolicy();
        var now = DateTimeOffset.UtcNow;

        Assert.True(policy.ShouldPublish("Idle", 4, 1, now));
        policy.MarkPublished("Idle", 4, 1, now);
        Assert.False(policy.ShouldPublish("Idle", 4, 1, now.AddSeconds(5)));
        Assert.False(policy.ShouldPublish("Idle", 4, 1, now.AddSeconds(19)));
        Assert.True(policy.ShouldPublish("Idle", 4, 1, now.AddSeconds(20)));
        Assert.True(policy.ShouldPublish("Idle", 4, 1, now.AddSeconds(-1)));
    }

    [Fact]
    public void StateAndConfigurationChangesArePublishedImmediately()
    {
        var policy = new WorkerIdleHeartbeatPolicy();
        var now = DateTimeOffset.UtcNow;
        policy.MarkPublished("Idle", 4, 1, now);

        Assert.True(policy.ShouldPublish("Paused", 4, 1, now.AddSeconds(1)));
        Assert.True(policy.ShouldPublish("Standby", 4, 1, now.AddSeconds(1)));
        Assert.True(policy.ShouldPublish("Idle", 2, 1, now.AddSeconds(1)));
        Assert.True(policy.ShouldPublish("Idle", 4, 2, now.AddSeconds(1)));
    }

    [Fact]
    public void ResetForcesHeartbeatAfterSupervisorCommandOrFailedPublication()
    {
        var policy = new WorkerIdleHeartbeatPolicy();
        var now = DateTimeOffset.UtcNow;
        policy.MarkPublished("Idle", 4, 1, now);
        policy.Reset();

        Assert.True(policy.ShouldPublish("Idle", 4, 1, now.AddSeconds(1)));
    }
}
