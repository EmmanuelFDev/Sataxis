using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task IntegralCreationReviewsOneReceiverAcrossInitialSources(bool future)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var (pair, _, laborRole) = await CatalogAsync(db);
        var tribe = new AgileTribe { Code = "TR-CUENTA", Name = "Tribu", Status = "Activo" };
        var agileRole = new AgileRole { Code = "AR-CUENTA", Name = "Rol Agile", Status = "Activo" };
        var permission = await AddAgileLogicalAccountDestinationAsync(db);
        db.AddRange(tribe, agileRole);
        await db.SaveChangesAsync();
        var configuration = new AgileStructureRoleConfiguration { StructureType = "Tribe", TribeId = tribe.Id,
            AgileRoleId = agileRole.Id, Status = "Activo" };
        db.Add(configuration);
        db.Add(new PositionLaborRole { PositionId = pair.PositionId, LaborRoleId = laborRole.Id });
        db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRole.Id, TechnicalPermissionId = permission.Id });
        db.Add(new ActionGovernancePolicy { Code = "PREPARAR-ALTA", Name = "Crear Cuenta del alta",
            EntityType = nameof(Account), OperationType = ExecutionOperationTypes.Create, ExecutionMode = ActionExecutionModes.Immediate,
            Status = "Active" });
        await db.SaveChangesAsync();
        db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permission.Id });
        await PoliciesAsync(db, approver);
        await db.SaveChangesAsync();

        var from = future ? DateTimeOffset.UtcNow.AddSeconds(45) : DateTimeOffset.UtcNow.AddMinutes(-2);
        var request = new CreateIntegralPersonRequest(Input("INTEGRAL-CUENTA"), [new(pair.PublicId, true, from, null)],
            future ? [] : [laborRole.PublicId],
            [new("Tribe", tribe.PublicId, agileRole.PublicId, "Permanente", from, null, null)], "Alta con Cuenta requerida");
        var service = Creation(db, requester);
        var preview = await service.PreviewLogicalAccountsAsync(request);
        var row = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<LogicalAccountRequirementPreviewDto>>(preview.Value));
        Assert.Empty(await db.Persons.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        var decision = new LogicalAccountRequirementDecision(row.ApplicationId, row.ConnectorId, false, row.PreviewVersion,
            LogicalAccountDecisionMode.Manual, ManualAccount: new("integral-cuenta", null, null, false, false, "Cuenta requerida"));
        var stale = await service.CreateAsync(request with { LogicalAccountDecisions = [decision with { PreviewVersion = "anterior" }] });
        Assert.Equal(UseCaseHttpStatus.Conflict, stale.Status);
        var created = await service.CreateAsync(request with { LogicalAccountDecisions = [decision] });
        var receipt = Assert.IsType<GovernedUpdateReceipt>(created.Value);
        var root = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(receipt.ReconciliationTaskId, root.PublicId);
        Assert.Empty(await db.Accounts.ToArrayAsync());
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(root.PublicId, new("Apruebo Identidad", flow.PublicId))).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, requester).ApplyNowAsync(new([root.PublicId]))).Status);
        await RunHandlerAsync(db, root.Id, requester);
        db.ChangeTracker.Clear();
        root = await db.ExecutionQueueItems.SingleAsync(item => item.Id == root.Id);
        root.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        var person = await db.Persons.SingleAsync();
        var origins = await db.ExecutionQueueItems.Where(item => item.RequestSource == PersonDefinitionContinuation.Source).OrderBy(item => item.Id).ToArrayAsync();
        Assert.Equal(future ? 2 : 3, origins.Length);
        Assert.Single(origins.Select(item => PersonIntegralAccountRoutes.ReadGroupId(item)).Distinct());
        var actor = new Actor(requester);
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), modelTasks: Tasks(db, requester), requester: actor);
        if (!future)
        {
            var first = origins[0];
            first.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var scope = PolicyAccessReconciliationCheckpoint.Read(first.ResultJson)!.PersonScopes[person.Id];
            var pending = await model.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Evaluar el alta integral",
                internalOriginExecutionQueueItemId: first.Id, reconciliationScope: scope);
            Assert.True(pending.Outcome == "PendingAccountResolution", pending.Message);
            first.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }

        var job = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement);
        job.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var outcome = await model.ResolveLogicalAccountRequirementByInternalIdAsync(job.Id);
        Assert.True(outcome.Outcome == (future ? "Prepared" : "Resolved"), outcome.Message);
        var account = await db.Accounts.SingleAsync(item => item.Username == "integral-cuenta");
        var recipient = await db.ApplicationConnectorAccountRecipients.SingleAsync();
        if (future)
        {
            Assert.True(DateTimeOffset.UtcNow < from);
            Assert.False(await db.AccessRemediationTasks.AnyAsync(task => task.TechnicalPermissionId.HasValue || task.TechnicalRoleId.HasValue));
            var wait = from - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait + TimeSpan.FromMilliseconds(50));
        }

        var scopes = new PolicyAccessReconciliationExecutionScopeService(db);
        foreach (var origin in origins)
        {
            var authorized = (await scopes.ReadOriginScopeAsync(origin.Id, person.Id, default))!;
            Assert.True(authorized.AllowsPhysicalOperation(account.Id, null, permission.Id, "Grant", recipient.Id));
            Assert.False(authorized.AllowsPhysicalOperation(account.Id, null, permission.Id, "Grant", recipient.Id + 1));
        }
        if (future)
        {
            var cancelled = origins.Single(item => item.EntityType == job.EntityType && item.EntityId == job.EntityId);
            cancelled.Status = ExecutionQueueStatuses.Cancelled;
            await db.SaveChangesAsync();
            var own = (await scopes.ReadOriginScopeAsync(cancelled.Id, person.Id, default))!;
            Assert.False(own.AllowsPhysicalOperation(account.Id, null, permission.Id, "Grant", recipient.Id));
            var other = (await scopes.ReadOriginScopeAsync(origins.Single(item => item.Id != cancelled.Id).Id, person.Id, default))!;
            Assert.True(other.AllowsPhysicalOperation(account.Id, null, permission.Id, "Grant", recipient.Id));
        }
        Assert.Single(await db.Accounts.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IntegralCreationIncludesInitialAssignmentsAndAppliesTheWholeDefinitionOnce()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var (pair, _, role) = await CatalogAsync(db);
        var tribe = new AgileTribe { Code = "TR", Name = "Tribu", Status = "Activo" };
        var agileRole = new AgileRole { Code = "AR", Name = "Rol Agile", Status = "Activo" };
        db.AddRange(tribe, agileRole); await db.SaveChangesAsync();
        db.Add(new AgileStructureRoleConfiguration { StructureType = "Tribe", TribeId = tribe.Id, AgileRoleId = agileRole.Id, Status = "Activo" });
        await PoliciesAsync(db, approver);
        var from = DateTimeOffset.UtcNow.AddMinutes(-5);
        var request = new CreateIntegralPersonRequest(Input("INTEGRAL"), [new(pair.PublicId, true, from, null)], [role.PublicId],
            [new("Tribe", tribe.PublicId, agileRole.PublicId, "Permanente", from, null, "Inicial")], "Alta integral de Identidad.");
        var missingReason = await Creation(db, requester).CreateAsync(request with
        {
            OperationReason = null,
            Person = request.Person with { OperationReason = null }
        });
        Assert.Equal(UseCaseHttpStatus.BadRequest, missingReason.Status);
        Assert.Empty(await db.Persons.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        var response = await Creation(db, requester).CreateAsync(request);
        Assert.Equal(UseCaseHttpStatus.Created, response.Status); Assert.IsType<GovernedUpdateReceipt>(response.Value);
        Assert.Empty(await db.Persons.ToArrayAsync());
        var reserved = await db.Persons.IgnoreQueryFilters().SingleAsync(); Assert.True(reserved.CreationPending);
        Assert.Empty(await db.PersonOrganizationalAssignments.ToArrayAsync()); Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        Assert.Empty(await db.PersonAgileRoleAssignments.ToArrayAsync()); Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync(); var flows = await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync();
        using (var payload = JsonDocument.Parse(task.PayloadJson))
            Assert.Equal(request.OperationReason, payload.RootElement.GetProperty("reason").GetString());
        using (var definition = JsonDocument.Parse((await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson))
        {
            Assert.False(definition.RootElement.TryGetProperty("operationReason", out _));
            Assert.False(definition.RootElement.GetProperty("person").TryGetProperty("operationReason", out _));
        }
        Assert.Single(flows); Assert.Equal(1, await db.UserNotifications.CountAsync(x => x.RecipientSysUserId == approver.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Creation(db, requester).ApplyByInternalTaskIdAsync(task.Id));
        Assert.Empty(await db.Persons.ToArrayAsync());
        var last = await Tasks(db, approver).ApproveAsync(task.PublicId, new("Alta completa", flows[0].PublicId));
        Assert.True(last.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(last.Value));
        Assert.Equal(1, await db.ApprovalWorkflowDecisions.CountAsync(x => x.SysUserId == approver.Id));
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, requester).ApplyNowAsync(new([task.PublicId]))).Status);
        await RunHandlerAsync(db, task.Id, requester);
        await RunHandlerAsync(db, task.Id, requester);
        await using var check = fixture.CreateContext();
        Assert.False((await check.Persons.SingleAsync()).CreationPending);
        Assert.Single(await check.PersonOrganizationalAssignments.ToArrayAsync());
        Assert.Single(await check.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        Assert.Equal("Activo", (await check.PersonAgileRoleAssignments.SingleAsync()).Status);
        var children = await check.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == task.Id).ToArrayAsync();
        Assert.Equal(3, children.Length);
        Assert.Equal(1, await check.ApprovalWorkflows.CountAsync());
        Assert.NotNull((await check.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task SimpleCreationIsEitherExplicitlyImmediateOrAnInertVersionedProposal(bool immediate)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        if (immediate) await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(Person));
        var response = await Creation(db).CreateAsync(new(Input("SIMPLE"), [], [], [], "Alta simple de Identidad."));
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        if (immediate) { Assert.Single(await db.Persons.ToArrayAsync()); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync()); return; }
        var receipt = Assert.IsType<GovernedUpdateReceipt>(response.Value);
        Assert.Empty(await db.Persons.ToArrayAsync());
        var pending = await db.Persons.IgnoreQueryFilters().SingleAsync(); Assert.True(pending.CreationPending);
        Assert.Empty((await new EnterpriseLookupService(db).SearchByPublicIdsAsync("persons", null, 1, 50)).Items);
        Assert.Null(await new EffectiveAccessCalculationService(db).CalculateAsync(pending.Id, DateTimeOffset.UtcNow));
        var unavailable = await new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, Tasks(db))
            .DeletePersonAsync(pending.PublicId);
        Assert.Equal(UseCaseHttpStatus.NotFound, unavailable.Status);
        db.Add(new SysUser { Username = "no-vincular", PersonId = pending.Id });
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync()); db.ChangeTracker.Clear();
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.ReconciliationTaskId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await RunHandlerAsync(db, task.Id);
        Assert.Single(await db.Persons.ToArrayAsync()); Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InvalidIntegralDefinitionRollsBackTheReservationAndEveryInitialRelation()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (pair, _, _) = await CatalogAsync(db);
        var result = await Creation(db).CreateAsync(new(Input("INVALID"),
            [new(pair.PublicId, true, DateTimeOffset.UtcNow.AddDays(-1), null)], [Guid.NewGuid()], [], "Alta integral de prueba."));
        Assert.Equal(UseCaseHttpStatus.NotFound, result.Status);
        Assert.Empty(await db.Persons.IgnoreQueryFilters().ToArrayAsync()); Assert.Empty(await db.PersonOrganizationalAssignments.ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await db.AuditLogs.Where(x => x.TargetEntityType == nameof(Person)).ToArrayAsync());
    }

    private static SavePersonRequest Input(string number) => new(number, "Nueva", "Persona", "persona@example.invalid", null,
        "Employee", "Active", null, null, null, null, null, OperationReason: "Alta de Identidad solicitada por prueba.");
    private static Person Existing(string number) => new() { EmployeeNumber = number, FirstName = "Existente", LastName = "Persona" };
    private static AccessChangeTaskApplicationService Tasks(SataxisDbContext db, SysUser? actor = null)
        => new(db, actor is null ? PartialUpdateSqlFixture.CurrentUser() : new Actor(actor), audit: PartialUpdateSqlFixture.Audit(db));
    private static PersonOrganizationalAssignmentLifecycleService Assignments(SataxisDbContext db, SysUser? actor = null)
        => new(db, PartialUpdateSqlFixture.Audit(db), Tasks(db, actor));
    private static AccessImpactService Impact(SataxisDbContext db, SysUser? actor = null)
        => new(db, PartialUpdateSqlFixture.Audit(db), null!, null!, modelTasks: Tasks(db, actor));
    private static PersonIntegralCreationService Creation(SataxisDbContext db, SysUser? actor = null, IAuditWriter? audit = null)
        => new(db, new CrudService<Person>(db, audit ?? PartialUpdateSqlFixture.Audit(db)), new PersonPublicBoundaryService(db),
            new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, Tasks(db, actor)), Assignments(db, actor),
            Impact(db, actor), new AgileEnterpriseService(db, Tasks(db, actor)), Tasks(db, actor), audit ?? PartialUpdateSqlFixture.Audit(db));

    private static async Task<(OrganizationUnitPosition First, OrganizationUnitPosition Second, LaborRole Role)> CatalogAsync(SataxisDbContext db)
    {
        var type = new OrganizationUnitType { Code = "T", Name = "Tipo" };
        var first = new Position { Code = "P1", Name = "Primera" }; var second = new Position { Code = "P2", Name = "Segunda" };
        var role = new LaborRole { Code = "R", Name = "Rol" }; db.AddRange(type, first, second, role); await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "U", Name = "Unidad", OrganizationUnitTypeId = type.Id }; db.Add(unit); await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = first.Id };
        var other = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = second.Id };
        db.AddRange(pair, other); await db.SaveChangesAsync(); return (pair, other, role);
    }

    private static async Task<(SysUser Requester, SysUser Approver)> ActorsAsync(SataxisDbContext db)
    {
        var requester = new SysUser { Username = "solicitante", Email = "solicitante@example.invalid" };
        var approver = new SysUser { Username = "aprobador", Email = "aprobador@example.invalid" };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador" };
        db.AddRange(requester, approver, role); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync(); return (requester, approver);
    }
    private static async Task PoliciesAsync(SataxisDbContext db, SysUser approver)
    {
        foreach (var (entity, operation) in new[] { (nameof(Person), ExecutionOperationTypes.Create),
            (nameof(Person), ExecutionOperationTypes.AssignOrganizationalPosition),
            (nameof(Person), ExecutionOperationTypes.AddAdditionalLaborRole),
            (nameof(Person), ExecutionOperationTypes.AssignAgileRoleInTribe) })
            db.Add(new ActionGovernancePolicy { Code = entity + operation, Name = entity, EntityType = entity, OperationType = operation,
                ExecutionMode = "Governed", Status = "Active", RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
    }
    private static async Task RunHandlerAsync(SataxisDbContext db, long id, SysUser? actor = null)
    {
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == id); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var item = await new ExecutionQueueService(db).GetByInternalIdAsync(id);
        var handler = new AccessImpactQueueJobHandler(Impact(db, actor), null!, null!, null!, null!, Assignments(db, actor), null!, personCreation: Creation(db, actor));
        await handler.HandleAsync(new ExecutionQueueJobContext(item!, QueuePayload.Parse(item!.PayloadJson), new QuietRuntime()), default);
    }
    private sealed class QuietRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken,
            string? checkpointToken = null) => Task.CompletedTask;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de definiciones de Persona"; public string CorrelationId => "persona-definicion";
        public string RequestPath => "/api/persons"; public string HttpMethod => "POST";
    }
}
