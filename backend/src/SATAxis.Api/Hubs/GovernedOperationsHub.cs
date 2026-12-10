using SATAxis.Api.Security;
using SATAxis.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Hubs;

[Authorize]
public sealed class GovernedOperationsHub(GovernedOperationsRealtimeConnections connections) : Hub
{
    public const string GroupName = "governed-operations";

    public override async Task OnConnectedAsync()
    {
        if (Context.User is { } principal) connections.Add(Context.ConnectionId, CurrentSysUserService.ForConnection(principal));
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        connections.Remove(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    public Task VerifyInstallerConnection(string nonce) => InstallerSignalRProbe.ReplyAsync(this, nonce);
}
