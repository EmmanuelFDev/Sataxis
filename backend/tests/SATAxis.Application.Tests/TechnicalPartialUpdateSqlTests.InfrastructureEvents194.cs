using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("TechnicalConnection", false), InlineData("TechnicalConnection", true)]
    [InlineData("Connector", false), InlineData("Connector", true)]
    public async Task InfrastructureCatalogEvents194CoverTheirWholeLifecycleWithoutPublishingSecrets(string kind, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        setup.Add(new SystemParameter { Key = SATAxis.Application.AccountDiscovery.AccountNamePolicyResolver.GlobalExpressionKey, Value = "{{EmployeeNumber}}" });
        await setup.SaveChangesAsync();
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, kind);
        if (governed)
        {
            foreach (var policy in await setup.ActionGovernancePolicies.Where(x => x.EntityType == kind).ToArrayAsync())
            { policy.ExecutionMode = ActionExecutionModes.Governed; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var actor = new GovernanceActor(actors.Requester);
        var tasks = new AccessChangeTaskApplicationService(db, actor);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var connections = new TechnicalConnectionConsoleApplicationService(db, new NoticeSecretProtector194(), audit, actor, modelTasks: tasks);
        var connectors = new ConnectorConsoleApplicationService(db, null!, new NoticeSecretProtector194(), audit, modelTasks: tasks);
        var lifecycle = new TechnicalCatalogLifecycleService(db, audit, tasks, new AccessImpactPopulationQuery(db));
        var platform = await db.TechnicalPlatforms.SingleAsync();
        var connection = await db.TechnicalConnections.SingleAsync();
        var ownerId = await db.Persons.Where(x => x.Id == actors.Owner.PersonId).Select(x => x.PublicId).SingleAsync();
        const string secret = "credencial-sintetica-194";
        var created = kind == nameof(TechnicalConnection)
            ? await connections.CreateAsync(JsonSerializer.SerializeToElement(new { code = "CON-CRUD194", name = "Conexión de aceptación",
                technicalPlatformId = platform.PublicId, type = TechnicalConnectionTypes.GenericRestApi, status = "Active",
                configurationJson = new { endpoint = "https://example.invalid" }, credentials = new { apiKey = secret } }))
            : await connectors.CreateAsync(JsonSerializer.SerializeToElement(new { code = "CTR-CRUD194", name = "Conector de aceptación",
                technicalConnectionId = connection.PublicId, technicalOwnerPersonId = ownerId, readOnlyMode = true, supportsRemediation = false }));
        Assert.True((int)created.Status < 400, JsonSerializer.Serialize(created));
        var id = kind == nameof(TechnicalConnection)
            ? await db.TechnicalConnections.IgnoreQueryFilters().Where(x => x.Code == "CON-CRUD194").Select(x => x.PublicId).SingleAsync()
            : await db.Connectors.IgnoreQueryFilters().Where(x => x.Code == "CTR-CRUD194").Select(x => x.PublicId).SingleAsync();

        async Task FinishAndAssert(int expected)
        {
            var root = await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.EntityType == kind && x.FinishedAt == null);
            if (root is not null)
            {
                Assert.Equal(expected - 1, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog" && x.ResourceId == id));
                root.Status = ExecutionQueueStatuses.Running; root.StartedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
                if (root.OperationType == ExecutionOperationTypes.Delete)
                {
                    var applied = kind == nameof(TechnicalConnection)
                        ? await lifecycle.ApplyDeleteTechnicalConnectionByInternalIdAsync(root.EntityId!.Value, root.Id)
                        : await lifecycle.ApplyDeleteConnectorByInternalIdAsync(root.EntityId!.Value, root.Id);
                    Assert.True((int)applied.Status < 400, JsonSerializer.Serialize(applied));
                }
                else if (kind == nameof(TechnicalConnection)) await connections.ApplyModelChangeByInternalTaskIdAsync(root.Id);
                else await connectors.ApplyModelChangeByInternalTaskIdAsync(root.Id);
                await FinishTechnicalNotice194Async(db, root);
                // Una persistencia posterior no vuelve a publicar el resultado de este intento.
                await db.SaveChangesAsync();
            }
            var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == id).ToArrayAsync();
            Assert.Equal(expected, facts.Length);
            Assert.All(facts, fact => { Assert.Equal("ProcessResult", fact.Kind); Assert.Equal(kind, fact.ResourceType); });
            foreach (var fact in facts)
            {
                var recipients = await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync();
                Assert.Equal(new[] { actors.Requester.Id, actors.Owner.Id }.OrderBy(x => x), recipients);
            }
            Assert.DoesNotContain(secret, JsonSerializer.Serialize(facts));
            Assert.DoesNotContain("REPLACEMENT_PENDING", JsonSerializer.Serialize(facts));
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
        }
        async Task Patch(object changes)
        {
            var version = kind == nameof(TechnicalConnection)
                ? await db.TechnicalConnections.Where(x => x.PublicId == id).Select(x => x.RowVersion).SingleAsync()
                : await db.Connectors.Where(x => x.PublicId == id).Select(x => x.RowVersion).SingleAsync();
            var payload = JsonSerializer.SerializeToElement(new { rowVersion = Convert.ToBase64String(version), changes });
            var result = kind == nameof(TechnicalConnection) ? await connections.PatchAsync(id, payload) : await connectors.PatchAsync(id, payload);
            Assert.True((int)result.Status < 400, JsonSerializer.Serialize(result));
        }
        await FinishAndAssert(1);
        await Patch(new { name = "Destino actualizado" }); await FinishAndAssert(2);
        await Patch(new { name = "Destino actualizado" }); await FinishAndAssert(2);
        await Patch(new { status = "Inactive" }); await FinishAndAssert(3);
        await Patch(new { status = "Active" }); await FinishAndAssert(4);
        var count = 4;
        if (kind == nameof(TechnicalConnection))
        {
            var version = await db.TechnicalConnections.Where(x => x.PublicId == id).Select(x => x.RowVersion).SingleAsync();
            var rotated = await connections.ReplaceCredentialsAsync(id, new ReplaceTechnicalConnectionCredentialsRequest {
                RowVersion = version, Values = new() { ["apiKey"] = secret + "-nueva" } });
            Assert.True((int)rotated.Status < 400, JsonSerializer.Serialize(rotated));
            await FinishAndAssert(++count);
        }
        var deleted = kind == nameof(TechnicalConnection)
            ? await lifecycle.DeleteTechnicalConnectionAsync(id, operationReason: "Baja de aceptación")
            : await lifecycle.DeleteConnectorAsync(id, operationReason: "Baja de aceptación");
        Assert.True((int)deleted.Status < 400, JsonSerializer.Serialize(deleted));
        await FinishAndAssert(++count);
        Assert.False(kind == nameof(TechnicalConnection) ? await db.TechnicalConnections.AnyAsync(x => x.PublicId == id)
            : await db.Connectors.AnyAsync(x => x.PublicId == id));
        Assert.True(kind == nameof(TechnicalConnection) ? await db.TechnicalConnections.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && x.IsDeleted)
            : await db.Connectors.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && x.IsDeleted));
    }
}
