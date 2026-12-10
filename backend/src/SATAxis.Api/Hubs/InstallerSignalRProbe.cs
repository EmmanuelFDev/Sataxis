using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.SignalR;

namespace SATAxis.Api.Hubs;

internal static class InstallerSignalRProbe
{
    internal static async Task ReplyAsync(Hub hub, string nonce)
    {
        if (!Guid.TryParseExact(nonce, "N", out _))
            throw new HubException("El identificador de la prueba de instalación no es válido.");

        var ct = hub.Context.ConnectionAborted;
        var permissions = hub.Context.GetHttpContext()?.RequestServices.GetService<IResourcePermissionEvaluator>();
        if (permissions is null || !(await permissions.ReadCurrentAsync(ct)).Contains(ConfigurationPermissions.VerifyInstallerConnectivity, StringComparer.Ordinal))
            throw new HubException("El usuario no tiene permiso para verificar la conectividad del instalador.");

        await hub.Clients.Caller.SendAsync("InstallerProbeReceived", nonce, ct);
    }
}
