using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationDefinitionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LocalApplicationCodeIsReservedAcrossOwnersUntilTheProposalIsDecided()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var actor = new LocalModelChangeTestActor(requester);
        var first = new BusinessApplication { Code = "APP-A", Name = "Primera" };
        var second = new BusinessApplication { Code = "APP-B", Name = "Segunda" };
        db.AddRange(first, second, ApplicationPolicy(nameof(BusinessApplication), ExecutionOperationTypes.UpdateAttributes, approver));
        await db.SaveChangesAsync();

        async Task<BusinessApplication?> ChangeAsync(BusinessApplication app, string code)
        {
            await using var writer = fixture.CreateContext();
            var audit = PartialUpdateSqlFixture.Audit(writer);
            var service = new BusinessApplicationManagementService(writer, audit,
                new AccessChangeTaskApplicationService(writer, actor.ForSubmission(), audit: audit));
            return await service.UpdateAsync(app.PublicId, new PutBusinessApplicationRequest
            {
                Code = code, Name = app.Name, Description = app.Description, Status = app.Status, Criticality = app.Criticality,
                CertificationFrequency = app.CertificationFrequency, RowVersion = app.RowVersion, OperationReason = "Cambiar código"
            });
        }

        var reserved = await ChangeAsync(first, "NUEVO");
        Assert.NotNull(reserved!.ModelChangeTaskId);
        await Assert.ThrowsAsync<SATAxis.Application.Common.ResourceVersionConflictException>(() => ChangeAsync(second, "nuevo"));
        var independent = await ChangeAsync(second, "OTRO");
        Assert.NotNull(independent!.ModelChangeTaskId);
        Assert.Equal(2, await db.ModelChangeRequests.CountAsync(x => x.Status == ModelChangeRequestStatuses.PendingApproval));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(new[] { "APP-A", "APP-B" }, await db.BusinessApplications.AsNoTracking().OrderBy(x => x.Code).Select(x => x.Code).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AggregatePermissionDeletionKeepsTheApplicationAndCompletesItsWorkerJob()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext();
        var created = await Definitions(db).SaveAsync(null, Request(connector) with { Roles = [] });
        foreach (var id in await db.ExecutionQueueItems.Select(x => x.Id).ToArrayAsync()) await ApplyAsync(fixture, id);
        db.ChangeTracker.Clear();
        var app = await db.BusinessApplications.AsNoTracking().SingleAsync();
        var children = await Models(db).GetBusinessApplicationModelAsync(created.Application.PublicId);
        var permission = Assert.Single(children!.TechnicalPermissions);
        var result = await Definitions(db).SaveAsync(app.PublicId,
            new(PutBusinessApplicationRequest.From(app).ToSaveRequest(), Convert.ToBase64String(app.RowVersion),
                [new(permission.Id, permission.Id, "Delete", null, permission.RowVersion)], [], "Retirar el Permiso del catálogo de prueba"));
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == result.Application.ModelChangeTaskId);
        Assert.Equal(ExecutionOperationTypes.Delete, task.OperationType);
        Assert.False(result.Application.DeletionPending);
        await ApplyAsync(fixture, task.Id);
        Assert.False((await db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.True((await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.Equal(ExecutionQueueStatuses.Completed, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == task.Id)).Status);
        Assert.NotNull((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LocalLegacyRoleRenamePreservesDestinationWithAnApplicationReadReservation()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var connector = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext();
        var created = await Definitions(db).SaveAsync(null, Request(connector));
        foreach (var id in await db.ExecutionQueueItems.Select(x => x.Id).ToArrayAsync()) await ApplyAsync(fixture, id);
        db.ChangeTracker.Clear();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var app = await db.BusinessApplications.AsNoTracking().SingleAsync();
        var legacyRole = await db.TechnicalRoles.SingleAsync(x => x.Code == "HIJO");
        legacyRole.AccessMechanismId = null;
        (await db.Connectors.SingleAsync()).Status = "Inactive";
        var person = new Person { EmployeeNumber = "RESERVA-ROL", FirstName = "Ana", LastName = "Prueba" };
        db.Persons.Add(person);
        await db.SaveChangesAsync();
        var source = new ExecutionQueueItem
        {
            EntityType = nameof(Person), EntityId = person.Id, OperationType = ExecutionOperationTypes.Create,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Completed,
            PayloadJson = JsonSerializer.Serialize(new
            {
                operationVariant = "AccountCreationPlan",
                afterJson = JsonSerializer.Serialize(new { PersonInternalId = person.Id }),
                modelAdmission = new ModelChangeAdmissionEvidence(1,
                    [new(nameof(Person), person.Id, true), new(nameof(BusinessApplication), app.Id, false)])
            })
        };
        db.Add(source);
        await db.SaveChangesAsync();
        db.Add(new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = source.Id, JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(Person), EntityId = person.Id, Status = ExecutionQueueStatuses.Failed
        });
        await db.SaveChangesAsync();
        var queueCount = await db.ExecutionQueueItems.CountAsync();

        var role = (await Models(db).GetTechnicalRoleAsync(legacyRole.PublicId))!;
        var definition = PutTechnicalRoleRequest.From(role).ToSaveRequest() with { Name = "Nombre de Rol actualizado" };
        var command = new SaveBusinessApplicationDefinitionRequest(PutBusinessApplicationRequest.From(app).ToSaveRequest(),
            Convert.ToBase64String(app.RowVersion), [], [new(role.Id, role.Id, "Save", definition, role.RowVersion)], "Renombrar Rol");
        var result = await LocalDefinitions(db, actor).SaveAsync(created.Application.PublicId, command);
        Assert.Equal(ModelChangeRequestStatuses.Applied, result.GovernedTask?.ApplicationStatus);
        var after = (await Models(db).GetTechnicalRoleAsync(role.Id))!;
        Assert.Equal(definition.Name, after.Name);
        Assert.Null(after.AccessMechanismId);
        Assert.Equal(role.TechnicalAccessResourceId, after.TechnicalAccessResourceId);
        Assert.Equal(Assert.Single(role.TechnicalPermissions).Id, Assert.Single(after.TechnicalPermissions).Id);
        Assert.Equal(app.RowVersion, (await db.BusinessApplications.AsNoTracking().SingleAsync()).RowVersion);
        Assert.Equal(queueCount, await db.ExecutionQueueItems.CountAsync());

        // Un destino distinto no obtiene el tratamiento descriptivo ni libera la reserva de la Aplicación.
        await Assert.ThrowsAsync<InvalidOperationException>(() => LocalDefinitions(db, actor).SaveAsync(app.PublicId,
            command with { Roles = [new(role.Id, role.Id, "Save", definition with { Code = "OTRO-CODIGO" }, after.RowVersion)] }));
        await Assert.ThrowsAsync<SATAxis.Application.Common.ResourceVersionConflictException>(() =>
            LocalDefinitions(db, actor).SaveAsync(app.PublicId, command with
            {
                Roles = [], Application = command.Application with { Name = "Cambiar Aplicación reservada" }
            }));
    }

    private static BusinessApplicationDefinitionService LocalDefinitions(SataxisDbContext db, LocalModelChangeTestActor actor)
    {
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit);
        var population = new AccessImpactPopulationQuery(db);
        return new(db, new BusinessApplicationManagementService(db, audit, tasks, population),
            new TechnicalAccessModelService(db, new TechnicalAccessCatalogService(db), audit, tasks, population),
            new TechnicalCatalogLifecycleService(db, audit, tasks, population));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LocalDefinitionIncludesTechnicalProfileVotesAndPreservesComposition()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var connectorId = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext();
        var created = await Definitions(db).SaveAsync(null, Request(connectorId));
        var historical = await db.ExecutionQueueItems.Select(x => x.Id).ToArrayAsync();
        foreach (var taskId in historical) await ApplyAsync(fixture, taskId);
        db.ChangeTracker.Clear();
        var (requester, approver) = await ActorsAsync(db);
        var owner = new Person { EmployeeNumber = "RESP-AGREGADO", FirstName = "Ana", LastName = "Responsable" };
        db.Add(owner);
        await db.SaveChangesAsync();
        approver.PersonId = owner.Id;
        (await db.Connectors.SingleAsync(x => x.PublicId == connectorId)).TechnicalOwnerPersonId = owner.Id;
        var rolePolicy = ApplicationPolicy(nameof(TechnicalRole), ExecutionOperationTypes.UpdateAttributes, approver);
        rolePolicy.Flows = [new(Guid.NewGuid(), "Responsable técnico del destino", [ExecutionOperationTypes.UpdateAttributes],
            [new() { SourceId = "Targets.ConnectorTechnical" }])];
        db.AddRange(rolePolicy,
            ApplicationPolicy(nameof(TechnicalPermission), ExecutionOperationTypes.UpdateAttributes, approver));
        await db.SaveChangesAsync();
        var app = await db.BusinessApplications.AsNoTracking().SingleAsync();
        var model = (await Models(db).GetBusinessApplicationModelAsync(created.Application.PublicId))!;
        var role = model.TechnicalRoles.Single(x => x.Code == "HIJO");
        var permission = Assert.Single(model.TechnicalPermissions);
        var roleEdit = PutTechnicalRoleRequest.From(role).ToSaveRequest() with { Name = "Rol actualizado", Resource = null };
        var permissionEdit = PutTechnicalPermissionRequest.From(permission).ToSaveRequest() with
            { Description = "Descripción actualizada", Resource = null };
        var command = new SaveBusinessApplicationDefinitionRequest(PutBusinessApplicationRequest.From(app).ToSaveRequest(),
            Convert.ToBase64String(app.RowVersion), [new(permission.Id, permission.Id, "Save", permissionEdit, permission.RowVersion)],
            [new(role.Id, role.Id, "Save", roleEdit, role.RowVersion)], "Describir mejor los dos accesos");

        var result = await LocalDefinitions(db, new LocalModelChangeTestActor(requester)).SaveAsync(app.PublicId, command);
        var task = Assert.IsType<AccessChangeTaskDto>(result.GovernedTask);
        var votes = await db.ApprovalWorkflows.Where(x => x.SourceId == task.Id).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, votes.Length);
        var decisions = new AccessChangeTaskApplicationService(db, new ApplicationActor(approver), audit: PartialUpdateSqlFixture.Audit(db));
        var contextual = Assert.Single(votes.Where(flow => flow.Resolution is not null));
        var responsibility = Assert.Single(contextual.Resolution!.Obligations);
        Assert.NotEmpty(responsibility.Responsibilities);
        await decisions.ApproveAsync(task.Id, new("Revisado", contextual.PublicId, contextual.CurrentLevel,
            responsibility.Id, contextual.ReportCycleId, Convert.ToBase64String(contextual.RowVersion)));
        Assert.Equal(role.Name, (await Models(db).GetTechnicalRoleAsync(role.Id))!.Name);
        Assert.Equal(permission.Description, (await Models(db).GetTechnicalPermissionAsync(permission.Id))!.Description);
        var last = await decisions.ApproveAsync(task.Id, new("Revisado", votes.Single(flow => flow.Id != contextual.Id).PublicId));
        Assert.Equal(ModelChangeRequestStatuses.Applied, Assert.IsType<AccessChangeTaskDto>(last.Value).ApplicationStatus);
        var effectiveRole = (await Models(db).GetTechnicalRoleAsync(role.Id))!;
        Assert.Equal("Rol actualizado", effectiveRole.Name);
        Assert.Equal(permission.Id, Assert.Single(effectiveRole.TechnicalPermissions).Id);
        Assert.Equal("Descripción actualizada", (await Models(db).GetTechnicalPermissionAsync(permission.Id))!.Description);
        Assert.Equal(historical.Order(), (await db.ExecutionQueueItems.IgnoreQueryFilters().Select(x => x.Id).ToArrayAsync()).Order());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LocalConnectorUnlinkRespectsConnectorApprovalAndWritesNoWorkerJob()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var connectorId = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var actor = new LocalModelChangeTestActor(requester).ForSubmission();
        var connector = await db.Connectors.SingleAsync(x => x.PublicId == connectorId);
        var app = new BusinessApplication { Code = "BAJA-LOCAL", Name = "Aplicación" };
        db.AddRange(app, ApplicationPolicy(nameof(BusinessApplication), ExecutionOperationTypes.UpdateConnectors, approver));
        await db.SaveChangesAsync();
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id });
        await db.SaveChangesAsync();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var lifecycle = new TechnicalCatalogLifecycleService(db, audit, new AccessChangeTaskApplicationService(db, actor, audit: audit),
            new AccessImpactPopulationQuery(db));
        var response = await lifecycle.DeleteBusinessApplicationConnectorAsync(app.PublicId, connectorId, operationReason: "Quitar un vínculo sin accesos");
        var task = Assert.IsType<AccessChangeTaskDto>(response.Value);
        Assert.Equal(ModelChangeRequestStatuses.PendingApproval, task.ApplicationStatus);
        Assert.False((await db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.Empty(await new TechnicalAccessCatalogService(db).GetScopesAsync());
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.Id);
        var decision = await new AccessChangeTaskApplicationService(db, new ApplicationActor(approver), audit: audit)
            .ApproveAsync(task.Id, new("Revisado", flow.PublicId));
        Assert.Equal(ModelChangeRequestStatuses.Applied, Assert.IsType<AccessChangeTaskDto>(decision.Value).ApplicationStatus);
        Assert.True((await db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters().SingleAsync()).IsDeleted);
        var occurrence = await db.NotificationOccurrences.AsNoTracking().SingleAsync(row =>
            row.EventKey == CatalogModelNotice.Key(task.Id));
        var removal = Assert.Single(NotificationCatalogContext.Read(occurrence.ContextJson)!.Changes);
        Assert.Equal("Conectores", removal.Field);
        Assert.Contains(connector.Name, removal.Before);
        Assert.False(removal.AfterHasValue);
        Assert.Empty(await db.ExecutionQueueItems.IgnoreQueryFilters().ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LocalDefinitionAppliesConnectorAndProfileTogetherAfterAllVotes()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var connectorId = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var actor = new LocalModelChangeTestActor(requester);
        var app = new BusinessApplication { Code = "AGREGADO-LOCAL", Name = "Original" };
        var connector = await db.Connectors.SingleAsync(x => x.PublicId == connectorId);
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] {
            new ConnectorAccessMechanismConfiguration {
                Id = MechanismId, Name = "Tabla local", Kind = "SqlEntitlementTable", Schema = "dbo", Table = "Accesos",
                AccountColumn = "Cuenta", AccessColumn = "Acceso", ApplicationColumn = "Aplicacion",
                ApplicationIdentifierType = "Int32"
            }
        } }, Json);
        db.AddRange(app, ApplicationPolicy(nameof(BusinessApplication), ExecutionOperationTypes.UpdateAttributes, approver),
            ApplicationPolicy(nameof(BusinessApplication), ExecutionOperationTypes.UpdateConnectors, approver),
            ApplicationPolicy(nameof(BusinessApplication), ExecutionOperationTypes.UpdateExternalIdentifier, approver));
        await db.SaveChangesAsync();

        var command = new SaveBusinessApplicationDefinitionRequest(PutBusinessApplicationRequest.From(app).ToSaveRequest()
            with { Name = "Revisada", ConnectorIds = [connectorId] }, Convert.ToBase64String(app.RowVersion), [], [],
            "Actualizar la Aplicación y asociar un Conector", [], [new(connectorId, "0013", null)]);
        var result = await LocalDefinitions(db, actor).SaveAsync(app.PublicId, command);
        var task = Assert.IsType<AccessChangeTaskDto>(result.GovernedTask);
        var votes = await db.ApprovalWorkflows.Where(x => x.SourceId == task.Id).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, votes.Length);
        var decisions = new AccessChangeTaskApplicationService(db, new ApplicationActor(approver), audit: PartialUpdateSqlFixture.Audit(db));
        await decisions.ApproveAsync(task.Id, new("Revisado", votes[0].PublicId));
        Assert.Equal("Original", (await db.BusinessApplications.AsNoTracking().SingleAsync()).Name);
        Assert.Empty(await db.BusinessApplicationConnectors.ToArrayAsync());
        var last = await decisions.ApproveAsync(task.Id, new("Revisado", votes[1].PublicId));
        Assert.Equal(ModelChangeRequestStatuses.Applied, Assert.IsType<AccessChangeTaskDto>(last.Value).ApplicationStatus);
        var effective = await db.BusinessApplications.AsNoTracking().SingleAsync();
        Assert.Equal("Revisada", effective.Name);
        var link = await db.BusinessApplicationConnectors.AsNoTracking().SingleAsync();
        Assert.Equal("13", link.ExternalApplicationIdentifier);
        var occurrence = await db.NotificationOccurrences.AsNoTracking().SingleAsync(row =>
            row.EventKey == CatalogModelNotice.Key(task.Id));
        var profileChanges = NotificationCatalogContext.Read(occurrence.ContextJson)!.Changes;
        Assert.Contains(profileChanges, value => value.Field == "Nombre" && value.After == "Revisada");
        Assert.Contains(profileChanges, value => value.Field == "Conectores" && value.AfterHasValue);
        var applied = await db.ModelChangeRequests.AsNoTracking().Include(x => x.Snapshot).SingleAsync();
        Assert.Equal(ModelChangeRequestStatuses.Applied, applied.Status);
        Assert.NotEqual(applied.Snapshot.BeforeJson, applied.Snapshot.AfterJson);

        var correction = new SaveBusinessApplicationDefinitionRequest(PutBusinessApplicationRequest.From(effective).ToSaveRequest(),
            Convert.ToBase64String(effective.RowVersion), [], [], "Corregir el identificador",
            ConnectorConfigurations: [new(connectorId, "027", Convert.ToBase64String(link.RowVersion))]);
        var identifier = Assert.IsType<AccessChangeTaskDto>((await LocalDefinitions(db, actor).SaveAsync(app.PublicId, correction)).GovernedTask);
        var identifierVote = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == identifier.Id);
        Assert.Equal("13", (await db.BusinessApplicationConnectors.AsNoTracking().SingleAsync()).ExternalApplicationIdentifier);
        var identifierResult = await decisions.ApproveAsync(identifier.Id, new("Revisado", identifierVote.PublicId));
        Assert.Equal(ModelChangeRequestStatuses.Applied, Assert.IsType<AccessChangeTaskDto>(identifierResult.Value).ApplicationStatus);
        Assert.Equal("27", (await db.BusinessApplicationConnectors.AsNoTracking().SingleAsync()).ExternalApplicationIdentifier);
        var identifierNotice = await db.NotificationOccurrences.AsNoTracking().SingleAsync(row =>
            row.EventKey == CatalogModelNotice.Key(identifier.Id));
        var identifierChange = Assert.Single(NotificationCatalogContext.Read(identifierNotice.ContextJson)!.Changes);
        Assert.EndsWith("Identificador externo de Aplicación", identifierChange.Field);
        Assert.Equal("13", identifierChange.Before);
        Assert.Equal("27", identifierChange.After);
        Assert.Empty(await db.ExecutionQueueItems.IgnoreQueryFilters().ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LocalDefinitionUsesWorkerWhenConnectorTemplateReadsApplicationName()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var connectorId = await SeedConnectorAsync(fixture);
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        var connector = await db.Connectors.SingleAsync(x => x.PublicId == connectorId);
        var app = new BusinessApplication { Code = "PLANTILLA-LOCAL", Name = "Original" };
        db.Add(app);
        await db.SaveChangesAsync();
        db.AddRange(new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id },
            new ConnectorOperationConfiguration { ConnectorId = connector.Id, OperationType = "Grant",
                ExecutionMode = "Automatic", CommandTemplate = "SELECT @ApplicationName" });
        await db.SaveChangesAsync();

        var command = new SaveBusinessApplicationDefinitionRequest(PutBusinessApplicationRequest.From(app).ToSaveRequest()
            with { Name = "Revisada" }, Convert.ToBase64String(app.RowVersion), [], [], "Revisar el destino");
        var result = await LocalDefinitions(db, actor).SaveAsync(app.PublicId, command);
        Assert.Equal(1, result.PendingChanges);
        Assert.Equal("Original", (await db.BusinessApplications.AsNoTracking().SingleAsync()).Name);
        Assert.Single(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
        Assert.Empty(await db.ModelChangeRequests.AsNoTracking().ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IndependentApplicationRenameAndOwnerProposalsCanBothApplyWithoutWorker()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var actor = new LocalModelChangeTestActor(requester);
        var audit = PartialUpdateSqlFixture.Audit(db);
        BusinessApplicationManagementService Applications() =>
            new(db, audit, new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit));
        var app = new BusinessApplication { Code = "APPLOCAL", Name = "Original" };
        var owner = new Person { EmployeeNumber = "APPLOCAL", FirstName = "Ana", LastName = "Responsable" };
        db.AddRange(app, owner, ApplicationPolicy(nameof(BusinessApplication), ExecutionOperationTypes.UpdateAttributes, approver));
        await db.SaveChangesAsync();

        PutBusinessApplicationRequest Edit(string name, Guid? ownerId, string reason) => new()
        {
            Code = app.Code, Name = name, Description = app.Description, Status = app.Status, Criticality = app.Criticality,
            CertificationFrequency = app.CertificationFrequency, RowVersion = app.RowVersion,
            TechnicalOwnerPersonId = ownerId, OperationReason = reason
        };
        var first = await Applications().UpdateAsync(app.PublicId, Edit("Renombrada", null, "Cambiar nombre"));
        var second = await Applications().UpdateAsync(app.PublicId, Edit(app.Name, owner.PublicId, "Cambiar responsable"));

        var approvals = new AccessChangeTaskApplicationService(db, new ApplicationActor(approver), audit: audit);
        foreach (var proposal in new[] { second, first })
        {
            var taskId = proposal!.ModelChangeTaskId!.Value;
            var flow = await db.ApprovalWorkflows.SingleAsync(row => row.SourceId == taskId);
            var vote = await approvals.ApproveAsync(taskId, new("Revisado", flow.PublicId));
            Assert.Equal(ModelChangeRequestStatuses.Applied, Assert.IsType<AccessChangeTaskDto>(vote.Value).ApplicationStatus);
        }
        var effective = await db.BusinessApplications.AsNoTracking().SingleAsync(row => row.Id == app.Id);
        Assert.Equal("Renombrada", effective.Name);
        Assert.Equal(owner.Id, effective.TechnicalOwnerPersonId);
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ApplicationOwnersAndBusinessProcessLinksApplyWithoutAWorkerJob()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var requester = await LocalModelChangeTestActor.CreateAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, requester, audit: audit);
        var applications = new BusinessApplicationManagementService(db, audit, tasks);
        var application = new BusinessApplication { Code = "LOCAL", Name = "Aplicación", Status = "Active" };
        var process = new BusinessProcess { Code = "PROCESO-LOCAL", Name = "Proceso activo", Status = "Active" };
        var person = new Person { EmployeeNumber = "LOCAL-P", FirstName = "Ana", LastName = "Responsable" };
        db.AddRange(application, process, person);
        await db.SaveChangesAsync();

        var updated = await applications.UpdateAsync(application.PublicId, new PutBusinessApplicationRequest
        {
            Code = application.Code, Name = application.Name, Description = application.Description,
            Status = application.Status, Criticality = application.Criticality,
            CertificationFrequency = application.CertificationFrequency, RowVersion = application.RowVersion,
            FunctionalOwnerPersonId = person.PublicId, BusinessProcessIds = [process.PublicId],
            OperationReason = "Actualizar responsables y procesos"
        });
        Assert.NotNull(updated);
        Assert.Equal(person.PublicId, updated.FunctionalOwnerPersonPublicId);
        Assert.Equal(process.PublicId, Assert.Single(updated.BusinessProcessPublicIds));
        var request = await db.ModelChangeRequests.AsNoTracking().Include(row => row.Snapshot).SingleAsync();
        Assert.Equal(ModelChangeRequestStatuses.Applied, request.Status);
        Assert.NotEqual(request.Snapshot.BeforeJson, request.Snapshot.AfterJson);
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
    }
}
