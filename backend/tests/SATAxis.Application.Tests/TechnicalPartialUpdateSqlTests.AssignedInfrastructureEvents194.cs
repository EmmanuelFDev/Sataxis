using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    public static IEnumerable<object[]> AssignedInfrastructureStates194()
    {
        foreach (var kind in new[] { "TechnicalPlatform", "TechnicalConnection", "Connector" })
            foreach (var activating in new[] { false, true })
                foreach (var governed in new[] { false, true }) yield return [kind, activating, governed];
    }

    [LiveSqlServerTheory, MemberData(nameof(AssignedInfrastructureStates194)), Trait("Category", "LiveConnector")]
    public async Task AssignedInfrastructureStateEvent194KeepsOneCatalogFactAndDoesNotInventAccessExecution(string kind, bool activating, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        setup.Add(new SystemParameter { Key = SATAxis.Application.AccountDiscovery.AccountNamePolicyResolver.GlobalExpressionKey, Value = "{{EmployeeNumber}}" });
        var focus = new Person { EmployeeNumber = "INFRA-ALCANZADA194", FirstName = "Persona", LastName = "Alcanzada" };
        var other = new Person { EmployeeNumber = "INFRA-AJENA194", FirstName = "Persona", LastName = "Ajena" };
        setup.AddRange(focus, other); await setup.SaveChangesAsync();
        var graph = await AssignedCatalogEvent194Sql.SeedAccessAsync(setup, focus, other);
        var connector = await setup.Connectors.SingleAsync(x => x.Id == graph.Shared.ConnectorId);
        var connection = await setup.TechnicalConnections.SingleAsync(x => x.Id == connector.TechnicalConnectionId);
        var platform = await setup.TechnicalPlatforms.SingleAsync(x => x.Id == connection.TechnicalPlatformId);
        platform.TechnicalOwnerPersonId = actors.Owner.PersonId; connector.TechnicalOwnerPersonId = actors.Owner.PersonId;
        var initial = activating ? "Inactive" : "Active";
        if (kind == "TechnicalPlatform") platform.Status = initial;
        else if (kind == "TechnicalConnection") connection.Status = initial;
        else connector.Status = initial;
        setup.Add(new SystemParameter { Key = WorkerDispatchParameterKeys.AccessModelChange,
            Value = governed ? WorkerDispatchModes.Manual : WorkerDispatchModes.AutomaticAfterApproval });
        await setup.SaveChangesAsync();
        var id = kind == "TechnicalPlatform" ? platform.PublicId : kind == "TechnicalConnection" ? connection.PublicId : connector.PublicId;
        var version = kind == "TechnicalPlatform" ? platform.RowVersion : kind == "TechnicalConnection" ? connection.RowVersion : connector.RowVersion;
        var accountBefore = JsonSerializer.Serialize(await setup.Accounts.Where(x => x.PersonId == focus.Id || x.PersonId == other.Id).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.Status, x.PersonId, x.RowVersion }).ToArrayAsync());
        var recipientBefore = JsonSerializer.Serialize(await setup.ApplicationConnectorAccountRecipients.Where(x => x.PersonId == focus.Id || x.PersonId == other.Id).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.Status, x.PersonId, x.AccountTechnicalConnectionId, x.RowVersion }).ToArrayAsync());
        var actor = new GovernanceActor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var audit = PartialUpdateSqlFixture.Audit(db); var actions = new AccessChangeTaskApplicationService(db, actor, audit: audit);
        var queue = new ExecutionQueueService(db, actor);
        var connections = new TechnicalConnectionConsoleApplicationService(db, new NoticeSecretProtector194(), audit, actor, modelTasks: actions);
        var connectors = new ConnectorConsoleApplicationService(db, null!, new NoticeSecretProtector194(), audit, modelTasks: actions);
        var platforms = new TechnicalPlatformModelService(db, new CrudService<TechnicalPlatform>(db, audit), new AccessCatalogPublicBoundaryService(db), actions, audit);
        var payload = JsonSerializer.SerializeToElement(new { rowVersion = Convert.ToBase64String(version), operationReason = "Cambio privado de infraestructura",
            changes = new { status = activating ? "Active" : "Inactive" } });
        UseCaseResponse result;
        if (kind == "TechnicalPlatform")
        {
            var node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(await new AccessCatalogPublicBoundaryService(db).ToResponseAsync(platform)), Json)!;
            node["status"] = activating ? "Active" : "Inactive"; node["operationReason"] = "Cambio privado de infraestructura";
            result = await platforms.SaveAsync(id, node.Deserialize<PutTechnicalPlatformRequest>(Json)!);
        }
        else result = kind == "TechnicalConnection" ? await connections.PatchAsync(id, payload) : await connectors.PatchAsync(id, payload);
        Assert.True((int)result.Status < 400, JsonSerializer.Serialize(result));
        {
            Assert.Empty(await db.NotificationOccurrences.ToArrayAsync()); var root = Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
            Assert.Equal(governed ? ExecutionQueueStatuses.Paused : ExecutionQueueStatuses.Queued, root.Status);
            if (governed)
                Assert.Equal(UseCaseHttpStatus.Ok, (await actions.ApplyNowAsync(new([root.PublicId]))).Status);
            var work = Assert.IsType<SATAxis.Application.Abstractions.ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-tecnico194", TimeSpan.FromMinutes(5)));
            var handler = new AccessImpactQueueJobHandler(null!, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!, executionQueue: queue,
                technicalPlatforms: platforms, connectionModels: connections, connectorModels: connectors);
            var context = new ExecutionQueueJobContext(work, QueuePayload.Parse(work.PayloadJson), new AssignedTechnicalRuntime194(fixture, work.Id));
            var applied = await handler.HandleAsync(context, default); await handler.HandleAsync(context, default);
            db.ChangeTracker.Clear(); Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(work.Id, "worker-tecnico194", new(true, JsonSerializer.Serialize(applied))));
        }
        await using var verify = fixture.CreateContext();
        var fact = Assert.Single(await verify.NotificationOccurrences.ToArrayAsync());
        Assert.Equal("Catalog", fact.SourceType); Assert.Equal("ProcessResult", fact.Kind); Assert.Equal("Success", fact.Severity); Assert.Equal(id, fact.ResourceId);
        Assert.DoesNotContain("privado", fact.Summary);
        Assert.Equal(new[] { actors.Requester.Id, actors.Owner.Id }.Order(),
            (await verify.UserNotifications.Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync()));
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        Assert.Equal(1, await verify.ExecutionQueueItems.CountAsync());
        Assert.All(await verify.ExecutionQueueItems.ToArrayAsync(), job => { Assert.Equal(ExecutionQueueStatuses.Completed, job.Status); Assert.Equal(1, job.Attempts); });
        Assert.Equal(accountBefore, JsonSerializer.Serialize(await verify.Accounts.Where(x => x.PersonId == focus.Id || x.PersonId == other.Id).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.Status, x.PersonId, x.RowVersion }).ToArrayAsync()));
        Assert.Equal(recipientBefore, JsonSerializer.Serialize(await verify.ApplicationConnectorAccountRecipients.Where(x => x.PersonId == focus.Id || x.PersonId == other.Id).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.Status, x.PersonId, x.AccountTechnicalConnectionId, x.RowVersion }).ToArrayAsync()));
        var expected = await new EffectiveAccessCalculationService(verify).CalculateAsync(focus.Id, DateTimeOffset.UtcNow);
        Assert.Contains(expected!.Permissions, x => x.AccessId == graph.Shared.Id && x.Expected);
        Assert.Contains(expected.Permissions, x => x.AccessId == graph.Unrelated.Id && x.Expected);
    }
}
