using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Diagnostics;
using SATAxis.Application.Common;
using SATAxis.Application.Notifications;

namespace SATAxis.Application.Tests;

public sealed class GovernedConflictTests
{
    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    [InlineData(true, null, false)]
    public async Task OnlyAuthenticatedReadersSeeThePublicTaskAndPhase(bool authenticated, bool? granted, bool visible)
    {
        var service = DispatchProxy.Create<IUserNotificationCenterService, ReadPermission>();
        ((ReadPermission)service).Granted = granted;
        await using var provider = new ServiceCollection().AddScoped(_ => service).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = provider };
        if (authenticated) context.User = new ClaimsPrincipal(new ClaimsIdentity("test"));
        var id = Guid.NewGuid();
        var conflict = new ResourceVersionConflictException("Destino en verificación", "DestinationVerification",
            new(id, "access", "VerificationPending"));
        var body = JsonSerializer.SerializeToElement(await GovernedConflict.ResponseAsync(context, conflict));
        Assert.Equal("DestinationVerification", body.GetProperty("conflictCause").GetString());
        Assert.Equal(visible, body.GetRawText().Contains(id.ToString(), StringComparison.Ordinal));
        var task = body.GetProperty("blockingOperation");
        if (!visible) { Assert.Equal(JsonValueKind.Null, task.ValueKind); return; }
        Assert.Equal(id, task.GetProperty("id").GetGuid());
        Assert.Equal("access", task.GetProperty("kind").GetString());
        Assert.Equal("VerificationPending", task.GetProperty("phase").GetString());
    }

    public class ReadPermission : DispatchProxy
    {
        public bool? Granted { get; set; }
        protected override object Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Assert.Equal(nameof(IUserNotificationCenterService.CanConsultAccessChangesAsync), targetMethod!.Name);
            return Task.FromResult(Granted ?? throw new InvalidOperationException("Permiso no disponible"));
        }
    }
}
