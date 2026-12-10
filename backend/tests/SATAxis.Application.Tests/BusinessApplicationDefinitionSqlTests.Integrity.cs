using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationDefinitionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ChangingAnApplicationOwnerPreservesAnIndependentlyApprovedDescription()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var owner = new Person { EmployeeNumber = "A188", FirstName = "María", LastName = "Vera", EmploymentStatus = "Active" };
        var application = new BusinessApplication { Code = "A188", Name = "Pagos", Description = "Original" };
        db.AddRange(owner, application, ApplicationPolicy(nameof(BusinessApplication), "UpdateAttributes", approver));
        await db.SaveChangesAsync();
        var management = Management(db, requester);
        var baseDefinition = (await management.GetAsync(application.PublicId))!;
        await management.UpdateAsync(application.PublicId, ChangedApplication(baseDefinition, "description", JsonValue.Create("Descripción aprobada")!, "Actualizar descripción"));
        await management.UpdateAsync(application.PublicId, ChangedApplication(baseDefinition, "functionalOwnerPersonId", JsonValue.Create(owner.PublicId)!, "Sustituir responsable"));

        var queue = new ExecutionQueueService(db);
        var approvals = new AccessChangeTaskApplicationService(db, new ApplicationActor(approver), executionQueue: queue);
        var dispatch = new AccessChangeTaskApplicationService(db, new ApplicationActor(requester), executionQueue: queue);
        var proposals = await db.ExecutionQueueItems.OrderByDescending(x => x.Id).ToArrayAsync();
        Assert.Equal(2, proposals.Length);
        Assert.Equal(proposals[1].Id, proposals[0].PredecessorExecutionQueueItemId);
        foreach (var proposal in proposals)
        {
            var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == proposal.PublicId);
            Assert.Equal(UseCaseHttpStatus.Ok, (await approvals.ApproveAsync(proposal.PublicId, new("Revisado", flow.PublicId))).Status);
            var ready = (await dispatch.GetByIdAsync(proposal.PublicId))!;
            if (ready.WorkerDispatch?.Status == WorkerDispatchStatuses.WaitingManual)
                Assert.Equal(UseCaseHttpStatus.Ok, (await dispatch.ApplyNowAsync(new([proposal.PublicId]))).Status);
            var claim = await queue.ClaimNextAsync("prueba-responsable-aplicacion", TimeSpan.FromMinutes(5));
            Assert.Equal(proposal.PublicId, Assert.IsType<ExecutionQueueItemDto>(claim).PublicId);
            if (proposal.Id == proposals[0].Id)
                Assert.Equal(ExecutionQueueStatuses.Paused, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == proposals[1].Id)).Status);
            await ApplyDefinitionAsync(db, requester, await db.ExecutionQueueItems.SingleAsync(x => x.Id == proposal.Id));
            await queue.CompleteOwnedByInternalIdAsync(proposal.Id, "prueba-responsable-aplicacion", new(true));
            if (proposal.Id == proposals[0].Id)
                Assert.Equal("Original", (await management.GetAsync(application.PublicId))!.Description);
            db.ChangeTracker.Clear();
        }

        var current = (await management.GetAsync(application.PublicId))!;
        Assert.Equal("Descripción aprobada", current.Description);
        Assert.Equal(owner.Id, current.FunctionalOwnerPersonId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorAssignmentAndConfigurationWaitTogetherAndCanonicalValuesDoNotRequestAnotherApproval()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var connectorId = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var connector = await db.Connectors.SingleAsync();
        var owner = new Person { EmployeeNumber = "RESP-EXT", FirstName = "Ana", LastName = "Vera" };
        db.Add(owner);
        await db.SaveChangesAsync();
        approver.PersonId = owner.Id;
        connector.TechnicalOwnerPersonId = owner.Id;
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] {
            new ConnectorAccessMechanismConfiguration { Id = MechanismId, Name = "Tabla de prueba", Kind = "SqlEntitlementTable",
                Schema = "dbo", Table = "Accesos", AccountColumn = "Usuario", AccessColumn = "Rol", ApplicationColumn = "Sistema",
                ApplicationIdentifierType = "Int32" }
        } }, Json);
        var app = new BusinessApplication { Code = "APP", Name = "Original" };
        var identifierPolicy = ApplicationPolicy(nameof(BusinessApplication), "UpdateExternalIdentifier", approver);
        identifierPolicy.Flows = [new(Guid.NewGuid(), "Cambio de identificador", ["UpdateExternalIdentifier"],
            [new() { SourceId = "Targets.ConnectorTechnical" }])];
        db.AddRange(app, ApplicationPolicy(nameof(BusinessApplication), "UpdateAttributes", approver),
            ApplicationPolicy(nameof(BusinessApplication), "UpdateConnectors", approver),
            identifierPolicy);
        await db.SaveChangesAsync();
        var request = new SaveBusinessApplicationDefinitionRequest(PutBusinessApplicationRequest.From(app).ToSaveRequest()
            with { Name = "Revisada", ConnectorIds = [connectorId] }, Convert.ToBase64String(app.RowVersion), [], [], "Vincular aplicación al Conector", [],
            [new(connectorId, "00013", null)]);
        var result = await GovernedDefinitions(db, requester).SaveAsync(app.PublicId, request);
        Assert.Equal("Original", result.Application.Name); Assert.Empty(await db.BusinessApplicationConnectors.ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync();
        var workflows = await db.ApprovalWorkflows.ToArrayAsync(); Assert.Equal(2, workflows.Length);
        foreach (var workflow in workflows)
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new ApplicationActor(approver))
                .ApproveAsync(task.PublicId, new("Revisado", workflow.PublicId))).Status);
        await ApplyDefinitionAsync(db, requester, task);
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        var management = Management(db, requester);
        var effective = (await management.GetAsync(app.PublicId))!;
        var link = await db.BusinessApplicationConnectors.SingleAsync(); Assert.Equal("13", link.ExternalApplicationIdentifier);
        var noOp = new SaveBusinessApplicationDefinitionRequest(PutBusinessApplicationRequest.From(effective).ToSaveRequest(),
            Convert.ToBase64String(effective.RowVersion), [], [], null,
            ConnectorConfigurations: [new(connectorId, "013", Convert.ToBase64String(link.RowVersion))]);
        Assert.Equal(0, (await GovernedDefinitions(db, requester).SaveAsync(app.PublicId, noOp)).PendingChanges);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());

        var correction = noOp with { Reason = "Corregir el identificador externo",
            ConnectorConfigurations = [new(connectorId, "27", Convert.ToBase64String(link.RowVersion))] };
        var corrected = await GovernedDefinitions(db, requester).SaveAsync(app.PublicId, correction);
        Assert.Equal(1, corrected.PendingChanges);
        Assert.Equal("13", (await db.BusinessApplicationConnectors.SingleAsync()).ExternalApplicationIdentifier);
        var correctionTask = await db.ExecutionQueueItems.OrderBy(x => x.Id).LastAsync();
        var correctionFlow = await db.ApprovalWorkflows.OrderBy(x => x.Id).LastAsync();
        Assert.Equal(3, await db.ApprovalWorkflows.CountAsync());
        var obligation = Assert.Single(correctionFlow.Resolution!.Obligations);
        Assert.Equal($"Connector.Technical:{connector.Id}", Assert.Single(obligation.Responsibilities));
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new ApplicationActor(approver))
            .ApproveAsync(correctionTask.PublicId, new("Identificador revisado", correctionFlow.PublicId, obligation.Level,
                obligation.Id, correctionFlow.ReportCycleId, Convert.ToBase64String(correctionFlow.RowVersion)))).Status);
        await ApplyDefinitionAsync(db, requester, correctionTask);
        db.ChangeTracker.Clear();
        Assert.Equal("27", (await db.BusinessApplicationConnectors.SingleAsync()).ExternalApplicationIdentifier);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RejectedDefinitionDoesNotApplyAndChangedReferencesInvalidateAnApprovedDefinition()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var owner = new Person { EmployeeNumber = "RESP", FirstName = "Responsable", LastName = "Prueba" };
        var app = new BusinessApplication { Code = "APP", Name = "Original" };
        db.AddRange(owner, app, ApplicationPolicy(nameof(BusinessApplication), "UpdateAttributes", approver)); await db.SaveChangesAsync();
        var management = Management(db, requester);
        var first = (await management.GetAsync(app.PublicId))!;
        await management.UpdateAsync(app.PublicId, ChangedApplication(first, "name", JsonValue.Create("Rechazada")!, "Revisar el nombre propuesto."));
        var task = await db.ExecutionQueueItems.SingleAsync(); var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new ApplicationActor(approver))
            .RejectAsync(task.PublicId, new("No corresponde", flow.PublicId))).Status);
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await management.PrepareModelPopulationAsync(task.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => management.ApplyDefinitionModelAsync(task.Id));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Cancelled; await db.SaveChangesAsync();
        var second = (await management.GetAsync(app.PublicId))!; Assert.Equal("Original", second.Name);
        await management.UpdateAsync(app.PublicId, ChangedApplication(second, "functionalOwnerPersonId", JsonValue.Create(owner.PublicId)!, "Designar responsable funcional."));
        var next = await db.ExecutionQueueItems.OrderBy(x => x.Id).LastAsync();
        var nextFlow = await db.ApprovalWorkflows.OrderBy(x => x.Id).LastAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new ApplicationActor(approver))
            .ApproveAsync(next.PublicId, new("Revisado", nextFlow.PublicId))).Status);
        var changedOwner = await db.Persons.SingleAsync(x => x.Id == owner.Id); changedOwner.LastName = "Otra versión"; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => ApplyDefinitionAsync(db, requester, next));
        db.ChangeTracker.Clear();
        Assert.Null((await db.BusinessApplications.SingleAsync()).FunctionalOwnerPersonId);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == next.Id)).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FailureDuringApplicationRollsBackTheWholeDefinitionAndRetryAppliesOnce()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture);
        long taskId; SysUser requester;
        await using (var setup = fixture.CreateContext())
        {
            (requester, _) = await ActorsAsync(setup);
            await GovernedDefinitions(setup, requester).SaveAsync(null, Request(connector));
            var task = await setup.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running;
            await setup.SaveChangesAsync(); taskId = task.Id;
            await Management(setup, requester).PrepareModelPopulationAsync(task.Id);
        }
        await using (var failing = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(new FailFinalApplicationCheckpoint()).Options))
            await Assert.ThrowsAsync<InvalidOperationException>(() => Management(failing, requester).ApplyDefinitionModelAsync(taskId));
        await using var db = fixture.CreateContext();
        Assert.True((await db.BusinessApplications.SingleAsync()).CreationPending);
        Assert.Empty(await db.BusinessApplicationConnectors.ToArrayAsync()); Assert.Empty(await db.TechnicalRoles.ToArrayAsync());
        Assert.Empty(await db.TechnicalPermissions.ToArrayAsync()); Assert.Empty(await db.TechnicalAccessResources.ToArrayAsync());
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        var result = await Management(db, requester).ApplyDefinitionModelAsync(taskId);
        await Management(db, requester).ValidateModelResultAsync(taskId, result);
        await Management(db, requester).ApplyDefinitionModelAsync(taskId);
        Assert.False((await db.BusinessApplications.SingleAsync()).CreationPending);
        Assert.Equal(2, await db.TechnicalRoles.CountAsync()); Assert.Single(await db.TechnicalPermissions.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RoleContentsChangesConserveDirectionalScopeEvenWhenAllCatalogTargetIdsAlreadyExist()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var original = Request(connector);
        var created = await GovernedDefinitions(db, requester).SaveAsync(null, original);
        var task = await db.ExecutionQueueItems.SingleAsync(); await ApplyDefinitionAsync(db, requester, task);
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Completed; await db.SaveChangesAsync();
        var app = (await Management(db, requester).GetAsync(created.Application.PublicId))!;
        var child = await db.TechnicalRoles.SingleAsync(x => x.Code == "HIJO");
        var model = (await Models(db).GetTechnicalRoleAsync(child.PublicId))!;
        var definition = PutTechnicalRoleRequest.From(model).ToSaveRequest() with { DefaultTargetScope = "RoleAndContents" };
        var request = new SaveBusinessApplicationDefinitionRequest(PutBusinessApplicationRequest.From(app).ToSaveRequest(),
            Convert.ToBase64String(app.RowVersion), [], [new(child.PublicId, child.PublicId, "Save", definition, model.RowVersion)], "Incluir contenidos");
        await GovernedDefinitions(db, requester).SaveAsync(app.PublicId, request);
        var next = await db.ExecutionQueueItems.OrderBy(x => x.Id).LastAsync(); await ApplyDefinitionAsync(db, requester, next);
        var result = await Management(db, requester).ApplyDefinitionModelAsync(next.Id);
        var permission = await db.TechnicalPermissions.SingleAsync();
        Assert.Equal(new[] { permission.Id }, result.ReconciliationScope.GrantTechnicalPermissionIds);
        Assert.Empty(result.ReconciliationScope.RemovedTechnicalPermissionIds!);
        Assert.Empty(result.ReconciliationScope.GrantTechnicalRoleIds!);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Management(db, requester).ValidateModelResultAsync(next.Id,
            result with { PersonIds = [999] }));
        await Management(db, requester).ValidateModelResultAsync(next.Id, result);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InactiveCreationClearsItsReservationEvenWhenBusinessFieldsMatchTheReservation()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var created = await Management(db, requester).CreateAsync(
            new("APP", "APP", "", "Medium", null, null, "Inactive", "Quarterly", [], []));
        Assert.True(created.CreationPending); Assert.Equal("Inactive", created.Status);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(BusinessApplication));
        await ApplyAsync(fixture, task.Id);
        var saved = await db.BusinessApplications.AsNoTracking().SingleAsync(x => x.PublicId == created.PublicId);
        Assert.False(saved.CreationPending); Assert.Equal("Inactive", saved.Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReferencedLogicalRoleCannotChangeItsContentsAfterTheDefinitionWasApproved()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync(); var connector = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var created = await GovernedDefinitions(db, requester).SaveAsync(null, Request(connector));
        var first = await db.ExecutionQueueItems.SingleAsync(); await ApplyDefinitionAsync(db, requester, first);
        db.ChangeTracker.Clear(); first = await db.ExecutionQueueItems.SingleAsync(); first.Status = ExecutionQueueStatuses.Completed;
        var logical = new TechnicalRole { Code = "CONTENEDOR", Name = "Contenedor compartido", Status = "Active" };
        db.Add(logical); await db.SaveChangesAsync();
        var permission = await db.TechnicalPermissions.SingleAsync();
        db.Add(new TechnicalRolePermission { TechnicalRoleId = logical.Id, TechnicalPermissionId = permission.Id }); await db.SaveChangesAsync();
        var app = (await Management(db, requester).GetAsync(created.Application.PublicId))!;
        var root = await db.TechnicalRoles.SingleAsync(x => x.Code == "RAIZ");
        var model = (await Models(db).GetTechnicalRoleAsync(root.PublicId))!;
        var definition = PutTechnicalRoleRequest.From(model).ToSaveRequest() with {
            DefaultTargetScope = "RoleAndContents", RoleRelations = [new(logical.PublicId)] };
        await GovernedDefinitions(db, requester).SaveAsync(app.PublicId, new(PutBusinessApplicationRequest.From(app).ToSaveRequest(),
            Convert.ToBase64String(app.RowVersion), [], [new(root.PublicId, root.PublicId, "Save", definition, model.RowVersion)], "Cambiar composición"));
        // Este contenedor no pertenece al agregado de Aplicación: requiere su propia evidencia congelada.
        logical = await db.TechnicalRoles.SingleAsync(x => x.Id == logical.Id); logical.Description = "Referencia modificada"; await db.SaveChangesAsync();
        var next = await db.ExecutionQueueItems.OrderBy(x => x.Id).LastAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => ApplyDefinitionAsync(db, requester, next));
        db.ChangeTracker.Clear();
        Assert.Equal("RoleOnly", (await db.TechnicalRoles.SingleAsync(x => x.Id == root.Id)).DefaultTargetScope);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == next.Id)).AppliedAt);
    }

    private static PutBusinessApplicationRequest ChangedApplication(BusinessApplication current, string property, JsonNode value, string? reason = null)
    {
        var node = JsonSerializer.SerializeToNode(PutBusinessApplicationRequest.From(current), Json)!.AsObject();
        node[property] = value;
        if (reason is not null) node["operationReason"] = reason;
        return node.Deserialize<PutBusinessApplicationRequest>(Json)!;
    }

    private sealed class FailFinalApplicationCheckpoint : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<AccessChangeEntitySnapshot>().Any(x => x.Entity.AppliedAt.HasValue))
                throw new InvalidOperationException("Falla controlada al confirmar la definición completa.");
            return ValueTask.FromResult(result);
        }
    }
}
