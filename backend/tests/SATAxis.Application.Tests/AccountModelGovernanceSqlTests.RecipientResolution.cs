using System.Data;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IncidentRecipientHttpRequiresTheVersionShownByTheFormBeforeItRegistersAnyProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Seeded data; AccessDeviation incident;
        await using (var db = fixture.CreateContext()) { data = await SeedAsync(db, approvals: true); incident = await IncidentAsync(db, data); }
        await fixture.StartAsync(provider => new AccessDeviationsController(null!, null!,
            Model(provider.GetRequiredService<SataxisDbContext>(), data.Requester), null!, null!));
        var route = $"/api/accessdeviations/{incident.PublicId}/recipientaccount";
        var body = JsonSerializer.SerializeToNode(IncidentRequest(data, incident), new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Post, route, body.ToJsonString()));
        fixture.SetRole(SysRoleCodes.Auditor);
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, route, body.ToJsonString()));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        foreach (var field in new[] { "accountId", "operationReason", "rowVersion" })
        {
            var missing = (JsonObject)body.DeepClone(); missing.Remove(field);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, missing.ToJsonString()));
        }
        var invalid = (JsonObject)body.DeepClone(); invalid["rowVersion"] = null;
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, invalid.ToJsonString()));
        invalid = (JsonObject)body.DeepClone(); invalid["requiredApprovalCount"] = 0;
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, invalid.ToJsonString()));
        var legacyReason = body.ToJsonString().Replace("{", "{\"reason\":\"Otra intención\",", StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post, route, legacyReason));
        await using (var concurrent = fixture.CreateContext())
        {
            var changed = await concurrent.AccessDeviations.SingleAsync(x => x.Id == incident.Id);
            changed.ResolutionNotes = "Cambio mientras estaba abierto el formulario"; await concurrent.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, route, body.ToJsonString()));
        await using (var verify = fixture.CreateContext())
        {
            Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
            Assert.Empty(await verify.AuditLogs.ToArrayAsync());
            // Otra apertura obtiene esta versión; el guardado anterior no la sustituye.
            body["rowVersion"] = Convert.ToBase64String((await verify.AccessDeviations.SingleAsync(x => x.Id == incident.Id)).RowVersion);
        }
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route, body.ToJsonString()));
        await AssertIncidentUnchangedAsync(fixture, data, incident.Id);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IncidentRecipientWaitsForApprovalAndAppliesOnlyItsExactApplication()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: true);
        var incident = await IncidentAsync(db, data);
        // Otra Aplicación comparte Conector y acceso esperado. Resolver la incidencia no la incluye.
        var extra = new BusinessApplication { Code = "AJENA", Name = "Otra Aplicación del mismo Conector" };
        db.Add(extra); await db.SaveChangesAsync();
        var responsible = new Person { EmployeeNumber = "RESP-INC", FirstName = "Ana", LastName = "Vera" };
        db.Add(responsible); await db.SaveChangesAsync();
        data.Approver.PersonId = responsible.Id;
        var affected = await db.BusinessApplications.SingleAsync(x => x.Id == data.NewRelation.BusinessApplicationId);
        affected.FunctionalOwnerPersonId = responsible.Id;
        var policy = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.UpdateConnectors);
        policy.Flows = [new(Guid.NewGuid(), "Destino de la incidencia", [ExecutionOperationTypes.UpdateConnectors],
            [new() { SourceId = "Targets.ApplicationFunctional" }])];
        var relation = new BusinessApplicationConnector { BusinessApplicationId = extra.Id, ConnectorId = data.NewConnector.Id };
        var role = new TechnicalRole { Code = "AJENO", Name = "Otro Rol", BusinessApplicationId = extra.Id, ConnectorId = data.NewConnector.Id,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
        db.AddRange(relation, role); await db.SaveChangesAsync();
        db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = (await db.LaborRoles.SingleAsync()).Id, TechnicalRoleId = role.Id }); await db.SaveChangesAsync();
        var model = Model(db, data.Requester);
        var response = await model.ResolveRecipientAccountDeviationAsync(incident.PublicId, IncidentRequest(data, incident));
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        var prepared = Assert.IsType<AccountModelSaveResponse>(response.Value);
        Assert.NotNull(prepared.Task);
        var task = await db.ExecutionQueueItems.SingleAsync(); var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(ExecutionOperationTypes.UpdateConnectors, task.OperationType);
        var context = (await new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, PartialUpdateSqlFixture.CurrentUser())
            .GetDeviationContextAsync(incident.PublicId))!;
        Assert.False(context.CanStartNewDecision);
        Assert.Contains(context.GovernedOperations!, operation => operation.TaskId == task.PublicId && operation.EntityType == nameof(Account));
        var state = Assert.Single(await GovernedOperationSummaryQuery.CurrentStatesByEntityAsync<AccessDeviation>(db,
            nameof(AccessDeviation), [incident.PublicId]));
        Assert.Contains(state.PendingOperations, operation => operation.TaskId == task.PublicId && operation.EntityType == nameof(Account));
        var obligation = Assert.Single(flow.Resolution!.Obligations);
        Assert.Equal(data.Approver.PublicId, obligation.UserId);
        Assert.Equal($"Application.Functional:{affected.Id}", Assert.Single(obligation.Responsibilities));
        Assert.Contains("INCIDENTE", prepared.Task.Summary);
        await AssertIncidentUnchangedAsync(fixture, data, incident.Id);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(data.Approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Aprobar selección", flow.PublicId,
            obligation.Level, obligation.Id, flow.ReportCycleId, Convert.ToBase64String(flow.RowVersion)))).Status);
        await AssertIncidentUnchangedAsync(fixture, data, incident.Id);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync(); await model.ApplyModelByInternalIdAsync(task.Id);
        await using (var verify = fixture.CreateContext())
        {
            var resolved = await verify.AccessDeviations.SingleAsync(x => x.Id == incident.Id);
            Assert.Equal(AccessDeviationStatuses.Closed, resolved.Status); Assert.Equal(data.Account.Id, resolved.AccountId);
            var selected = await verify.ApplicationConnectorAccountRecipients.SingleAsync(x => x.BusinessApplicationConnectorId == data.NewRelation.Id);
            Assert.Equal(ApplicationConnectorAccountRecipientSelectionSources.IncidentResolution, selected.SelectionSource);
            Assert.Equal(data.Account.Id, (await verify.AccountTechnicalConnections.SingleAsync(x => x.Id == selected.AccountTechnicalConnectionId)).AccountId);
            Assert.False(await verify.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == relation.Id));
            Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        }
        var count = await db.AccessRemediationTasks.CountAsync(); await model.ApplyModelByInternalIdAsync(task.Id);
        Assert.Equal(count, await db.AccessRemediationTasks.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task IncidentRecipientRejectionDoesNotCloseTheCaseOrCreateAccessWork() => VerifyIncidentConflictAsync("Rechazar");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task IncidentRecipientCannotApplyAfterTheCaseChanges() => VerifyIncidentConflictAsync("Incidencia");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task IncidentRecipientCannotApplyAfterItsApplicationConnectorChanges() => VerifyIncidentConflictAsync("Destino");

    private static async Task VerifyIncidentConflictAsync(string change)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: true); var incident = await IncidentAsync(db, data);
        if (change == "Destino") { incident.BusinessApplicationId = null; await db.SaveChangesAsync(); }
        var model = Model(db, data.Requester);
        Assert.Equal(UseCaseHttpStatus.Ok, (await model.ResolveRecipientAccountDeviationAsync(incident.PublicId, IncidentRequest(data, incident))).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); var flow = await db.ApprovalWorkflows.SingleAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(data.Approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (change == "Rechazar"
            ? await decisions.RejectAsync(task.PublicId, new("No autorizar", flow.PublicId))
            : await decisions.ApproveAsync(task.PublicId, new("Autorizar", flow.PublicId))).Status);
        if (change == "Incidencia") { incident.ResolutionNotes = "Otra revisión"; await db.SaveChangesAsync(); }
        if (change == "Destino")
        {
            // Se mantiene la fila y el Conector, pero cambia la Aplicación a un destino aún válido.
            var other = new BusinessApplication { Code = "CAMBIO", Name = "Destino sustituido" }; db.Add(other); await db.SaveChangesAsync();
            data.NewRelation.BusinessApplicationId = other.Id;
            (await db.TechnicalRoles.SingleAsync()).BusinessApplicationId = other.Id; await db.SaveChangesAsync();
        }
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyModelByInternalIdAsync(task.Id));
        await AssertIncidentUnchangedAsync(fixture, data, incident.Id);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ImmediateIncidentRecipientReactivatesOnlyItsExistingLinkAndKeepsTheAuditAtomic()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: false); var incident = await IncidentAsync(db, data);
        var policy = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.UpdateConnectors);
        policy.ExecutionMode = ActionExecutionModes.Immediate;
        var identity = await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == data.Account.Id && x.ConnectorId == data.NewConnector.Id);
        var link = new ApplicationConnectorAccountRecipient { PersonId = data.Person.Id, AccountTechnicalConnectionId = identity.Id,
            BusinessApplicationConnectorId = data.NewRelation.Id, Status = "Inactive", SelectionSource = ApplicationConnectorAccountRecipientSelectionSources.Manual };
        db.Add(link); await db.SaveChangesAsync(); var original = link.RowVersion.ToArray();
        var request = IncidentRequest(data, incident);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Model(db, data.Requester, new FailingAudit()).ResolveRecipientAccountDeviationAsync(
            incident.PublicId, request)).Status);
        db.ChangeTracker.Clear();
        Assert.Equal("Inactive", (await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.Id == link.Id)).Status);
        Assert.Equal(original, (await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.Id == link.Id)).RowVersion);
        Assert.Equal(AccessDeviationStatuses.Open, (await db.AccessDeviations.SingleAsync(x => x.Id == incident.Id)).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        var response = await Model(db, data.Requester).ResolveRecipientAccountDeviationAsync(incident.PublicId, request);
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status); Assert.Null(Assert.IsType<AccountModelSaveResponse>(response.Value).Task);
        Assert.Equal("Active", (await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.Id == link.Id)).Status);
        Assert.Equal(AccessDeviationStatuses.Closed, (await db.AccessDeviations.SingleAsync(x => x.Id == incident.Id)).Status);
        Assert.Equal(2, await db.ApplicationConnectorAccountRecipients.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IncidentRecipientAllowsItsWorkersHeartbeatAndProgressBeforeCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Seeded data; long taskId; const string worker = "resolucion-incidencia";
        await using (var seed = fixture.CreateContext())
        {
            data = await SeedAsync(seed, approvals: false); var incident = await IncidentAsync(seed, data);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Model(seed, data.Requester).ResolveRecipientAccountDeviationAsync(incident.PublicId, IncidentRequest(data, incident))).Status);
            var task = await seed.ExecutionQueueItems.SingleAsync(); taskId = task.Id;
            task.Status = ExecutionQueueStatuses.Running; task.LockedByWorkerName = worker; task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            task.LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-1); await seed.SaveChangesAsync();
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            await Model(business, data.Requester).ApplyModelByInternalIdAsync(taskId, ct);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10), timeout.Token);
            var progress = await queue.UpdateOwnedProgressByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10),
                new(80, 1, 1, "Destinatario aprobado aplicado"), timeout.Token);
            Assert.Equal(80, progress!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }

    private static ResolveRecipientAccountDeviationRequest IncidentRequest(Seeded data, AccessDeviation incident)
        => new(data.Account.PublicId, "Elegir receptor exacto de la incidencia") { RowVersion = incident.RowVersion.ToArray() };

    private static async Task<AccessDeviation> IncidentAsync(SataxisDbContext db, Seeded data)
    {
        data.Account.Status = "Active";
        db.Add(new AccountTechnicalConnection { AccountId = data.Account.Id, ConnectorId = data.NewConnector.Id,
            TechnicalConnectionId = data.NewConnector.TechnicalConnectionId });
        var incident = new AccessDeviation { DeviationNumber = "INCIDENTE", PersonId = data.Person.Id,
            TechnicalPlatformId = data.Account.TechnicalPlatformId, BusinessApplicationId = data.NewRelation.BusinessApplicationId,
            BusinessApplicationConnectorId = data.NewRelation.Id, Status = AccessDeviationStatuses.Open,
            DeviationType = AccessDeviationTypes.MissingRecipientAccount, Description = "Debe seleccionarse una Cuenta receptora" };
        db.Add(incident); await db.SaveChangesAsync(); return incident;
    }

    private static async Task AssertIncidentUnchangedAsync(PartialUpdateSqlFixture fixture, Seeded data, long incidentId)
    {
        await using var verify = fixture.CreateContext();
        var incident = await verify.AccessDeviations.SingleAsync(x => x.Id == incidentId);
        Assert.Equal(AccessDeviationStatuses.Open, incident.Status); Assert.Null(incident.AccountId);
        Assert.False(await verify.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == data.NewRelation.Id));
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        Assert.Single(await verify.AccountTechnicalConnections.Where(x => x.ConnectorId == data.NewConnector.Id).ToArrayAsync());
        Assert.Equal("Original", (await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id)).Notes);
    }
}
