using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using SATAxis.Domain.Entities;
using SATAxis.Api.Services;
using SATAxis.Api.Security;

namespace SATAxis.Api.Hubs;

[Authorize]
public sealed class ExecutionQueueHub : Hub
{
    private readonly ExecutionQueueRealtimeSubscribers _subscribers;

    public ExecutionQueueHub(ExecutionQueueRealtimeSubscribers subscribers)
    {
        _subscribers = subscribers;
    }

    public override async Task OnConnectedAsync()
    {
        if (Context.User is { } principal)
            _subscribers.Add(Context.ConnectionId, CurrentSysUserService.ForConnection(principal));
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        _subscribers.Remove(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    public Task VerifyInstallerConnection(string nonce) => InstallerSignalRProbe.ReplyAsync(this, nonce);
}
