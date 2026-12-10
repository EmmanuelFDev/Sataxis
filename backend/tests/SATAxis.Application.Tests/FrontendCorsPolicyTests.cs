using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SATAxis.Api.Security;

namespace SATAxis.Application.Tests;

public sealed class FrontendCorsPolicyTests
{
    private const string Frontend = "https://web.sataxis.invalid";
    private static readonly CorsService Cors = new(Options.Create(new CorsOptions()), NullLoggerFactory.Instance);

    [Fact]
    public void BrowserCanSendSubmissionKeyAndReadReplayHeaders()
    {
        var preflight = Context(Frontend, "OPTIONS");
        preflight.Request.Headers.AccessControlRequestMethod = "POST";
        preflight.Request.Headers.AccessControlRequestHeaders = "authorization,content-type,idempotency-key";
        var policy = Policy(Frontend);
        Cors.ApplyResult(Cors.EvaluatePolicy(preflight, policy), preflight.Response);
        Assert.Equal(Frontend, preflight.Response.Headers.AccessControlAllowOrigin.ToString());
        Assert.Equal("true", preflight.Response.Headers.AccessControlAllowCredentials.ToString());
        Assert.Contains("Idempotency-Key", preflight.Response.Headers.AccessControlAllowHeaders.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("X-SignalR-User-Agent", preflight.Response.Headers.AccessControlAllowHeaders.ToString(), StringComparison.OrdinalIgnoreCase);

        var replay = Context(Frontend, "POST");
        Cors.ApplyResult(Cors.EvaluatePolicy(replay, policy), replay.Response);
        Assert.Contains("Idempotency-Replayed", replay.Response.Headers.AccessControlExposeHeaders.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Idempotency-Key", replay.Response.Headers.AccessControlExposeHeaders.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("https://other.invalid", true)]
    [InlineData(Frontend, false)]
    public void HeadersStayUnavailableOutsideTheConfiguredOrigins(string origin, bool configured)
    {
        var request = Context(origin, "POST");
        Cors.ApplyResult(Cors.EvaluatePolicy(request, configured ? Policy(Frontend) : Policy()), request.Response);
        Assert.False(request.Response.Headers.ContainsKey("Access-Control-Allow-Origin"));
        Assert.False(request.Response.Headers.ContainsKey("Access-Control-Expose-Headers"));
    }

    private static CorsPolicy Policy(params string[] origins)
    {
        var builder = new CorsPolicyBuilder();
        FrontendCorsPolicy.Configure(builder, origins);
        return builder.Build();
    }

    private static DefaultHttpContext Context(string origin, string method)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Headers.Origin = origin;
        return context;
    }
}
