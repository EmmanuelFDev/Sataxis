using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("{\"Status\":\"CompletedWithWarnings\",\"WarningCount\":3}", "Warning")]
    [InlineData("{\"status\":\"CompletedWithWarnings\",\"warningCount\":3}", "Warning")]
    [InlineData("{\"Status\":\"Completed\",\"WarningCount\":1}", "Warning")]
    [InlineData("{\"status\":\"Completed\",\"warningCount\":1}", "Warning")]
    [InlineData("{\"Status\":\"Completed\",\"WarningCount\":0}", "Success")]
    [InlineData("{\"status\":\"Completed\",\"warningCount\":0}", "Success")]
    [InlineData("{\"Status\":\"Failed\",\"WarningCount\":0}", "Error")]
    [InlineData("{\"status\":\"Failed\",\"warningCount\":0}", "Error")]
    public async Task ConnectorCaptureFinalReadsTheRuntimeResultAndPreservesItsAudience(string resultJson, string severity)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var connector = await setup.Connectors.SingleAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var queue = new ExecutionQueueService(db, new GovernanceActor(actors.Requester));
        var receipt = await queue.EnqueueAsync(new(ExecutionQueueTypes.ConnectorRead, ExecutionQueueNames.Imports,
            JsonSerializer.Serialize(new { connectorId = connector.PublicId }), RequestSource: "SATAxis.Api",
            EntityType: nameof(Connector), InternalEntityId: connector.Id, MaxAttempts: 1));
        Assert.Equal(receipt.Id, (await queue.ClaimNextAsync("resultado194", TimeSpan.FromMinutes(5)))!.Id);
        await queue.CompleteByInternalIdAsync(receipt.Id, new(true, ResultJson: resultJson));
        var facts = await db.NotificationOccurrences.Where(row => row.ExecutionId == receipt.PublicId).ToArrayAsync();
        Assert.Equal(2, facts.Length);
        Assert.Single(facts, row => row.Kind == "ProcessStarted");
        var final = Assert.Single(facts, row => row.Kind != "ProcessStarted");
        Assert.Equal(severity, final.Severity);
        Assert.EndsWith(severity == "Warning" ? ": finalizada con advertencias"
            : severity == "Error" ? ": finalizada con errores" : ": finalizada", final.Title);
        Assert.Equal(new[] { actors.Requester.Id, actors.Owner.Id }.Order(),
            (await db.UserNotifications.Where(row => row.NotificationOccurrenceId == final.Id)
                .Select(row => row.RecipientSysUserId).ToArrayAsync()).Order());
        Assert.Equal(1, (await db.ExecutionQueueItems.SingleAsync()).Attempts);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorPreviewEvent194RegistersStartAndFailureWithoutDuplicatingTheTechnicalAlert()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var connection = await setup.TechnicalConnections.SingleAsync(); connection.Type = "TipoSinAdaptador194";
        await setup.SaveChangesAsync(); var connectorId = await setup.Connectors.Select(x => x.PublicId).SingleAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var console = new ConnectorConsoleApplicationService(db, null!, new NoticeSecretProtector194(), PartialUpdateSqlFixture.Audit(db));
        var response = await console.PreviewAsync(connectorId, null);
        Assert.Equal(UseCaseHttpStatus.BadRequest, response.Status);
        var facts = await db.NotificationOccurrences.ToArrayAsync();
        Assert.Single(facts, x => x.Kind == "ProcessStarted" && x.SourceType == "ConnectorProcess");
        Assert.Single(facts, x => x.Kind == "ConnectorFailure");
        Assert.Equal(2, facts.Count(x => x.SourceType == "ConnectorProcess"));
        var start = Assert.Single(facts, x => x.Kind == "ProcessStarted");
        var final = Assert.Single(facts, x => x.Kind == "ConnectorFailure");
        Assert.Equal("Prueba del Conector Conector: iniciada", start.Title);
        Assert.Equal(start.Title.Replace(": iniciada", ": finalizada con errores", StringComparison.Ordinal), final.Title);
        Assert.Empty(await db.DetectedAccounts.ToArrayAsync());
    }

    private sealed class NoticeSecretProtector194 : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => false;
        public string Protect(string? value) => value ?? "";
        public string Unprotect(string? value) => value ?? "";
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorProcessEvent194KeepsOneResultPerAttemptAndRecoversItsExactFailure()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var connector = await setup.Connectors.SingleAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var queue = new ExecutionQueueService(db, new GovernanceActor(actors.Requester));
        var receipt = await queue.EnqueueAsync(new(ExecutionQueueTypes.ConnectorRead, ExecutionQueueNames.Imports,
            JsonSerializer.Serialize(new { connectorId = connector.PublicId }), RequestSource: "SATAxis.Api",
            EntityType: nameof(Connector), InternalEntityId: connector.Id, MaxAttempts: 1));
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "ConnectorProcess").ToArrayAsync());
        var claimed = await queue.ClaimNextAsync("eventos194", TimeSpan.FromMinutes(5));
        Assert.Equal(receipt.Id, claimed!.Id);
        var start = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "ConnectorProcess").ToArrayAsync());
        Assert.Equal("ProcessStarted", start.Kind);
        Assert.Equal($"Captura de datos del Conector {connector.Name}: iniciada", start.Title);
        Assert.Equal(2, await db.UserNotifications.CountAsync(x => x.NotificationOccurrenceId == start.Id));
        var ownerCopy = await db.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == start.Id && x.RecipientSysUserId == actors.Owner.Id);
        var basicDetail = await new UserNotificationCenterService(db, new GovernanceActor(actors.Owner)).DetailAsync(ownerCopy.PublicId, default);
        Assert.NotNull(basicDetail); Assert.False(basicDetail.CanOpenOrigin);
        Assert.Contains("proceso de Conector comenzó", basicDetail.Notification.State!.Description);
        var frozenName = connector.Name;
        (await db.Connectors.SingleAsync(x => x.Id == connector.Id)).Name = "Nombre cambiado durante la captura";
        await db.SaveChangesAsync();
        await queue.CompleteByInternalIdAsync(receipt.Id, new(false, ErrorMessage: "Diagnóstico privado EV194"));
        var failure = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "ConnectorProcess" && x.Kind == "ConnectorFailure").ToArrayAsync());
        Assert.Contains(frozenName, failure.Title); Assert.DoesNotContain("Nombre cambiado", failure.Title);
        var copy = await db.UserNotifications.FirstAsync(x => x.NotificationOccurrenceId == failure.Id);
        copy.IsRead = true; copy.IsArchived = true; copy.ReadAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        await queue.RetryAsync(receipt.PublicId);
        Assert.Equal(receipt.Id, (await queue.ClaimNextAsync("eventos194", TimeSpan.FromMinutes(5)))!.Id);
        await queue.CompleteByInternalIdAsync(receipt.Id, new(true));
        var facts = await db.NotificationOccurrences.Where(x => x.ExecutionId == receipt.PublicId).ToArrayAsync();
        Assert.Equal(2, facts.Count(x => x.Kind == "ProcessStarted"));
        Assert.Single(facts, x => x.Kind == "ConnectorFailure"); Assert.Single(facts, x => x.Kind == "ConnectorRecovery");
        Assert.DoesNotContain(facts, x => x.Kind == "ProcessResult");
        Assert.DoesNotContain(facts, x => x.Summary.Contains("Diagnóstico privado"));
        Assert.True(copy.IsRead); Assert.True(copy.IsArchived);
        Assert.Contains(await db.NotificationFollowUps.Where(x => x.NotificationOccurrenceId == failure.Id).Select(x => x.State).ToArrayAsync(), x => x == "Recovered");
    }
}
