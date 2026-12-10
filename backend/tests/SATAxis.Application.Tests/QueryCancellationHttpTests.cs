using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Api.Middleware;
using SATAxis.Api.Security;
using SATAxis.Api.Validation;

namespace SATAxis.Application.Tests;

public sealed class QueryCancellationHttpTests
{
    [Fact]
    public void PersonalCancellationPermissionOnlyAppliesToTheTechnicalController()
    {
        var controllers = typeof(QueryCancellationsController).Assembly.GetTypes()
            .Where(type => type.IsDefined(typeof(PersonalQueryCancellationAccessAttribute), true)).ToArray();
        Assert.Equal([typeof(QueryCancellationsController)], controllers);
    }

    [Fact]
    public async Task CancellationRequiresAnAuthenticatedSessionAndANonEmptyIdentifier()
    {
        await using var host = await ProbeHost.StartAsync();
        using var anonymous = await host.CancelAsync(Guid.NewGuid(), "");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var empty = await host.CancelAsync(Guid.Empty, "ana");
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Contains("GUID vacío", await empty.Content.ReadAsStringAsync());
    }

    [Fact]
    public void CancellationBeforeRegistrationAndOwnerIsolation()
    {
        using var registry = new QueryCancellationRegistry();
        var id = Guid.NewGuid();
        registry.Cancel("ana", id);
        using var other = new QueryCancellationRequest(default, TimeSpan.FromSeconds(10));
        Assert.True(registry.Register("juan", id, other));
        Assert.False(other.Token.IsCancellationRequested);
        using var own = new QueryCancellationRequest(default, TimeSpan.FromSeconds(10));
        Assert.True(registry.Register("ana", id, own));
        Assert.True(own.Token.IsCancellationRequested);
        Assert.False(registry.Register("juan", id, own));
        registry.Complete("juan", id);
        Assert.True(registry.Register("juan", id, own));
    }

