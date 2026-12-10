using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Configuration;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

[CollectionDefinition("BusinessEmailSmtp", DisableParallelization = true)]
public sealed class BusinessEmailSmtpCollection;

[Collection("BusinessEmailSmtp")]
public sealed class BusinessEmailDeliveryTests
{
    [Fact]
    public async Task SmtpReceivesEmbeddedImagesWithContentIdAndTheFrozenFooter()
    {
        const string pixel = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jL1sAAAAASUVORK5CYII=";
        await using var smtp = new TestSmtp("250");
        await using var db = CreateDb(); await ConfigureAsync(db, smtp.Port);
        db.SystemParameters.AddRange(new SystemParameter { Key = "MailTemplateReportBody", Value = "<p>{message}</p><img src=\"" + pixel + "\" alt=\"Marca\" />" },
            new SystemParameter { Key = "MailTemplateFooter", Value = "<p>Pie con marca</p><img src=\"" + pixel + "\" alt=\"Marca\" />" });
        await db.SaveChangesAsync();
        var delivery = await StageAsync(db, "recipient@example.test");
        var request = await ReserveAsync(db, delivery);
        var result = await new NotificationJobProcessor(db, new Secrets()).ProcessAsync(request);
        Assert.Equal("Sent", result.Status); Assert.Contains(pixel, delivery.Body);
        Assert.Contains("Content-ID:", smtp.Data, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("image/png", smtp.Data, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, smtp.Messages);
    }
    [Fact]
    public async Task AcceptedDeliveryIsFrozenAndReplayingTransportDoesNotSendAgain()
    {
        await using var smtp = new TestSmtp("accept");
        await using var db = CreateDb();
        await ConfigureAsync(db, smtp.Port);
        var delivery = await StageAsync(db, "recipient@example.test");
        var duplicate = await StageAsync(db, "other@example.test");
        Assert.Same(delivery, duplicate);
        Assert.Equal("recipient@example.test", delivery.RecipientEmail);
        var request = await ReserveAsync(db, delivery);
        var processor = new NotificationJobProcessor(db, new Secrets());
        var result = await processor.ProcessAsync(request);
        Assert.Equal("Sent", result.Status);
        await processor.ProcessAsync(request);
        Assert.Equal(1, smtp.Messages);
        Assert.Contains("recipient@example.test", smtp.Envelope);
        Assert.DoesNotContain("fallback@example.test", smtp.Envelope);
        Assert.Single(db.Notifications); Assert.Single(db.ExecutionQueueItems);
    }

    [Theory]
    [InlineData("450", "RetryScheduled", false)]
    [InlineData("550", "Failed", false)]
    [InlineData("uncertain", "RetryScheduled", true)]
    public async Task SmtpOutcomeKeepsFailureAndUncertaintyWithoutRepeatingBusiness(string response, string status, bool uncertain)
    {
        await using var smtp = new TestSmtp(response);
        await using var db = CreateDb(); await ConfigureAsync(db, smtp.Port);
        if (response == "uncertain")
        {
            db.SystemParameters.Single(x => x.Key == "MailSmtpTimeoutMilliseconds").Value = "1000";
            await db.SaveChangesAsync();
        }
        var delivery = await StageAsync(db, "recipient@example.test");
        var request = await ReserveAsync(db, delivery);
        var error = await Assert.ThrowsAsync<SataxisExecutionException>(() => new NotificationJobProcessor(db, new Secrets()).ProcessAsync(request));
        Assert.Equal(status, delivery.Status); Assert.Equal(uncertain, delivery.MayHaveBeenDelivered);
        Assert.Equal(response != "550", error.Retryable);
        Assert.Single(db.ExecutionQueueItems); Assert.Empty(db.ReportRuns);
        if (uncertain) Assert.Equal("Uncertain", delivery.LastAttemptOutcome);
    }

    [Fact]
    public async Task DisabledInvalidAndObsoleteActionsAreNotSentOrReplayedWhenEnabled()
    {
        await using var db = CreateDb(); await ConfigureAsync(db, 1, false);
        var disabled = await StageAsync(db, "recipient@example.test");
        Assert.Equal("Suppressed", disabled.Status); Assert.Empty(db.ExecutionQueueItems);
        db.SystemParameters.Single(x => x.Key == "MailEnabled").Value = "true"; await db.SaveChangesAsync();
        Assert.Same(disabled, await StageAsync(db, "recipient@example.test")); Assert.Empty(db.ExecutionQueueItems);
        var invalid = await StageAsync(db, "invalid\r\naddress", "invalid");
        Assert.Equal("EMAIL_RECIPIENT_INVALID", invalid.LastDeliveryErrorCode); Assert.Empty(db.ExecutionQueueItems);
        var obsolete = await StageAsync(db, "recipient@example.test", "obsolete", EmailNotificationTypes.ApprovalRequested);
        var request = await ReserveAsync(db, obsolete);
        var result = await new NotificationJobProcessor(db, new Secrets()).ProcessAsync(request);
        Assert.Equal("Suppressed", result.Status); Assert.Equal("EMAIL_ACTION_OBSOLETE", obsolete.LastDeliveryErrorCode);
    }

    [Fact]
    public async Task CanonicalRecipientsUsePersonAddressAndKeepPersonsDistinctEvenWithSharedAddress()
    {
        await using var db = CreateDb();
        var person = new Person { FirstName = "María", LastName = "Pérez", Email = "person@example.test" };
        var withoutUser = new Person { FirstName = "Luis", LastName = "Gómez", Email = person.Email };
        db.Persons.AddRange(person, withoutUser); await db.SaveChangesAsync();
        var first = new SysUser { Username = "first", Email = "ignored@example.test", PersonId = person.Id };
        var second = new SysUser { Username = "second", Email = "alsoignored@example.test", PersonId = person.Id };
        var solo = new SysUser { Username = "solo", Email = "solo@example.test" };
        db.SysUsers.AddRange(first, second, solo); await db.SaveChangesAsync();
        var recipients = await NotificationEmailPreparation.RecipientsAsync(db, [first.Id, second.Id, solo.Id], [withoutUser.Id], "Participante", default);
        Assert.Equal(3, recipients.Count);
        Assert.Equal(2, recipients.Count(x => x.Address == person.Email));
        Assert.Contains(recipients, x => x.UserId == solo.Id && x.PersonId is null && x.Address == solo.Email);
        Assert.Contains(recipients, x => x.PersonId == person.Id && x.UserId is null);
    }

    [Fact]
    public async Task AnotherJobOrAnExpiredAttemptCannotUseTheDeliveryLease()
    {
        await using var db = CreateDb(); await ConfigureAsync(db, 1);
        var delivery = await StageAsync(db, "recipient@example.test");
        var request = await ReserveAsync(db, delivery);
        var processor = new NotificationJobProcessor(db, new Secrets());
        foreach (var invalid in new[] { request with { ExecutionQueueItemPublicId = Guid.NewGuid() }, request with { Attempt = request.Attempt + 1 }, request with { WorkerName = "other-worker" } })
        {
            var error = await Assert.ThrowsAsync<SataxisExecutionException>(() => processor.ProcessAsync(invalid));
            Assert.Equal("EMAIL_RESERVATION_LOST", error.ErrorCode); Assert.Equal("Pending", delivery.Status); Assert.Null(delivery.LastAttemptAt);
        }
    }

    [Fact]
    public async Task InterruptedSendingKeepsUncertaintyWhenTheRequestBecameObsolete()
    {
        await using var db = CreateDb(); await ConfigureAsync(db, 1);
        var delivery = await StageAsync(db, "recipient@example.test", "interrupted", EmailNotificationTypes.ApprovalRequested);
        var request = await ReserveAsync(db, delivery);
        delivery.Status = "Sending"; await db.SaveChangesAsync();
        var result = await new NotificationJobProcessor(db, new Secrets()).ProcessAsync(request);
        Assert.Equal("Suppressed", result.Status); Assert.True(delivery.MayHaveBeenDelivered);
        Assert.Equal("EMAIL_ACTION_OBSOLETE", delivery.LastDeliveryErrorCode);
    }

    internal static SataxisDbContext CreateDb() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase("business-email-" + Guid.NewGuid()).ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
    internal static async Task ConfigureAsync(SataxisDbContext db, int port, bool enabled = true)
    {
        foreach (var value in new Dictionary<string, string> { ["MailEnabled"] = enabled.ToString(), ["MailSmtpHost"] = "127.0.0.1", ["MailSmtpPort"] = port.ToString(),
            ["MailSmtpUseSsl"] = "false", ["MailSmtpTimeoutMilliseconds"] = "3000", ["MailFromAddress"] = "sataxis@example.test", ["MailDefaultRecipients"] = "fallback@example.test", ["ApplicationPublicBaseUrl"] = "https://sataxis.example" })
            db.SystemParameters.Add(new() { Key = value.Key, Value = value.Value });
        await db.SaveChangesAsync();
    }
    internal static async Task<Notification> StageAsync(SataxisDbContext db, string address, string key = "fact", string type = EmailNotificationTypes.ReportExportFinished)
    {
        var context = new EmailDeliveryContext { EventKey = key, SourceId = Guid.Empty, SourceType = "RegisteredRun", DetailPath = "/notifications",
            Reference = "RPT-00001", OccurredAt = DateTimeOffset.UtcNow, Variables = new Dictionary<string, string> { ["message"] = "Archivo disponible", ["reportCode"] = "AUD_ACTIVITY", ["reportName"] = "Auditoría", ["runNumber"] = "RPT-00001", ["format"] = "CSV", ["exportPurpose"] = "ReportExport", ["level"] = "1", ["decisionMode"] = "Todos" } };
        var notification = (await NotificationEmailPreparation.StageAsync(db, type, key, context, new(null, null, "Person:test", address, "María Pérez", "Solicitante"), default))!;
        await db.SaveChangesAsync(); return notification;
    }
    private static async Task<NotificationJobRequest> ReserveAsync(SataxisDbContext db, Notification notification)
    {
        var queue = notification.ExecutionQueueItem!;
        queue.Status = ExecutionQueueStatuses.Running; queue.LockedByWorkerName = "email-test"; queue.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(2); queue.Attempts = 1;
        await db.SaveChangesAsync();
        return new("Email", "", "", "", "", null, null, new Dictionary<string, string>(), notification.PublicId, "email-test", queue.PublicId, queue.Attempts);
    }
    internal sealed class Secrets : IConfigurationSecretProtector
    { public bool IsProtected(string? value) => false; public string Protect(string? value) => value ?? ""; public string Unprotect(string? value) => value ?? ""; }

    internal sealed class TestSmtp : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stop = new();
        private readonly Task server;
        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        public int Messages { get; private set; }
        public string Envelope { get; private set; } = "";
        public string Data { get; private set; } = "";
        public TestSmtp(string response) { listener.Start(); server = ServeAsync(response); }
        private async Task ServeAsync(string response)
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    using var client = await listener.AcceptTcpClientAsync(stop.Token);
                    await ServeClientAsync(client, response);
                }
            }
            catch (Exception error) when (error is OperationCanceledException or IOException or ObjectDisposedException) { }
        }

        private async Task ServeClientAsync(TcpClient client, string response)
        {
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
            await writer.WriteLineAsync("220 SMTP de prueba");
            var data = false;
            while (!stop.IsCancellationRequested && await reader.ReadLineAsync(stop.Token) is { } line)
            {
                if (data && line != ".") { Data += line + "\r\n"; continue; }
                if (data) { Messages++; data = false; if (response == "uncertain") { await Task.Delay(Timeout.Infinite, stop.Token); return; } await writer.WriteLineAsync("250 Aceptado"); }
                else if (line.StartsWith("RCPT", StringComparison.OrdinalIgnoreCase)) { Envelope += line; await writer.WriteLineAsync(response is "450" or "550" ? response + " Destinatario rechazado" : "250 Correcto"); }
                else if (line.StartsWith("DATA", StringComparison.OrdinalIgnoreCase)) { data = true; await writer.WriteLineAsync("354 Contenido"); }
                else if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase)) { await writer.WriteLineAsync("221 Cerrado"); return; }
                else await writer.WriteLineAsync("250 Correcto");
            }
        }

        public async ValueTask DisposeAsync() { stop.Cancel(); listener.Stop(); await server; stop.Dispose(); }
    }
}
