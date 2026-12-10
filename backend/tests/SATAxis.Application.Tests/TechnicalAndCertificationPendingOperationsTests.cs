using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalAndCertificationPendingOperationsTests
{
    [Theory]
    [InlineData("TechnicalPlatform")]
    [InlineData("TechnicalConnection")]
    [InlineData("Connector")]
    public async Task TechnicalInfrastructureKeepsItsOwnTasksButNotTheAccountsTasks(string type)
    {
        await using var db = Database(); var data = await Seed(db, "OWN-" + type);
        var own = type switch {
            "TechnicalPlatform" => await Proposal(db, data.Platform, new { Status = "Active" }, new { Status = "Inactive" }),
            "TechnicalConnection" => await Proposal(db, data.Connection, new { Status = "Active" }, new { Status = "Inactive" }),
            _ => await Proposal(db, data.Connector, new { Status = "Active" }, new { Status = "Inactive" }) };
        var account = await Proposal(db, data.Account, new { }, new { });
        var access = Access(data, "OWN-ACCESS-" + type); db.Add(access); await db.SaveChangesAsync();
        var states = type switch { "TechnicalPlatform" => await States(db, data.Platform), "TechnicalConnection" => await States(db, data.Connection), _ => await States(db, data.Connector) };
        Assert.Equal(own.PublicId, Assert.Single(Assert.Single(states).PendingOperations).TaskId);
        var accountState = Assert.Single(await States(db, data.Account));
        Assert.Contains(accountState.PendingOperations, operation => operation.TaskId == account.PublicId);
        Assert.Contains(accountState.PendingOperations, operation => operation.TaskId == access.PublicId);
    }

    [Fact]
    public async Task TechnicalScopesKeepDistinctRequestsAndOnlySuppressTheirRealDescendants()
    {
        await using var db = Database();
        await VerifyTechnicalScopes(db);
    }

    [Fact]
    public async Task ProposedRecipientsAndApplicationModelsAppearAtBothExactEndpoints()
    {
        await using var db = Database();
        await VerifyProposals(db);
    }

    [Fact]
    public async Task CertificationKeepsRunOriginCanonicalCasesReportsAndExpirationSeparate()
    {
        await using var db = Database();
        await VerifyCertification(db);
    }

    [Fact]
    public async Task AccountDeletionRemainsOnAccountWithoutPropagatingToTechnicalCatalogs()
    {
        await using var db = Database();
        var data = await Seed(db, "DELETE");
        var link = new AccountTechnicalConnection { AccountId = data.Account.Id, ConnectorId = data.Connector.Id,
            TechnicalConnectionId = data.Connection.Id, ExternalAccountId = "delete-test" };
        db.Add(link); await db.SaveChangesAsync();
        var applicationLink = await db.BusinessApplicationConnectors.SingleAsync(item => item.BusinessApplicationId == data.Application.Id);
        var recipient = new ApplicationConnectorAccountRecipient { PersonId = data.Person.Id,
            BusinessApplicationConnectorId = applicationLink.Id, AccountTechnicalConnectionId = link.Id };
        db.Add(recipient); await db.SaveChangesAsync();
        var frozen = new { RecipientIds = new[] { recipient.Id }, ConnectorIds = new[] { data.Connector.Id } };
        var deletion = await Proposal(db, data.Account, frozen, frozen);
        deletion.OperationType = "Delete"; await db.SaveChangesAsync();
        foreach (var states in new[] { await States(db, data.Application), await States(db, data.Connector),
            await States(db, data.Connection), await States(db, data.Platform) })
            Assert.Empty(states);
        Assert.Contains(Assert.Single(await States(db, data.Account)).PendingOperations, operation => operation.TaskId == deletion.PublicId);
        Assert.Empty(await States(db, data.OtherApplication));
        Assert.Empty(await States(db, data.OtherConnector));
        deletion.Status = ExecutionQueueStatuses.Cancelled; await db.SaveChangesAsync();
        Assert.Empty(await States(db, data.Application));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlTechnicalAndCertificationPendingProjectionPreservesExactScopes()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await VerifyTechnicalScopes(db, "SQL1");
        await VerifyProposals(db, "SQL2");
        await VerifyCertification(db, "SQL3");
    }

    private static async Task VerifyTechnicalScopes(SataxisDbContext db, string tag = "TECH")
    {
        var data = await Seed(db, tag);
        var root = await Proposal(db, data.Role, new { TechnicalPermissionIds = Array.Empty<long>() },
            new { TechnicalPermissionIds = new[] { data.Permission.Id } });
        root.PayloadJson = "{\"businessPolicyScopes\":[{\"entityType\":\"TechnicalRole\",\"operationType\":\"Deactivate\"},{\"entityType\":\"TechnicalRole\",\"operationType\":\"UpdateAttributes\"}]}";
        var rename = await Proposal(db, data.Role, new { TechnicalPermissionIds = new[] { data.Permission.Id } },
            new { TechnicalPermissionIds = new[] { data.Permission.Id } });
        var independent = Access(data, tag + "-A");
        var derived = Access(data, tag + "-B");
        derived.RemediationType = "ManualRevoke";
        derived.RecommendedAction = "Revoke";
        db.AddRange(independent, derived); await db.SaveChangesAsync();
        db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId = derived.Id, ExecutionQueueItemId = root.Id });
        await db.SaveChangesAsync();

        Assert.Empty(await States(db, data.Permission));
        var account = Assert.Single(await States(db, data.Account));
        Assert.Empty(account.GovernedOperations);
        Assert.Equal(2, account.PendingOperations.Count);
        Assert.All(account.PendingOperations, item => Assert.Equal(nameof(AccessRemediationTask), item.TaskKind));
        var role = Assert.Single(await States(db, data.Role));
        Assert.Equal(2, role.GovernedOperations.Count);
        Assert.DoesNotContain(role.PendingOperations, item => item.TaskId == independent.PublicId);
        Assert.DoesNotContain(role.PendingOperations, item => item.TaskId == derived.PublicId);
        Assert.DoesNotContain(Assert.Single(await States(db, data.Application)).PendingOperations, item => item.TaskId == independent.PublicId);
        Assert.True(Assert.Single(Assert.Single(await States(db, data.Application)).PendingOperations,
            item => item.TaskId == root.PublicId).CanManageFromContext);
        Assert.Empty(await States(db, data.OtherApplication));
        Assert.Empty(await States(db, data.OtherConnector));
        Assert.Empty(await States(db, data.Connection));
        Assert.Empty(await States(db, data.Platform));

        var person = (await new PersonPublicBoundaryService(db).ToResponsesAsync([data.Person])).Single();
        Assert.Contains(person.PendingOperations, item => item.TaskId == independent.PublicId);
        independent.Status = AccessRemediationStatuses.Cancelled;
        derived.Status = AccessRemediationStatuses.Cancelled;
        root.Status = ExecutionQueueStatuses.Cancelled; rename.Status = ExecutionQueueStatuses.Cancelled;
        await db.SaveChangesAsync();
        Assert.Empty(await States(db, data.Account));
        Assert.Empty(await States(db, data.Role));
    }

    private static async Task VerifyProposals(SataxisDbContext db, string tag = "PROP")
    {
        var data = await Seed(db, tag);
        var before = new { Recipients = new[] { new { Id = 1, ApplicationId = data.Application.PublicId,
            ConnectorId = data.Connector.PublicId, Status = "Active", SelectionSource = "Manual" } } };
        var note = await Proposal(db, data.Account, before, before);
        Assert.Empty(await States(db, data.Application));
        var removal = await Proposal(db, data.Account, before, new { Recipients = Array.Empty<object>() });
        Assert.Empty(await States(db, data.Application));
        Assert.Contains(Assert.Single(await States(db, data.Account)).PendingOperations, item => item.TaskId == removal.PublicId);
        Assert.Empty(await States(db, data.Connector));
        Assert.Empty(await States(db, data.OtherApplication));
        Assert.Empty(await States(db, data.OtherConnector));
        var model = await Proposal(db, data.Application, new { }, new {
            Baseline = new { Connectors = new[] { new { ConnectorId = data.Connector.PublicId } },
                Roles = new[] { new { Id = data.Role.PublicId, RowVersion = "AQID", Definition = new { TechnicalPermissionIds = new[] { data.Permission.PublicId } } } } },
            Definition = new { Application = new { ConnectorIds = new[] { data.OtherConnector.PublicId } },
                Roles = new[] { new { Id = data.Role.PublicId, Operation = "Update",
                    Definition = new { TechnicalPermissionIds = Array.Empty<Guid>(), RoleRelations = Array.Empty<object>() } } } }
        });
        foreach (var connector in new[] { data.Connector, data.OtherConnector })
            Assert.Empty(await States(db, connector));
        Assert.Empty(await States(db, data.Role));
        var profile = new PutBusinessApplicationRequest { Code = data.Application.Code, Name = data.Application.Name,
            Description = "", Criticality = "Medium", Status = "Active", CertificationFrequency = "Annual", BusinessProcessIds = [] };
        var ownRoleDefinition = new SATAxis.Application.TechnicalAccess.SaveTechnicalRoleModelRequest(data.Role.Code, data.Role.Name,
            data.Application.PublicId, data.Connector.PublicId, "", "Medium", "Active", []);
        var pure = await Proposal(db, data.Application, new { }, new {
            Baseline = new { Profile = Infrastructure.Operations.ModelDefinitions.BusinessApplicationProfileDefinition.From(profile.ToSaveRequest()), Connectors = new[] { new { ConnectorId = data.Connector.PublicId } } },
            Definition = Infrastructure.Operations.ModelDefinitions.BusinessApplicationDefinition.From(new SaveBusinessApplicationDefinitionRequest(new(data.Application.Code, data.Application.Name,
                "", "Medium", null, null, "Active", "Annual", [], [data.Connector.PublicId]), null, [],
                [new(Guid.NewGuid(), data.Role.PublicId, "Update", ownRoleDefinition, "AQID")], null))
        });
        Assert.Contains(Assert.Single(await States(db, data.Role)).PendingOperations, item => item.TaskId == pure.PublicId);
        Assert.DoesNotContain(Assert.Single(await States(db, data.Role)).PendingOperations, item => item.TaskId == model.PublicId);
        Assert.Empty(await States(db, data.Permission));
        var labor = new LaborRole { Code = tag + "-LR", Name = "Rol laboral" };
        db.Add(labor); await db.SaveChangesAsync();
        var composition = await Proposal(db, labor, new { TechnicalRoleIds = Array.Empty<Guid>() },
            new { TechnicalRoleIds = new[] { data.Role.PublicId } });
        var unchanged = await Proposal(db, labor, new { TechnicalRoleIds = new[] { data.Role.PublicId } },
            new { TechnicalRoleIds = new[] { data.Role.PublicId } });
        var visible = Assert.Single(await States(db, data.Role));
        Assert.DoesNotContain(visible.PendingOperations, item => item.TaskId == composition.PublicId);
        Assert.Contains(Assert.Single(await States(db, labor)).PendingOperations, item => item.TaskId == composition.PublicId);
        Assert.DoesNotContain(visible.PendingOperations, item => item.TaskId == unchanged.PublicId);
        Assert.Empty(visible.GovernedOperations);
    }

    private static async Task VerifyCertification(SataxisDbContext db, string tag = "CERT")
    {
        var data = await Seed(db, tag);
        var campaign = new CertificationCampaign { Code = tag + "-C", Name = "Campaña" };
        var foreign = new CertificationCampaign { Code = tag + "-F", Name = "Otra Campaña" };
        db.AddRange(campaign, foreign); await db.SaveChangesAsync();
        var first = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = tag + "-1" };
        var second = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = tag + "-2" };
        db.AddRange(first, second); await db.SaveChangesAsync();
        var firstJob = await Queue(db, campaign, CertificationCampaignQueueJobTypes.Execute);
        var secondJob = await Queue(db, campaign, CertificationCampaignQueueJobTypes.Execute);
        db.AddRange(new CertificationCampaignEvent { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = first.Id,
            Stage = "EvaluationStarted", DetailsJson = JsonSerializer.Serialize(new { executionQueueItemPublicId = firstJob.PublicId }) },
            new CertificationCampaignEvent { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = second.Id,
                Stage = "EvaluationStarted", DetailsJson = JsonSerializer.Serialize(new { executionQueueItemPublicId = secondJob.PublicId }) });
        var item = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = first.Id,
            PersonId = data.Person.Id, AccountId = data.Account.Id, TechnicalRoleId = data.Role.Id, AccessDisplayName = "Acceso" };
        db.Add(item); await db.SaveChangesAsync();
        var access = Access(data, tag + "-ACCESS"); access.CertificationCampaignId = campaign.Id; access.CertificationItemId = item.Id;
        db.Add(access); await db.SaveChangesAsync();
        var run = Assert.Single(await States(db, first));
        Assert.Contains(run.PendingOperations, operation => operation.TaskId == firstJob.PublicId && operation.TaskKind == "WorkerTask"
            && operation.PresentationState == "Paused" && operation.ElementLabel!.Contains(first.RunNumber));
        Assert.Contains(run.PendingOperations, operation => operation.TaskId == access.PublicId);
        Assert.DoesNotContain(run.PendingOperations, operation => operation.TaskId == secondJob.PublicId);
        Assert.Empty(run.GovernedOperations);
        Assert.Empty(await States(db, foreign));
        var campaignState = Assert.Single(await States(db, campaign));
        Assert.Contains(campaignState.PendingOperations, operation => operation.TaskId == firstJob.PublicId);
        Assert.Contains(campaignState.PendingOperations, operation => operation.TaskId == secondJob.PublicId);
        Assert.Contains(campaignState.PendingOperations, operation => operation.TaskId == access.PublicId);
        await AssertCampaignViewsMatchAsync(db, campaign, campaignState);

        var definition = new ReportDefinition { Code = tag + "-REPORT", Name = "Reporte" };
        db.Add(definition); await db.SaveChangesAsync();
        var report = new ReportRun { ReportDefinitionId = definition.Id, RunNumber = tag + "-R", CertificationRunPublicId = first.PublicId };
        db.Add(report); await db.SaveChangesAsync();
        var reportJob = await Queue(db, report, ExecutionQueueTypes.ReportGeneration);
        Assert.Contains(Assert.Single(await States(db, first)).PendingOperations, operation => operation.TaskId == reportJob.PublicId);
        Assert.DoesNotContain(Assert.Single(await States(db, second)).PendingOperations, operation => operation.TaskId == reportJob.PublicId);
        Assert.Empty(Assert.Single(await States(db, definition)).GovernedOperations);
        Assert.Equal(reportJob.PublicId, Assert.Single(Assert.Single(await States(db, definition)).PendingOperations).TaskId);
        reportJob.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        Assert.Empty(await States(db, definition));

        var old = new AccessDeviation { DeviationNumber = tag + "-OLD", DeviationType = "Excess", PersonId = data.Person.Id,
            AccountId = data.Account.Id, BusinessApplicationId = data.Application.Id, ConnectorId = data.Connector.Id,
            TechnicalPlatformId = data.Platform.Id, TechnicalRoleId = data.Role.Id };
        var current = new AccessDeviation { DeviationNumber = tag + "-CURRENT", DeviationType = "Excess", PersonId = data.Person.Id,
            AccountId = data.Account.Id, BusinessApplicationId = data.Application.Id, ConnectorId = data.Connector.Id,
            TechnicalPlatformId = data.Platform.Id, TechnicalRoleId = data.Role.Id };
        db.AddRange(old, current); await db.SaveChangesAsync();
        Assert.NotNull(old.AccessDeviationCaseId);
        Assert.Equal(old.AccessDeviationCaseId, current.AccessDeviationCaseId);
        var shared = Access(data, tag + "-SHARED"); shared.AccessDeviationId = old.Id;
        shared.RemediationType = "ManualRevoke"; shared.RecommendedAction = "Revoke";
        var exception = new AccessPolicyException { AccessDeviationId = old.Id, ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) };
        db.AddRange(shared, exception); await db.SaveChangesAsync();
        var exceptionJob = await Queue(db, exception, ExecutionQueueTypes.OperationalCatalogLifecycle);
        Assert.DoesNotContain(Assert.Single(await States(db, data.Account)).PendingOperations, operation => operation.TaskId == exceptionJob.PublicId);
        Assert.Empty(await States(db, data.OtherConnector));
        var caseState = Assert.Single(await States(db, current));
        Assert.Contains(caseState.PendingOperations, operation => operation.TaskId == shared.PublicId);
        Assert.Contains(caseState.PendingOperations, operation => operation.TaskId == exceptionJob.PublicId);
        var expiration = await Queue(db, exception, ExecutionQueueTypes.AccessModelReconciliation);
        expiration.EntityType = "AccessPolicyExceptionExpiration:" + exception.PublicId; await db.SaveChangesAsync();
        Assert.Contains(Assert.Single(await States(db, exception)).PendingOperations, operation => operation.TaskId == expiration.PublicId);
        var scheduled = new ScheduledJob { Code = tag + "-SCHED", Name = "Proceso", NextRunAt = DateTimeOffset.UtcNow.AddDays(1) };
        db.Add(scheduled); await db.SaveChangesAsync();
        Assert.Empty(await States(db, scheduled));
        var scheduledJob = await Queue(db, scheduled, ExecutionQueueTypes.ScheduledJob);
        Assert.Equal(scheduledJob.PublicId, Assert.Single(Assert.Single(await States(db, scheduled)).PendingOperations).TaskId);
    }

    private static async Task AssertCampaignViewsMatchAsync(SataxisDbContext db, CertificationCampaign campaign,
        GovernedEntityStateDto state)
    {
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        var actor = await db.CreateAdministratorAsync();
        var service = new CertificationWorkbenchApplicationService(new EfApplicationDataSession(db), null!,
            new ExecutionQueueService(db, actor), new CertificationScopeResolver(db, null!),
            new EffectiveAccessCalculationService(db), actor, PartialUpdateSqlFixture.Audit(db),
            permissions: new ResourcePermissionEvaluator(db, actor));
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var catalog = await service.GetCampaignsAsync(default);
        Assert.Equal(UseCaseHttpStatus.Ok, catalog.Status);
        var row = JsonSerializer.SerializeToElement(catalog.Value, options).EnumerateArray()
            .Single(item => item.GetProperty("id").GetGuid() == campaign.PublicId);
        var editor = await service.GetDraftForEditAsync(campaign.PublicId, default);
        var clone = await service.GetCampaignForCloneAsync(campaign.PublicId, default);
        Assert.Equal(UseCaseHttpStatus.Ok, editor.Status);
        Assert.Equal(UseCaseHttpStatus.Ok, clone.Status);
        var editorPayload = JsonSerializer.SerializeToElement(editor.Value, options);
        var clonePayload = JsonSerializer.SerializeToElement(clone.Value, options);
        Assert.True(editorPayload.GetProperty("canEdit").GetBoolean());
        Assert.True(clonePayload.GetProperty("cloneOnly").GetBoolean());
        foreach (var payload in new[] { row, editorPayload, clonePayload })
        {
            Assert.Equal(JsonSerializer.Serialize(state.GovernedOperations, options), payload.GetProperty("governedOperations").GetRawText());
            Assert.Equal(JsonSerializer.Serialize(state.PendingOperations, options), payload.GetProperty("pendingOperations").GetRawText());
        }
    }

    private sealed record Data(Person Person, TechnicalPlatform Platform, TechnicalConnection Connection,
        Connector Connector, Connector OtherConnector, BusinessApplication Application, BusinessApplication OtherApplication,
        Account Account, TechnicalRole Role, TechnicalPermission Permission);

    private static async Task<Data> Seed(SataxisDbContext db, string tag)
    {
        var person = new Person { EmployeeNumber = tag, FirstName = "Ana", LastName = "Prueba", Email = tag + "@example.test" };
        var platform = new TechnicalPlatform { Code = tag + "-P", Name = "Plataforma", Type = "SQLServer" };
        var application = new BusinessApplication { Code = tag + "-A", Name = "Aplicación" };
        var otherApplication = new BusinessApplication { Code = tag + "-B", Name = "Otra Aplicación" };
        db.AddRange(person, platform, application, otherApplication); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = tag + "-C", Name = "Conexión", TechnicalPlatformId = platform.Id, Type = "SqlServer" };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = tag + "-X", Name = "Conector", TechnicalConnectionId = connection.Id };
        var otherConnector = new Connector { Code = tag + "-Y", Name = "Otro Conector", TechnicalConnectionId = connection.Id };
        var account = new Account { Username = tag, PersonId = person.Id, TechnicalPlatformId = platform.Id };
        var resource = new TechnicalAccessResource { Code = tag + "-RESOURCE", TechnicalConnectionId = connection.Id,
            BusinessApplicationId = application.Id, ExternalReference = tag, ExternalReferenceType = "Text" };
        db.AddRange(connector, otherConnector, account, resource); await db.SaveChangesAsync();
        db.AddRange(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id },
            new BusinessApplicationConnector { BusinessApplicationId = otherApplication.Id, ConnectorId = connector.Id });
        var permission = new TechnicalPermission { Code = tag + "-PERM", Name = "Permiso", BusinessApplicationId = application.Id,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Action = "Read" };
        var role = new TechnicalRole { Code = tag + "-ROLE", Name = "Rol", BusinessApplicationId = application.Id,
            ConnectorId = connector.Id, MaterializationMode = "PlatformEntitlement", TechnicalAccessResourceId = resource.Id };
        db.AddRange(permission, role); await db.SaveChangesAsync();
        return new(person, platform, connection, connector, otherConnector, application, otherApplication, account, role, permission);
    }

    private static AccessRemediationTask Access(Data data, string number) => new() { TaskNumber = number,
        PersonId = data.Person.Id, AccountId = data.Account.Id, TechnicalPlatformId = data.Platform.Id,
        BusinessApplicationId = data.Application.Id, ConnectorId = data.Connector.Id, TechnicalRoleId = data.Role.Id,
        Status = AccessRemediationStatuses.Created, RemediationType = "ManualGrant" };
    private static SataxisDbContext Database() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase("TechnicalPending_" + Guid.NewGuid().ToString("N")).Options);
    private static Task<IReadOnlyList<GovernedEntityStateDto>> States<T>(SataxisDbContext db, T entity) where T : PublicEntity
        => GovernedOperationSummaryQuery.LatestStatesByEntityAsync<T>(db, typeof(T).Name, [entity.PublicId]);
    private static async Task<ExecutionQueueItem> Queue<T>(SataxisDbContext db, T entity, string job) where T : PublicEntity
    {
        var task = new ExecutionQueueItem { JobType = job, EntityType = typeof(T).Name, EntityId = entity.Id,
            Status = ExecutionQueueStatuses.Paused, OperationType = ExecutionOperationTypes.UpdateAttributes };
        db.Add(task); await db.SaveChangesAsync(); return task;
    }
    private static async Task<ExecutionQueueItem> Proposal<T>(SataxisDbContext db, T entity, object before, object after) where T : PublicEntity
    {
        var task = await Queue(db, entity, ExecutionQueueTypes.TechnicalCatalogLifecycle);
        db.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = task.Id, EntityType = typeof(T).Name,
            EntityId = entity.Id, BeforeJson = JsonSerializer.Serialize(before), AfterJson = JsonSerializer.Serialize(after) });
        await db.SaveChangesAsync(); return task;
    }
}
