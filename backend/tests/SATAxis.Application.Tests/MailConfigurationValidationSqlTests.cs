using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class MailConfigurationValidationSqlTests
{
    [LiveSqlServerFact]
    public async Task MailTestReturnsAnActionableFailureAndRejectsInvalidAddressesBeforeConnecting()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using (var db = fixture.CreateContext())
        {
            db.AddRange(new SystemParameter { Key = "MailSmtpHost", Value = "127.0.0.1" },
                new SystemParameter { Key = "MailSmtpPort", Value = port.ToString() },
                new SystemParameter { Key = "MailFromAddress", Value = "qa@example.invalid" });
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new EnterpriseConfigurationController(new EnterpriseConfigurationService(db, null!, null!, null!,
                PartialUpdateSqlFixture.Audit(db), new UnusedProtector()), null!);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        const string route = "/api/configuration/mail/test";
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route, """{"recipient":"qa@example.invalid"}"""));
        using (var result = JsonDocument.Parse(fixture.LastResponseBody))
        {
            Assert.False(result.RootElement.GetProperty("succeeded").GetBoolean());
            Assert.Contains("conectar", result.RootElement.GetProperty("message").GetString());
            Assert.DoesNotContain("Failure sending mail", fixture.LastResponseBody);
        }
        foreach (var recipient in new[] { "", "correo-invalido" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, JsonSerializer.Serialize(new { recipient })));
            Assert.Contains("destinatario", JsonDocument.Parse(fixture.LastResponseBody).RootElement.GetProperty("error").GetString());
        }
        foreach (var invalidPort in new[] { "0", "65536", "inválido" })
        {
            await using var db = fixture.CreateContext();
            (await db.SystemParameters.SingleAsync(x => x.Key == "MailSmtpPort")).Value = invalidPort;
            await db.SaveChangesAsync();
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, """{"recipient":"qa@example.invalid"}"""));
            Assert.Contains("puerto SMTP", fixture.LastResponseBody);
        }
        await using (var db = fixture.CreateContext())
        {
            (await db.SystemParameters.SingleAsync(x => x.Key == "MailSmtpPort")).Value = port.ToString();
            (await db.SystemParameters.SingleAsync(x => x.Key == "MailFromAddress")).Value = "remitente-invalido";
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, """{"recipient":"qa@example.invalid"}"""));
        Assert.Contains("remitente", JsonDocument.Parse(fixture.LastResponseBody).RootElement.GetProperty("error").GetString());
        await using var check = fixture.CreateContext();
        Assert.Contains(await check.AuditLogs.ToArrayAsync(), x => x.Action == "MailConfigurationTest" && x.Result == "Failed");
    }

    private sealed class UnusedProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => false;
        public string Protect(string? value) => throw new InvalidOperationException("Esta prueba no configura secretos.");
        public string Unprotect(string? value) => throw new InvalidOperationException("Esta prueba no utiliza secretos.");
    }
}
