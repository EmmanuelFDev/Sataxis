using System.Security.Claims;
using SATAxis.Api.Security;
using SATAxis.Api.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueRealtimeSubscribersTests
{
    [Fact]
    public void TracksDistinctConnectionsAndRemovesOnlyTheDisconnectedClient()
    {
        var subscribers = new ExecutionQueueRealtimeSubscribers();
        Assert.False(subscribers.HasSubscribers);
        var actor = CurrentSysUserService.ForConnection(new ClaimsPrincipal());

        subscribers.Add("primera", actor);
        subscribers.Add("primera", actor);
        subscribers.Add("segunda", actor);
        Assert.True(subscribers.HasSubscribers);

        subscribers.Remove("primera");
        Assert.True(subscribers.HasSubscribers);

        subscribers.Remove("segunda");
        Assert.False(subscribers.HasSubscribers);
    }
}
