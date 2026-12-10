using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class OrganizationUnitModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task NullPositionsClearsThroughWorkerWithoutApproval() => VerifyNullPositionsAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task NullPositionsClearsThroughApprovedPatch() => VerifyNullPositionsAsync(true);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NullPositionsDoesNotBypassRelationVersions()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var model = Service(db, data);
        var current = (await model.GetUpdateAsync(data.Unit.PublicId))!;
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var payload = JsonSerializer.SerializeToElement(new { rowVersion = Convert.ToBase64String(current.RowVersion),
            operationReason = "Retiro solicitado", changes = new { positions = (object?)null, positionVersions = Array.Empty<object>() } });
        var patch = PartialUpdateContract<PutOrganizationUnitRequest>.Read(payload, json);
        var update = PartialUpdateContract<PutOrganizationUnitRequest>.Apply(current, patch, json);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => model.UpdateAsync("unit", data.Unit.PublicId, update.ToCommand()));
        Assert.Single(await db.OrganizationUnitPositions.AsNoTracking().ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    private static async Task VerifyNullPositionsAsync(bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: governed);
        var model = Service(db, data);
        var current = (await model.GetUpdateAsync(data.Unit.PublicId))!;
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var payload = JsonSerializer.SerializeToElement(new {
            rowVersion = Convert.ToBase64String(current.RowVersion), operationReason = "Retiro solicitado",
            changes = new { positions = (object?)null, positionVersions = new[] {
                new { id = data.Pair.PublicId, rowVersion = Convert.ToBase64String(data.Pair.RowVersion) }
            } }
        });
        var patch = PartialUpdateContract<PutOrganizationUnitRequest>.Read(payload, json);
        var update = PartialUpdateContract<PutOrganizationUnitRequest>.Apply(current, patch, json);
        var result = Assert.IsType<OrganizationUnitSaveResponse>((await model.UpdateAsync("unit", data.Unit.PublicId, update.ToCommand())).Value);
        Assert.False(result.Saved);
        Assert.Single(await db.OrganizationUnitPositions.AsNoTracking().ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync();
        if (governed) await ApproveAllAsync(db, data, task);
        else Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        await RunningAsync(db, task);
        await model.ApplyModelByInternalTaskIdAsync(task.Id);
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.OrganizationUnitPositions.ToArrayAsync());
        Assert.Empty(await verify.OrganizationUnitPositionLaborRoles.ToArrayAsync());
        Assert.Equal(data.Company.Id, (await verify.OrganizationUnits.SingleAsync(x => x.Id == data.Unit.Id)).CompanyId);
        var appliedAudit = await verify.AuditLogs.AsNoTracking()
            .Where(x => x.Action == "Update" && x.TargetEntityType == nameof(OrganizationUnit))
            .OrderByDescending(x => x.Id).FirstAsync();
        Assert.Equal("Retiro solicitado", appliedAudit.Justification);
        var reasonContext = OperationReasonContextStorage.Read(appliedAudit.OperationReasonContextJson);
        Assert.NotNull(reasonContext);
        Assert.Equal("HumanReused", reasonContext.Origin);
        Assert.Equal(data.Requester.PublicId, reasonContext.AuthorUserId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnitRejectsMissingReasonBeforeCreatingAnyProposal()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() =>
            Service(db, data).UpdateAsync("unit", data.Unit.PublicId, Request(data, "name") with { OperationReason = null }));
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal("Original", (await verify.OrganizationUnits.SingleAsync(x => x.Id == data.Unit.Id)).Name);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UnitCodeRequiresApproval() => VerifyFieldAsync("code");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UnitNameRequiresApproval() => VerifyFieldAsync("name");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UnitDescriptionRequiresApproval() => VerifyFieldAsync("description");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UnitTypeRequiresApproval() => VerifyFieldAsync("type");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UnitCompanyRequiresApproval() => VerifyFieldAsync("company");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UnitResponsibleRequiresApproval() => VerifyFieldAsync("responsible");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UnitMoveRequiresItsOwnApproval() => VerifyFieldAsync("move");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UnitActivationRequiresApproval() => VerifyFieldAsync("activate");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task UnitDeactivationRequiresApproval() => VerifyFieldAsync("deactivate");

    private static async Task VerifyFieldAsync(string field)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        if (field == "activate") { data.Unit.Status = "Inactive"; await db.SaveChangesAsync(); }
        var version = data.Unit.RowVersion.ToArray(); var command = Request(data, field); var model = Service(db, data);
        var response = Assert.IsType<OrganizationUnitSaveResponse>((await model.UpdateAsync("unit", data.Unit.PublicId, command)).Value);
        Assert.False(response.Saved); Assert.NotNull(response.GovernedTask);
        Assert.Equal(version, (await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == data.Unit.Id)).RowVersion);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var expected = field == "move" ? ExecutionOperationTypes.Move : field == "activate" ? ExecutionOperationTypes.Activate
            : field == "deactivate" ? ExecutionOperationTypes.Deactivate : ExecutionOperationTypes.UpdateAttributes;
        Assert.Equal(expected, task.OperationType); await RunningAsync(db, task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyModelByInternalTaskIdAsync(task.Id));
        await ApproveAllAsync(db, data, task); await RunningAsync(db, task);
        var queued = (await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id))!;
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, executionQueue: new ExecutionQueueService(db),
            organizationUnits: model, sodActivationGuard: new SoDActivationGuard(db));
        await handler.HandleAsync(new(queued, QueuePayload.Parse(queued.PayloadJson), new Runtime()), CancellationToken.None);
        await using var verify = fixture.CreateContext(); var saved = await verify.OrganizationUnits.SingleAsync(x => x.Id == data.Unit.Id);
        Assert.Equal(command.Code, saved.Code); Assert.Equal(command.Name, saved.Name); Assert.Equal(command.Description, saved.Description);
        Assert.Equal(command.Status, saved.Status); Assert.Equal(field == "type" ? data.OtherType.Id : data.Type.Id, saved.OrganizationUnitTypeId);
        Assert.Equal(field == "move" ? data.Parent.Id : null, saved.ParentOrganizationUnitId);
        Assert.Equal(field == "responsible" ? data.Person.Id : null, saved.ResponsiblePersonId);
        Assert.Equal(field == "company" ? data.OtherCompany.Id : data.Company.Id, saved.CompanyId);
        Assert.Empty(await verify.PersonOrganizationalAssignments.ToArrayAsync());
        var appliedVersion = saved.RowVersion.ToArray(); await model.ApplyModelByInternalTaskIdAsync(task.Id);
        Assert.Equal(appliedVersion, (await verify.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == data.Unit.Id)).RowVersion);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnitAttributesAndContextualReplacementHaveIndependentFlows()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var model = Service(db, data);
        var command = Request(data, "name") with { Positions = [new(data.Position.PublicId, [data.OtherRole.PublicId])], PositionVersions = [new(data.Pair.PublicId, data.Pair.RowVersion)] };
        await model.UpdateAsync("unit", data.Unit.PublicId, command);
        var task = await db.ExecutionQueueItems.SingleAsync(); var flows = await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(3, flows.Length); Assert.Equal(3, flows.Select(x => x.OperationType).Distinct().Count());
        Assert.Equal(new[] { "OrganizationUnit/UpdateAttributes", "OrganizationUnit/AddContextualLaborRole", "OrganizationUnit/RemoveContextualLaborRole" }.Order(),
            flows.Select(x => x.OperationType).Order());
        using var payload = JsonDocument.Parse(task.PayloadJson);
        Assert.Equal("Cambio solicitado", payload.RootElement.GetProperty("reason").GetString());
        Assert.Equal(3, payload.RootElement.GetProperty("reasonRequirements").GetProperty("Intentions").GetArrayLength());
        Assert.Equal(new[] { ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.AddContextualLaborRole, ExecutionOperationTypes.RemoveContextualLaborRole },
            payload.RootElement.GetProperty("operationTypes").Deserialize<string[]>());
        var approvals = new AccessChangeTaskApplicationService(db, new Actor(data.Approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (await approvals.ApproveAsync(task.PublicId, new("Primera política", flows[0].PublicId))).Status);
        await RunningAsync(db, task); await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyModelByInternalTaskIdAsync(task.Id));
        await using (var verify = fixture.CreateContext())
        { Assert.Equal("Original", (await verify.OrganizationUnits.SingleAsync(x => x.Id == data.Unit.Id)).Name); Assert.Equal(data.Role.Id, (await verify.OrganizationUnitPositionLaborRoles.SingleAsync()).LaborRoleId); }
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await approvals.ApproveAsync(task.PublicId, new("Segunda política", flows[1].PublicId))).Status);
        await RunningAsync(db, task); await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyModelByInternalTaskIdAsync(task.Id));
        await ApproveAllAsync(db, data, task);
        await RunningAsync(db, task); await model.ApplyModelByInternalTaskIdAsync(task.Id);
        await using var final = fixture.CreateContext(); Assert.Equal("Nuevo", (await final.OrganizationUnits.SingleAsync(x => x.Id == data.Unit.Id)).Name);
        Assert.Equal(data.OtherRole.Id, (await final.OrganizationUnitPositionLaborRoles.SingleAsync()).LaborRoleId);
        Assert.Equal(3, await final.ApprovalWorkflowDecisions.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnitCreationCoversItsInitialPairsAndRolesWithoutUsableDraftPairs()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var model = Service(db, data);
        var response = Assert.IsType<OrganizationUnitSaveResponse>((await model.CreateAsync(new("ALTA", "Alta", "", "Active", data.Type.PublicId, null, null, null,
            Positions: [new(data.OtherPosition.PublicId, [data.Role.PublicId])], PositionVersions: [], OperationReason: "Alta solicitada"))).Value);
        var draft = await db.OrganizationUnits.SingleAsync(x => x.PublicId == response.Id); Assert.True(draft.CreationPending); Assert.Equal("Inactive", draft.Status);
        Assert.Single(await db.OrganizationUnitPositions.ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync(); var flows = await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync(); Assert.Single(flows);
        Assert.All(flows, x => Assert.EndsWith("/Create", x.OperationType));
        await RunningAsync(db, task); await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyModelByInternalTaskIdAsync(task.Id));
        await ApproveAllAsync(db, data, task); await RunningAsync(db, task); await model.ApplyModelByInternalTaskIdAsync(task.Id);
        await using var verify = fixture.CreateContext(); var unit = await verify.OrganizationUnits.SingleAsync(x => x.Id == draft.Id);
        Assert.False(unit.CreationPending); Assert.Equal("Active", unit.Status);
        var pair = await verify.OrganizationUnitPositions.SingleAsync(x => x.OrganizationUnitId == unit.Id);
        Assert.Equal(data.OtherPosition.Id, pair.PositionId); Assert.Equal(data.Role.Id, (await verify.OrganizationUnitPositionLaborRoles.SingleAsync(x => x.OrganizationUnitPositionId == pair.Id)).LaborRoleId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PairBulkCreationKeepsAllPairsAndRolesPendingAndAppliesTogether()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db);
        var service = new OrganizationUnitPositionLifecycleService(db, PartialUpdateSqlFixture.Audit(db), Tasks(db, data), null!);
        var requested = new[] { data.OtherPosition.PublicId, data.ThirdPosition.PublicId };
        var response = Assert.IsType<OrganizationUnitPositionCreateResponse>((await service.CreateBulkAsync(new(data.Unit.PublicId, requested, [data.OtherRole.PublicId], "Asignación solicitada"))).Value);
        Assert.False(response.Saved); Assert.Null(response.Id); Assert.Empty(response.Ids); Assert.Equal(2, response.RequestedCount);
        Assert.Single(await db.OrganizationUnitPositions.ToArrayAsync()); Assert.Single(await db.OrganizationUnitPositionLaborRoles.ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Equal(nameof(OrganizationUnit), task.EntityType);
        Assert.Equal(nameof(OrganizationUnit), JsonDocument.Parse(task.PayloadJson).RootElement.GetProperty("governanceEntityType").GetString());
        await ApproveAllAsync(db, data, task); await RunningAsync(db, task); await Service(db, data).ApplyModelByInternalTaskIdAsync(task.Id);
        await using var verify = fixture.CreateContext(); Assert.Equal(3, await verify.OrganizationUnitPositions.CountAsync()); Assert.Equal(3, await verify.OrganizationUnitPositionLaborRoles.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MixedAttributesStateCreateAndRetireNeverApplyPartially()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db); var model = Service(db, data);
        var command = Request(data, "name") with { Status = "Inactive", Positions = [new(data.OtherPosition.PublicId, [data.OtherRole.PublicId])], PositionVersions = [new(data.Pair.PublicId, data.Pair.RowVersion)] };
        await model.UpdateAsync("unit", data.Unit.PublicId, command); var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Equal(4, await db.ApprovalWorkflows.CountAsync());
        await ApproveAllAsync(db, data, task); await RunningAsync(db, task); await model.ApplyModelByInternalTaskIdAsync(task.Id);
        await using var verify = fixture.CreateContext(); var unit = await verify.OrganizationUnits.SingleAsync(x => x.Id == data.Unit.Id);
        Assert.Equal("Nuevo", unit.Name); Assert.Equal("Inactive", unit.Status); var pair = await verify.OrganizationUnitPositions.SingleAsync(); Assert.Equal(data.OtherPosition.Id, pair.PositionId);
        Assert.True((await verify.OrganizationUnitPositions.IgnoreQueryFilters().SingleAsync(x => x.Id == data.Pair.Id)).IsDeleted);
    }

    private static OrganizationTreeAdministrationService Service(SataxisDbContext db, Seeded data, IAuditWriter? audit = null)
        => new(db, Lifecycle(db, data), Tasks(db, data), audit ?? PartialUpdateSqlFixture.Audit(db));
    private static AccessChangeTaskApplicationService Tasks(SataxisDbContext db, Seeded data) => new(db, new Actor(data.Requester));
    private static FormalOrganizationLifecycleService Lifecycle(SataxisDbContext db, Seeded data)
        => new(db, PartialUpdateSqlFixture.Audit(db), new RelationshipPublicBoundaryService(db), Tasks(db, data));
    private static OrganizationTreeNodeCommand Request(Seeded data, string field) => new(field == "code" ? "NUEVO" : data.Unit.Code,
        field == "name" ? "Nuevo" : data.Unit.Name, field == "description" ? "Otra descripción" : data.Unit.Description,
        field == "activate" ? "Active" : field == "deactivate" ? "Inactive" : data.Unit.Status,
        field == "type" ? data.OtherType.PublicId : data.Type.PublicId, field == "move" ? data.Parent.PublicId : null,
        field == "company" ? data.OtherCompany.PublicId : data.Company.PublicId,
        field == "responsible" ? data.Person.PublicId : null, data.Unit.RowVersion.ToArray(), OperationReason: "Cambio solicitado");
    private static async Task<Seeded> SeedAsync(SataxisDbContext db, bool approvals = true)
    {
        var requester = new SysUser { Username = "solicita", DisplayName = "Solicitante", Email = "solicita@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprueba", DisplayName = "Aprobador", Email = "aprueba@example.invalid", IsActive = true };
        var adminRole = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador IAM", IsActive = true };
        var type = new OrganizationUnitType { Code = "TIPO", Name = "Tipo" }; var otherType = new OrganizationUnitType { Code = "OTRO", Name = "Otro Tipo" };
        var company = await db.Companies.SingleAsync(x => x.PublicId == DefaultCompanyDefinition.PublicId);
        var otherCompany = new Company { Code = "OTRA", Name = "Otra Empresa", LegalName = "Otra Empresa" };
        var person = new Person { EmployeeNumber = "P1", FirstName = "Persona", LastName = "Original" };
        var position = new Position { Code = "POS1", Name = "Primera" }; var otherPosition = new Position { Code = "POS2", Name = "Segunda" }; var thirdPosition = new Position { Code = "POS3", Name = "Tercera" };
        var role = new LaborRole { Code = "ROL1", Name = "Primero" }; var otherRole = new LaborRole { Code = "ROL2", Name = "Segundo" };
        db.AddRange(requester, approver, adminRole, type, otherType, otherCompany, person, position, otherPosition, thirdPosition, role, otherRole,
            new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "UNI", Name = "Original", Description = "Conservar", OrganizationUnitTypeId = type.Id, CompanyId = company.Id };
        var parent = new OrganizationUnit { Code = "PADRE", Name = "Padre", OrganizationUnitTypeId = type.Id, CompanyId = company.Id };
        db.AddRange(unit, parent, new SysUserRole { SysUserId = requester.Id, SysRoleId = adminRole.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = adminRole.Id }); await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id }; db.Add(pair); await db.SaveChangesAsync();
        db.Add(new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pair.Id, LaborRoleId = role.Id });
        foreach (var entity in new[] { nameof(OrganizationUnit), nameof(OrganizationUnitPosition) })
        foreach (var operation in ModelActionExecutionPolicies.Defaults.Where(x => x.EntityType == entity).Select(x => x.OperationType))
            db.Add(new ActionGovernancePolicy { Code = entity + operation, Name = "Política " + entity + " " + operation, EntityType = entity, OperationType = operation,
                ExecutionMode = ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = approvals ? 1 : 0,
                ApprovalLevels = approvals ? [new() { UserId = approver.PublicId }] : [] });
        await db.SaveChangesAsync(); return new(requester, approver, type, otherType, company, otherCompany, person, unit, parent, position, otherPosition, thirdPosition, role, otherRole, pair);
    }
    private static async Task ApproveAllAsync(SataxisDbContext db, Seeded data, ExecutionQueueItem task)
    {
        var current = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); current.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        foreach (var flow in await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.IsCurrent && x.Status == "Pending").ToArrayAsync())
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(data.Approver)).ApproveAsync(task.PublicId, new("Revisado", flow.PublicId))).Status);
    }
    private static async Task RunningAsync(SataxisDbContext db, ExecutionQueueItem task)
    { var current = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); current.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync(); }
    private sealed record Seeded(SysUser Requester, SysUser Approver, OrganizationUnitType Type, OrganizationUnitType OtherType, Company Company, Company OtherCompany,
        Person Person, OrganizationUnit Unit, OrganizationUnit Parent, Position Position, Position OtherPosition, Position ThirdPosition, LaborRole Role, LaborRole OtherRole, OrganizationUnitPosition Pair);
    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de Unidad completa"; public string CorrelationId => "unidad-completa";
        public string RequestPath => "/api/organizationtree/admin/nodes"; public string HttpMethod => "PUT";
    }
    private sealed class Runtime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken, string? checkpointToken = null) => Task.CompletedTask;
    }
}
