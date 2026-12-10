using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class ConnectorPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public async Task SaveOnlyRetentionUsesTheApiAndRespectsApprovalAndGeneralVersion(int approvals, bool changeGeneralRule)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        var approver = await ConfigureTechnicalGovernanceAsync(fixture, nameof(Connector), approvals);
        await using var db = fixture.CreateContext();
        var general = new SystemParameter { Key = AccountRecipientRetentionPolicy.ParameterKey, Value = "Keep" };
        var connector = await db.Connectors.SingleAsync();
        connector.OperationalConfigurationJson = """{"mode":"Production","detalleInterno":{"visible":true}}""";
        db.Add(general);
        await db.SaveChangesAsync();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit);
        var service = new ConnectorConsoleApplicationService(db, null!, new SecretProtector(), audit, modelTasks: tasks);
        var defaults = await RecipientRetentionPolicyResolver.ReadDefaultsAsync(db, default);
        var result = await service.PatchAsync(seed.Connector, JsonSerializer.SerializeToElement(new
        {
            rowVersion = connector.RowVersion, changes = new { configuration = new { recipientRetentionMode = "Retire" } },
            reviewExistingRecipients = false,
            recipientRetentionGeneralVersion = defaults.Version, operationReason = "Guardar para los próximos ciclos"
        }));
        Assert.True(result.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(result.Value));
        var proposal = await db.ModelChangeRequests.Include(x => x.Snapshot).SingleAsync();
        if (approvals > 0)
        {
            Assert.Equal(ModelChangeRequestStatuses.PendingApproval, proposal.Status);
            Assert.Equal("Inherit", await ReadMode());
            if (changeGeneralRule)
            {
                general.Value = "Retire";
                await db.SaveChangesAsync();
            }
            var flow = await db.ApprovalWorkflows.SingleAsync(row => row.SourceId == proposal.PublicId);
            var decision = await new AccessChangeTaskApplicationService(db, approver, audit: audit)
                .ApproveAsync(proposal.PublicId, new("Aprobado", flow.PublicId));
            var reviewed = Assert.IsType<AccessChangeTaskDto>(decision.Value);
            Assert.Equal(changeGeneralRule ? ModelChangeRequestStatuses.Failed : ModelChangeRequestStatuses.Applied, reviewed.ApplicationStatus);
        }
        proposal = await db.ModelChangeRequests.AsNoTracking().Include(x => x.Snapshot).SingleAsync();
        Assert.Equal(changeGeneralRule ? "Inherit" : "Retire", await ReadMode());
        Assert.Equal(changeGeneralRule ? ModelChangeRequestStatuses.Failed : ModelChangeRequestStatuses.Applied, proposal.Status);
        if (changeGeneralRule) Assert.Equal(ModelChangeApprovalStatuses.Approved, proposal.ApprovalStatus);
        Assert.Equal(changeGeneralRule ? "VersionConflict" : null, (await db.ModelChangeAttempts.SingleAsync()).FailureCode);
        Assert.Contains("recipientRetentionMode", proposal.Snapshot.BeforeJson);
        Assert.Equal(!changeGeneralRule, proposal.Snapshot.EffectiveJson?.Contains("Retire") == true);
        Assert.Null(proposal.ExecutionQueueItemId);
        var saved = await db.Connectors.AsNoTracking().SingleAsync();
        Assert.True(JsonNode.Parse(saved.OperationalConfigurationJson)!["detalleInterno"]!["visible"]!.GetValue<bool>());
        Assert.False(await db.ExecutionQueueItems.AnyAsync(row => row.JobType != ExecutionQueueTypes.Notification));

        async Task<string> ReadMode() => AccountRecipientRetentionPolicy.ReadConnectorMode(
            (await db.Connectors.AsNoTracking().SingleAsync()).OperationalConfigurationJson);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SavingRetentionWithAnOperationalChangeKeepsTheWorker()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        await ConfigureTechnicalGovernanceAsync(fixture, nameof(Connector), 0);
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit);
        var service = new ConnectorConsoleApplicationService(db, null!, new SecretProtector(), audit, modelTasks: tasks);
        var connector = await db.Connectors.SingleAsync();
        var result = await service.PatchAsync(seed.Connector, JsonSerializer.SerializeToElement(new
        {
            rowVersion = connector.RowVersion, changes = new { configuration = new { recipientRetentionMode = "Keep", applicationCode = "DESTINO-EXTERNO" } },
            recipientRetentionGeneralVersion = (await RecipientRetentionPolicyResolver.ReadDefaultsAsync(db, default)).Version
        }));
        Assert.True(result.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(result.Value));
        Assert.Empty(await db.ModelChangeRequests.ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync(row => row.JobType == ExecutionQueueTypes.TechnicalCatalogLifecycle);
        Assert.Equal(ExecutionOperationTypes.UpdateAttributes, task.OperationType);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(row => row.JobType == ExecutionQueueTypes.AccountRecipientRetentionReview));
        Assert.Equal("Inherit", AccountRecipientRetentionPolicy.ReadConnectorMode(
            (await db.Connectors.AsNoTracking().SingleAsync()).OperationalConfigurationJson));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetentionGovernedProposalCapturesIntentOutsideTheDefinitionAndAppliesOnlyAfterAuthorization(bool hasRecipient)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedSqlMaintenanceAsync(fixture);
        await ConfigureTechnicalGovernanceAsync(fixture, nameof(Connector), 0);
        long taskId, requesterId, maximumRecipientId = 0;
        await using (var db = fixture.CreateContext())
        {
            db.SystemParameters.Add(new() { Key = AccountRecipientRetentionPolicy.ParameterKey, Value = "Keep" });
            await db.SaveChangesAsync();
            var connector = await db.Connectors.SingleAsync();
            var requester = new SysUser { Username = "solicitante-retencion", Email = "solicitante-retencion@example.invalid",
                DisplayName = "Solicitante", IsActive = true };
            db.Add(requester); await db.SaveChangesAsync(); requesterId = requester.Id;
            if (hasRecipient)
            {
                var person = new Person { FirstName = "Persona", LastName = "Revisión", EmployeeNumber = "REV-GOB" };
                var app = new BusinessApplication { Code = "APP-REV-GOB", Name = "Aplicación de revisión" };
                db.AddRange(person, app); await db.SaveChangesAsync();
                var account = new Account { Username = "receptor-revision", PersonId = person.Id,
                    TechnicalPlatformId = (await db.TechnicalPlatforms.SingleAsync()).Id };
                var target = new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id };
                db.AddRange(account, target); await db.SaveChangesAsync();
                var relation = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                    TechnicalConnectionId = connector.TechnicalConnectionId };
                db.Add(relation); await db.SaveChangesAsync();
                var recipient = new ApplicationConnectorAccountRecipient { PersonId = person.Id,
                    BusinessApplicationConnectorId = target.Id, AccountTechnicalConnectionId = relation.Id };
                db.Add(recipient); await db.SaveChangesAsync(); maximumRecipientId = recipient.Id;
            }
            var configuration = (await ConnectorPutAsync(fixture, seed.Connector))["configuration"]!.DeepClone();
            configuration["recipientRetentionMode"] = "Retire";
            var defaults = await RecipientRetentionPolicyResolver.ReadDefaultsAsync(db, default);
            var audit = PartialUpdateSqlFixture.Audit(db);
            var submitter = new LocalModelChangeTestActor(requester).ForSubmission();
            var tasks = new AccessChangeTaskApplicationService(db, submitter, audit: audit);
            var service = new ConnectorConsoleApplicationService(db, null!, new SecretProtector(), audit,
                modelTasks: tasks, retentionQueue: new SATAxis.Infrastructure.Services.ExecutionQueueService(db));
            var result = await service.PatchAsync(seed.Connector, JsonSerializer.SerializeToElement(new {
                rowVersion = connector.RowVersion, changes = new { configuration }, reviewExistingRecipients = true,
                recipientRetentionGeneralVersion = defaults.Version, operationReason = "Retirar vínculos que ya no se necesiten" }));
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            var task = await db.ExecutionQueueItems.SingleAsync(); taskId = task.Id;
            task.RequestedBySysUserId = requesterId; await db.SaveChangesAsync();
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
            Assert.Contains("recipientRetentionMode", snapshot.AfterJson);
            Assert.DoesNotContain("reviewExistingRecipients", snapshot.AfterJson);
            // La evidencia privada conserva la orden y el límite capturado; no es estado editable.
            Assert.Contains("recipientRetentionReview", snapshot.ApplicationCheckpointJson);
            Assert.Empty(await db.ModelChangeRequests.ToArrayAsync());
            var intent = JsonNode.Parse(snapshot.ApplicationCheckpointJson!)!["recipientRetentionReview"]!.Deserialize<RecipientRetentionReviewIntent>()!;
            Assert.True(intent.Requested); Assert.Equal(connector.Id, intent.ConnectorId); Assert.Equal(maximumRecipientId, intent.MaximumRecipientId);
            Assert.Equal("Inherit", AccountRecipientRetentionPolicy.ReadConnectorMode(connector.OperationalConfigurationJson));
            Assert.DoesNotContain(await db.ExecutionQueueItems.ToArrayAsync(), x => x.JobType == ExecutionQueueTypes.AccountRecipientRetentionReview);
        }
        await using var apply = fixture.CreateContext();
        var authorizedTask = await apply.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
        authorizedTask.Status = ExecutionQueueStatuses.Running; await apply.SaveChangesAsync();
        await ApplyTechnicalModelAsync(apply, true, taskId);
        Assert.Equal("Retire", AccountRecipientRetentionPolicy.ReadConnectorMode((await apply.Connectors.AsNoTracking().SingleAsync()).OperationalConfigurationJson));
        var review = await apply.ExecutionQueueItems.SingleOrDefaultAsync(x => x.JobType == ExecutionQueueTypes.AccountRecipientRetentionReview);
        if (hasRecipient)
        {
            Assert.NotNull(review);
            Assert.Equal(requesterId, review.RequestedBySysUserId);
            Assert.Equal(maximumRecipientId, RecipientRetentionReviewCheckpoint.Read(review.ResultJson)!.MaximumRecipientId);
        }
        else Assert.Null(review);
    }

    [Fact]
    public async Task RetentionPatchPreservesOmittedModeAndValidatesExplicitConfigurationAndVersion()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var entity = await db.Connectors.SingleAsync();
        entity.OperationalConfigurationJson = "{\"recipientRetentionMode\":\"Keep\"}";
        await db.SaveChangesAsync();
        var patch = JsonSerializer.SerializeToElement(new { rowVersion = entity.RowVersion, changes = new { description = "Descripción conservando regla" } });
        await SaveAndApplyAsync(patch);
        Assert.Equal("Keep", AccountRecipientRetentionPolicy.ReadConnectorMode((await db.Connectors.AsNoTracking().SingleAsync()).OperationalConfigurationJson));
        var configuration = (await ConnectorPutAsync(fixture, seed.Connector))["configuration"]!.DeepClone();
        configuration["recipientRetentionMode"] = "Inherit";
        var defaults = await RecipientRetentionPolicyResolver.ReadDefaultsAsync(db, default);
        var request = JsonSerializer.SerializeToElement(new { rowVersion = (await db.Connectors.AsNoTracking().SingleAsync()).RowVersion,
            changes = new { configuration }, reviewExistingRecipients = false, recipientRetentionGeneralVersion = defaults.Version });
        await SaveAndApplyAsync(request);
        Assert.Equal("Inherit", AccountRecipientRetentionPolicy.ReadConnectorMode((await db.Connectors.AsNoTracking().SingleAsync()).OperationalConfigurationJson));
        var stale = JsonSerializer.SerializeToElement(new { rowVersion = (await db.Connectors.AsNoTracking().SingleAsync()).RowVersion,
            changes = new { description = "No guardar" }, recipientRetentionGeneralVersion = "otra-version" });
        Assert.Equal(UseCaseHttpStatus.Conflict, (await GovernedConnectors(db).PatchAsync(seed.Connector, stale)).Status);
        Assert.NotEqual("No guardar", (await db.Connectors.AsNoTracking().SingleAsync()).Description);
        var serialized = JsonSerializer.SerializeToNode(new PutConnectorConfigurationRequest(), Json)!.AsObject();
        serialized.Remove("recipientRetentionMode");
        Assert.Throws<JsonException>(() => serialized.Deserialize<PutConnectorConfigurationRequest>(Json));
        Assert.Throws<JsonException>(() => RecipientRetentionReviewTransport.Read(JsonDocument.Parse("{\"reviewExistingRecipients\":null}").RootElement));
        Assert.Throws<JsonException>(() => RecipientRetentionReviewTransport.Read(JsonDocument.Parse("{\"reviewExistingRecipients\":true,\"reviewExistingRecipients\":false}").RootElement));

        async Task SaveAndApplyAsync(JsonElement change)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await GovernedConnectors(db).PatchAsync(seed.Connector, change)).Status);
            var proposal = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Connector)
                && x.JobType == ExecutionQueueTypes.TechnicalCatalogLifecycle && x.FinishedAt == null);
            Assert.Equal(WorkerDispatchStatuses.WaitingManual, WorkerDispatchMetadata.ReadFromResult(proposal.ResultJson)?.Status);
            proposal.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            await ApplyTechnicalModelAsync(db, true, proposal.Id);
            var completed = await new SATAxis.Infrastructure.Services.ExecutionQueueService(db).CompleteByInternalIdAsync(proposal.Id, new(true));
            Assert.Equal(ExecutionQueueStatuses.Completed, completed!.Status);
        }
    }
}