    [Fact]
    public async Task ExplicitCancellationStopsAnOpenRequestWithoutClosingItsHttpConnection()
    {
        await using var host = await ProbeHost.StartAsync();
        var id = Guid.NewGuid();
        var pending = host.ReadAsync(id);
        await host.Probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var other = await host.CancelAsync(id, "juan");
        Assert.Equal(HttpStatusCode.NoContent, other.StatusCode);
        Assert.False(host.Probe.Stopped.Task.IsCompleted);
        using var own = await host.CancelAsync(id, "ana");
        using var response = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(499, (int)response.StatusCode);
        await host.Probe.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ServerDeadlineStopsReadAndReturnsAnExplicitTimeout()
    {
        await using var host = await ProbeHost.StartAsync();
        using var response = await host.ReadAsync(Guid.NewGuid(), timeout: 1000);
        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.Contains("query_timeout", await response.Content.ReadAsStringAsync());
        Assert.True(host.Probe.Stopped.Task.IsCompleted);
    }

    [Fact]
    public async Task ReadOnlyPostCanBeCancelledButPersistentPostKeepsItsOwnLifetime()
    {
        await using (var read = await ProbeHost.StartAsync())
        {
            var id = Guid.NewGuid();
            var pending = read.ReadAsync(id, "search", HttpMethod.Post);
            await read.Probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var cancel = await read.CancelAsync(id, "ana");
            using var response = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(499, (int)response.StatusCode);
        }
        await using (var write = await ProbeHost.StartAsync())
        {
            var id = Guid.NewGuid();
            var pending = write.ReadAsync(id, "change", HttpMethod.Post);
            await write.Probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var cancel = await write.CancelAsync(id, "ana");
            Assert.False(write.Probe.Token.IsCancellationRequested);
            write.Probe.Release.TrySetResult();
            using var response = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }
    }

    [Fact]
    public async Task CancellingBeforeHttpArrivalPreventsTheQueryFromStarting()
    {
        await using var host = await ProbeHost.StartAsync();
        var id = Guid.NewGuid();
        using var cancel = await host.CancelAsync(id, "ana");
        using var response = await host.ReadAsync(id);
        Assert.Equal(499, (int)response.StatusCode);
        Assert.False(host.Probe.Started.Task.IsCompleted);
    }

    [Fact]
    public async Task RequestDisconnectAlsoStopsTheControllerToken()
    {
        await using var host = await ProbeHost.StartAsync();
        using var cancellation = new CancellationTokenSource();
        var pending = host.ReadAsync(Guid.NewGuid(), cancellation: cancellation.Token);
        await host.Probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await pending);
        await host.Probe.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [CancellationSqlFact]
    public async Task ExplicitCancellationInterruptsARealSqlCommandAndReleasesItsRequest()
    {
        await using var host = await ProbeHost.StartAsync(sql: true);
        var id = Guid.NewGuid();
        var pending = host.ReadAsync(id);
        await host.Probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(250); // Dar tiempo a SQL para entrar en WAITFOR, sin cambiar datos.
        var timer = Stopwatch.StartNew();
        using var cancel = await host.CancelAsync(id, "ana");
        using var response = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(499, (int)response.StatusCode);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5));
        await AssertSqlRequestReleasedAsync(host.Probe.SqlSessionId);
    }

    [CancellationSqlFact]
    public async Task ServerDeadlineInterruptsRealSqlEvenWhenTheClientDoesNotDisconnect()
    {
        await using var host = await ProbeHost.StartAsync(sql: true);
        var timer = Stopwatch.StartNew();
        using var response = await host.ReadAsync(Guid.NewGuid(), timeout: 1000);
        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.Contains("query_timeout", await response.Content.ReadAsStringAsync());
        Assert.True(host.Probe.Started.Task.IsCompleted);
        Assert.True(host.Probe.Stopped.Task.IsCompleted);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5));
        await AssertSqlRequestReleasedAsync(host.Probe.SqlSessionId);
    }

    private static async Task AssertSqlRequestReleasedAsync(int sessionId)
    {
        await using var connection = new SqlConnection(Environment.GetEnvironmentVariable("SATAXIS_CANCELLATION_SQL_CONNECTION"));
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE session_id=@id AND session_id<>@@SPID", connection);
        command.Parameters.AddWithValue("@id", sessionId);
        Assert.Equal(0, (int)(await command.ExecuteScalarAsync())!);
    }

    private sealed class ProbeHost(WebApplication application, HttpClient client, CancellationProbe probe) : IAsyncDisposable
    {
        public CancellationProbe Probe => probe;
        public static async Task<ProbeHost> StartAsync(bool sql = false)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
            builder.Services.AddSingleton<QueryCancellationRegistry>();
            var probe = new CancellationProbe { UseSql = sql };
            builder.Services.AddSingleton(probe);
            builder.Services.AddControllers(options => {
                    options.Filters.Add<QueryCancellationFilter>(int.MinValue);
                    options.Filters.Add<FluentValidationActionFilter>();
                })
                .AddApplicationPart(typeof(QueryCancellationsController).Assembly)
                .AddApplicationPart(typeof(QueryCancellationProbeController).Assembly);
            builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, ProbeAuthentication>("Test", _ => { });
            builder.Services.AddAuthorization();
            var app = builder.Build();
            app.UseMiddleware<QueryCancellationMiddleware>();
            app.UseMiddleware<ErrorHandlingMiddleware>();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            return new(app, new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(15) }, probe);
        }
        public async Task<HttpResponseMessage> ReadAsync(Guid id, string suffix = "", HttpMethod? method = null,
            int timeout = 10_000, CancellationToken cancellation = default)
        {
            using var request = new HttpRequestMessage(method ?? HttpMethod.Get, "/api/cancellation-probe" + (suffix == "" ? "" : "/" + suffix));
            request.Headers.Add("X-Test-User", "ana");
            request.Headers.Add(QueryCancellationMiddleware.QueryIdHeader, id.ToString());
            request.Headers.Add(QueryCancellationMiddleware.TimeoutHeader, timeout.ToString());
            return await client.SendAsync(request, cancellation);
        }
        public async Task<HttpResponseMessage> CancelAsync(Guid id, string owner)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/querycancellations/" + id);
            request.Headers.Add("X-Test-User", owner);
            return await client.SendAsync(request);
        }
        public async ValueTask DisposeAsync() { probe.Release.TrySetResult(); client.Dispose(); await application.DisposeAsync(); }
    }

    private sealed class ProbeAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var owner = Request.Headers["X-Test-User"].ToString();
            if (owner == "") return Task.FromResult(AuthenticateResult.NoResult());
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, owner)], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}

public sealed class CancellationSqlFactAttribute : FactAttribute
{
    public CancellationSqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SATAXIS_CANCELLATION_SQL_CONNECTION")))
            Skip = "Requiere una conexión SQL local explícita para la prueba de cancelación sin cambios de datos.";
    }
}

public sealed class CancellationProbe
{
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public CancellationToken Token { get; private set; }
    public bool UseSql { get; init; }
    public int SqlSessionId { get; private set; }
    public async Task RunAsync(CancellationToken ct)
    {
        Token = ct;
        try
        {
            if (UseSql)
            {
                await using var connection = new SqlConnection(Environment.GetEnvironmentVariable("SATAXIS_CANCELLATION_SQL_CONNECTION"));
                await connection.OpenAsync(ct);
                SqlSessionId = connection.ServerProcessId;
                await using var command = new SqlCommand("WAITFOR DELAY '00:00:30'; SELECT 1", connection) { CommandTimeout = 35 };
                Started.TrySetResult();
                await command.ExecuteScalarAsync(ct);
            }
            else { Started.TrySetResult(); await Release.Task.WaitAsync(ct); }
        }
        finally { Stopped.TrySetResult(); }
    }
}

[ApiController]
[Authorize]
[Route("api/cancellation-probe")]
public sealed class QueryCancellationProbeController(CancellationProbe probe) : ControllerBase
{
    [HttpGet]
    [HttpPost("search")]
    [CancellableQuery]
    public async Task<IActionResult> Read(CancellationToken ct) { await probe.RunAsync(ct); return NoContent(); }
    [HttpPost("change")]
    public async Task<IActionResult> Change(CancellationToken ct) { await probe.RunAsync(ct); return NoContent(); }
}
