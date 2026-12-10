using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using SATAxis.Api.Security;

namespace SATAxis.Application.Tests;

public sealed class ReportDownloadLinkTests
{
    [Fact]
    public async Task FormPermissionIsReadWithABoundedValueAndNeverAcceptedFromTheQueryString()
    {
        using var links = new ReportDownloadLinks(new EphemeralDataProtectionProvider());
        var id = Guid.NewGuid();
        var permission = links.Create(id, "credencial-ficticia", "reporte.csv", Guid.NewGuid()).Ticket;
        HttpRequest Request(string body)
        {
            var request = new DefaultHttpContext().Request; request.Method = "POST"; request.Path = $"/api/reports/runs/{id}/download";
            request.ContentType = "application/x-www-form-urlencoded";
            request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body)); request.ContentLength = request.Body.Length; return request;
        }
        var valid = Request("ticket=" + Uri.EscapeDataString(permission));
        Assert.Equal("credencial-ficticia", await links.ReadBearerAsync(valid)); Assert.Equal("reporte.csv", links.ReadFileName(valid));
        Assert.Null(await links.ReadBearerAsync(Request("ticket=" + new string('x', 20_000))));
        var query = Request(""); query.QueryString = QueryString.Create("ticket", permission);
        Assert.Null(await links.ReadBearerAsync(query));
    }

    [Fact]
    public async Task ProtectedPermissionOnlyAuthenticatesTheChosenDownloadForOneMinute()
    {
        var clock = new Clock();
        using var links = new ReportDownloadLinks(new EphemeralDataProtectionProvider(), clock);
        var id = Guid.NewGuid();
        var permission = links.Create(id, "credencial-ficticia-de-prueba", "reporte.csv", Guid.NewGuid()).Ticket;
        HttpRequest Request(string path, string method = "POST", string? ticket = null)
        {
            var request = new DefaultHttpContext().Request; request.Path = path; request.Method = method;
            request.ContentType = "application/x-www-form-urlencoded";
            request.Form = new FormCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { ["ticket"] = ticket ?? permission }); return request;
        }
        var chosen = Request($"/api/reports/runs/{id}/download");
        Assert.Equal("credencial-ficticia-de-prueba", await links.ReadBearerAsync(chosen)); Assert.Equal("reporte.csv", links.ReadFileName(chosen));
        Assert.Null(await links.ReadBearerAsync(Request($"/api/reports/runs/{Guid.NewGuid()}/download")));
        Assert.Null(await links.ReadBearerAsync(Request($"/api/reports/runs/{id}/workbook-preview")));
        Assert.Null(await links.ReadBearerAsync(Request($"/api/reports/runs/{id}/download", "GET")));
        Assert.Null(await links.ReadBearerAsync(Request($"/api/reports/runs/{id}/download", ticket: permission + "alterado")));
        clock.Now = clock.Now.AddSeconds(61); Assert.Null(await links.ReadBearerAsync(chosen));
    }

    [Theory]
    [InlineData(200, true, 200)]
    [InlineData(200, false, 500)]
    [InlineData(403, false, 403)]
    [InlineData(404, false, 404)]
    public async Task DeliveryOnlyNotifiesTheOwnerWhenTheDownloadResponseStarts(int status, bool attachment, int expected)
    {
        using var links = new ReportDownloadLinks(new EphemeralDataProtectionProvider());
        var ownerId = Guid.NewGuid();
        var id = Guid.NewGuid();
        var issued = links.Create(id, "credencial-ficticia", "reporte.csv", ownerId);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var application = builder.Build();
        application.MapPost("/api/reports/runs/{id}/download", async (HttpContext context) =>
        {
            var bearer = await links.ReadBearerAsync(context.Request);
            if (bearer != "credencial-ficticia") return Results.Unauthorized();
            if (attachment) return Results.File("dato"u8.ToArray(), "text/csv", "reporte.csv");
            return Results.StatusCode(status);
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        await application.StartAsync(timeout.Token);

        Assert.Null(await links.WaitForDeliveryAsync(id, issued.DeliveryId, Guid.NewGuid(), timeout.Token));
        Assert.Null(await links.WaitForDeliveryAsync(Guid.NewGuid(), issued.DeliveryId, ownerId, timeout.Token));
        var delivery = links.WaitForDeliveryAsync(id, issued.DeliveryId, ownerId, timeout.Token);
        Assert.False(delivery.IsCompleted);

        using var client = new HttpClient { BaseAddress = new Uri(application.Urls.Single()) };
        using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["ticket"] = issued.Ticket });
        using var response = await client.PostAsync($"/api/reports/runs/{id}/download", form, timeout.Token);
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(expected, await delivery);
    }

    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = new(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
