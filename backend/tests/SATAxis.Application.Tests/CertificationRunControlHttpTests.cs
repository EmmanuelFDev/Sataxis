using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class CertificationRunControlHttpTests
{
    [Theory]
    [InlineData("pause", nameof(ICertificationWorkbenchApplicationService.PauseRunAsync))]
    [InlineData("resume", nameof(ICertificationWorkbenchApplicationService.ResumeRunAsync))]
    [InlineData("cancel", nameof(ICertificationWorkbenchApplicationService.CancelRunAsync))]
    public async Task ControlEndpointsBindTheRecordAndValidateItsReasonAndVersion(string action, string method)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddControllers().AddApplicationPart(typeof(CertificationWorkbenchController).Assembly);
        builder.Services.AddAuthentication("Test")
            .AddScheme<AuthenticationSchemeOptions, ControlTestAuthentication>("Test", _ => { });
        builder.Services.AddAuthorization();
        var workbench = DispatchProxy.Create<ICertificationWorkbenchApplicationService, ControlBoundary>();
        builder.Services.AddCatalogContractPermissions();
        var boundary = (ControlBoundary)workbench;
        builder.Services.AddSingleton(workbench);
        builder.Services.AddSingleton(DispatchProxy.Create<ICertificationScopeResolver, UnusedScopeResolver>());

        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var client = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(5) };
        var runId = Guid.NewGuid();
        var path = $"/api/certificationworkbench/runs/{runId}/{action}";
        var valid = new CertificationRunControlRequest("AQIDBAUGBwg=", "Prueba del control de ejecución.");

        using var accepted = await client.PostAsJsonAsync(path, valid);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(method, boundary.Method);
        Assert.Equal(runId, boundary.RunId);
        Assert.Equal(valid, boundary.Request);
        Assert.Equal(1, boundary.Calls);

        foreach (var (request, message) in new[]
        {
            (valid with { RowVersion = "" }, "Falta la versión de la campaña."),
            (valid with { Reason = "" }, "Ingresá un motivo."),
            (valid with { Reason = "   " }, "Ingresá un motivo."),
            (valid with { Reason = new string('a', 4001) }, "El motivo admite hasta 4000 caracteres.")
        })
        {
            using var rejected = await client.PostAsJsonAsync(path, request);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            var problem = await rejected.Content.ReadFromJsonAsync<ValidationProblemDetails>();
            Assert.NotNull(problem);
            Assert.Contains(message, problem.Errors.Values.SelectMany(messages => messages));
            Assert.Equal(1, boundary.Calls);
        }

        using var missingReason = await client.PostAsJsonAsync(path, new { valid.RowVersion });
        Assert.Equal(HttpStatusCode.BadRequest, missingReason.StatusCode);
        var missingReasonProblem = await missingReason.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(missingReasonProblem);
        Assert.Contains("Ingresá un motivo.", missingReasonProblem.Errors.Values.SelectMany(messages => messages));
        Assert.Equal(1, boundary.Calls);
    }

    private sealed class ControlTestAuthentication(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, "prueba"), new Claim(ClaimTypes.Role, SysRoleCodes.SuperAdministrator)],
                Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    private class ControlBoundary : DispatchProxy
    {
        public string? Method { get; private set; }
        public Guid RunId { get; private set; }
        public CertificationRunControlRequest? Request { get; private set; }
        public int Calls { get; private set; }

        protected override object Invoke(MethodInfo? method, object?[]? args)
        {
            Method = method!.Name;
            RunId = (Guid)args![0]!;
            Request = (CertificationRunControlRequest)args[1]!;
            Calls++;
            return Task.FromResult(UseCaseResponse.Ok(new { accepted = true }));
        }
    }

    private class UnusedScopeResolver : DispatchProxy
    {
        protected override object Invoke(MethodInfo? method, object?[]? args)
            => throw new InvalidOperationException("El control de ejecución no debe resolver el alcance.");
    }
}
