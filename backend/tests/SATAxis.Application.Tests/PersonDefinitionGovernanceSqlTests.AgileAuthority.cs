using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Worker;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task AgileImpactKeepsTheOriginalApprovalAndTheWorkerAppliesItsAssignmentOnce(bool disjoint)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var (person, chapter, role, _) = await AgileAuthoritySourceAsync(db, persistAssignment: false);
        await AgileAuthorityPolicyAsync(db, approver, false);
        if (disjoint)
        {
            var configuration = await db.AgileStructureRoleConfigurations.SingleAsync();
            configuration.ValidTo = DateTimeOffset.UtcNow.AddMinutes(-10);
            var permission = (await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 1)).Single();
            db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permission.Id });
            await db.SaveChangesAsync();
        }
        var item = await new AgileEnterpriseService(db, Tasks(db, requester)).CreatePersonAgileRoleAssignmentAsync(
            new(person.PublicId, "Chapter", chapter.PublicId, role.PublicId, "Permanente", DateTimeOffset.UtcNow.AddMinutes(-5), null, "Asignación aprobable"));
        var row = await db.PersonAgileRoleAssignments.SingleAsync(); var task = await db.ExecutionQueueItems.SingleAsync();
        if (disjoint)
        {
            Assert.False(item.EffectiveValidity!.Value.HasOverlap);
            Assert.Single(PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!.PersonScopes[row.PersonId].GrantTechnicalPermissionIds!);
        }
        var version = row.RowVersion.ToArray();
        var receipt = await RemovalImpact(db, requester).ApplyPersonAgileRoleAssignmentByInternalIdAsync(row.Id, new(Force: true));
        Assert.Equal(task.PublicId, receipt!.ModelChangeTask!.Id); Assert.Equal(item.ExecutionQueueItemId, task.PublicId);
        Assert.Single(await db.ApprovalWorkflows.ToArrayAsync());
        var denied = await Assert.ThrowsAsync<SataxisExecutionException>(() => RunRemovalHandlerAsync(db, task.Id, requester));
        Assert.Contains("todos sus flujos", denied.GetBaseException().Message);
        db.ChangeTracker.Clear(); row = await db.PersonAgileRoleAssignments.SingleAsync();
        Assert.Equal("Pendiente de aprobación", row.Status); Assert.Equal(version, row.RowVersion);
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo", flow.PublicId))).Status);
        await RunRemovalHandlerAsync(db, task.Id, requester); await RunRemovalHandlerAsync(db, task.Id, requester);
        db.ChangeTracker.Clear(); Assert.Equal("Activo", (await db.PersonAgileRoleAssignments.SingleAsync()).Status);
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Single(await db.ApprovalWorkflowDecisions.ToArrayAsync());
        if (disjoint) Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task AgileRemovalFromEitherEntryWaitsForApprovalAndReplaysAfterSoftDeletion(bool enterprise)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var (_, _, _, row) = await AgileAuthoritySourceAsync(db); await AgileAuthorityPolicyAsync(db, approver, true);
        if (enterprise)
            await new AgileEnterpriseService(db, Tasks(db, requester)).RemovePersonAgileRoleAssignmentAsync(row.PublicId, "Retirar", rowVersion: Convert.ToBase64String(row.RowVersion));
        else
        {
            var impact = RemovalImpact(db, requester);
            // La aprobación exige Motivo; rechazarlo no puede retirar ni registrar la asignación.
            await Assert.ThrowsAsync<InvalidOperationException>(() => impact.RemovePersonAgileRoleAssignmentByInternalIdAsync(row.Id, new()));
            await using (var unchanged = fixture.CreateContext())
            {
                Assert.False((await unchanged.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleAsync()).IsDeleted);
                Assert.Empty(await unchanged.ExecutionQueueItems.ToArrayAsync());
                Assert.Empty(await unchanged.ApprovalWorkflows.ToArrayAsync());
            }
            Assert.NotNull((await impact.RemovePersonAgileRoleAssignmentByInternalIdAsync(row.Id,
                new(Reason: "Retirar el acceso Agile de la prueba")))!.ModelChangeTask);
        }
        var task = await db.ExecutionQueueItems.SingleAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunRemovalHandlerAsync(db, task.Id, requester));
        db.ChangeTracker.Clear(); Assert.False((await db.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo", flow.PublicId))).Status);
        await RunRemovalHandlerAsync(db, task.Id, requester); await RunRemovalHandlerAsync(db, task.Id, requester);
        await using var verification = fixture.CreateContext();
        Assert.True((await verification.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.NotNull((await verification.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task GenericAgileQueueCannotSupplyItsOwnApprovalAndPreservesTheRequestedDate(bool removal)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var (_, _, _, row) = await AgileAuthoritySourceAsync(db, status: removal ? "Activo" : "Pendiente");
        await AgileAuthorityPolicyAsync(db, approver, removal); var later = DateTimeOffset.UtcNow.AddDays(2);
        var queue = new ExecutionQueueService(db, new Actor(requester), PartialUpdateSqlFixture.Audit(db));
        var input = new EnqueueExecutionRequest(removal ? ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval : ExecutionQueueTypes.PersonAgileRoleAssignmentApplication,
            PayloadJson: JsonSerializer.Serialize(new { entityId = row.Id, requiredApprovalCount = 0, approved = true, reason = "Por cola" }), AvailableAt: later);
        var receipt = await queue.EnqueueAsync(input); var repeat = await queue.EnqueueAsync(input);
        Assert.Equal(receipt.Id, repeat.Id); var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(later, task.AvailableAt); Assert.Equal(requester.Id, task.RequestedBySysUserId);
        var flow = await db.ApprovalWorkflows.SingleAsync();
        if (removal) await Assert.ThrowsAsync<InvalidOperationException>(() => RunRemovalHandlerAsync(db, task.Id, requester));
        else await Assert.ThrowsAsync<SataxisExecutionException>(() => RunRemovalHandlerAsync(db, task.Id, requester));
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo", flow.PublicId))).Status);
        db.ChangeTracker.Clear(); Assert.Equal(later, (await db.ExecutionQueueItems.SingleAsync()).AvailableAt);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileExecutionRejectsAnotherAssignmentAndAChangedBusinessVersion()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var (_, _, _, row) = await AgileAuthoritySourceAsync(db);
        await RemovalImpact(db, requester).RemovePersonAgileRoleAssignmentByInternalIdAsync(row.Id, new());
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var otherPerson = new Person { EmployeeNumber = "AGILE-OTHER", FirstName = "Otra", LastName = "Persona", EmploymentStatus = "Active" };
        db.Add(otherPerson); await db.SaveChangesAsync();
        var other = new PersonAgileRoleAssignment { PersonId = otherPerson.Id, AgileRoleId = row.AgileRoleId,
            StructureType = "Chapter", ChapterId = row.ChapterId, Status = "Activo", AssignmentMode = "Permanente" };
        db.Add(other); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => RemovalImpact(db, requester).RemovePersonAgileRoleAssignmentByInternalIdAsync(
            other.Id, new(InternalOriginExecutionQueueItemId: task.Id)));
        db.ChangeTracker.Clear(); row = await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == row.Id);
        row.EndDate = DateTimeOffset.UtcNow.AddDays(4); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<SATAxis.Application.Common.ResourceVersionConflictException>(() => RunRemovalHandlerAsync(db, task.Id, requester));
        db.ChangeTracker.Clear(); Assert.Equal(2, await db.PersonAgileRoleAssignments.CountAsync());
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileApplicationRollsBackItsBusinessChangesAndAllowsIndependentHeartbeat()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var (_, _, _, row) = await AgileAuthoritySourceAsync(db);
        await RemovalImpact(db, requester).RemovePersonAgileRoleAssignmentByInternalIdAsync(row.Id, new());
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await RemovalImpact(db, requester).RemovePersonAgileRoleAssignmentByInternalIdAsync(row.Id, new(InternalOriginExecutionQueueItemId: task.Id));
            await using var heartbeat = fixture.CreateContext(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == task.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, 71), timeout.Token));
            await transaction.RollbackAsync();
        });
        db.ChangeTracker.Clear(); Assert.False((await db.PersonAgileRoleAssignments.SingleAsync()).IsDeleted);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(71, (await db.ExecutionQueueItems.SingleAsync()).ProgressPercent);
        await RunRemovalHandlerAsync(db, task.Id, requester);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AnAlreadyEffectiveAgileAssignmentReconcilesWithoutAnotherModelProposalOrStateChange()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var (_, _, _, row) = await AgileAuthoritySourceAsync(db, status: "Temporal"); await AgileAuthorityPolicyAsync(db, approver, false);
        var result = await RemovalImpact(db, requester).ApplyPersonAgileRoleAssignmentByInternalIdAsync(row.Id, new());
        Assert.True(result!.Success); Assert.Null(result.ModelChangeTask); db.ChangeTracker.Clear();
        Assert.Equal("Temporal", (await db.PersonAgileRoleAssignments.SingleAsync()).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FutureAgileActivationRegistersItsAuthorizationAtomicallyWithoutBlockingTheWorkerHeartbeat()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var (_, _, _, row) = await AgileAuthoritySourceAsync(db, status: "Pendiente");
        row.StartDate = DateTimeOffset.UtcNow.AddDays(2); await db.SaveChangesAsync();
        await RemovalImpact(db, requester).ApplyPersonAgileRoleAssignmentByInternalIdAsync(row.Id, new());
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await RemovalImpact(db, requester).ApplyPersonAgileRoleAssignmentByInternalIdAsync(row.Id, new(InternalOriginExecutionQueueItemId: task.Id));
            var authorization = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
                .SingleAsync(x => x.RequestSource == "SATAxis.AgileValidityAuthorization");
            using var payload = JsonDocument.Parse(authorization.PayloadJson);
            Assert.Equal(task.PublicId, payload.RootElement.GetProperty("authorizingTaskPublicId").GetGuid());
            Assert.Equal(ExecutionQueueStatuses.Completed, authorization.Status);
            await using var heartbeat = fixture.CreateContext(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == task.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, 63), timeout.Token));
            await transaction.RollbackAsync();
        });
        db.ChangeTracker.Clear(); Assert.Equal("Pendiente", (await db.PersonAgileRoleAssignments.SingleAsync()).Status);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task AgileApprovalKeepsItsPhysicalScopeAcrossAuthorizedConnectorCorrections(bool removal)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var (_, _, _, row) = await AgileAuthoritySourceAsync(db, status: removal ? "Activo" : "Pendiente");
        await AgileAuthorityPolicyAsync(db, approver, removal);
        var platform = new TechnicalPlatform { Code = "AP", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "AA", Name = "Aplicación" };
        db.AddRange(platform, application); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "AC", Name = "Conexión", TechnicalPlatformId = platform.Id,
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap, ConfigurationJson = "{\"host\":\"original.example.invalid\"}" };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "AC", Name = "Conector", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "AR", TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id, ExternalReference = "Original" };
        db.AddRange(connector, resource); await db.SaveChangesAsync();
        var permission = new TechnicalPermission { Code = "AT", Name = "Permiso", BusinessApplicationId = application.Id,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
        db.Add(permission); await db.SaveChangesAsync();
        db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = (await db.AgileStructureRoleConfigurations.SingleAsync()).Id,
            TechnicalPermissionId = permission.Id }); await db.SaveChangesAsync();
        var impact = RemovalImpact(db, requester);
        var request = new AccessImpactRequest(Reason: "Revisar el alcance Agile del caso");
        var result = removal ? await impact.RemovePersonAgileRoleAssignmentByInternalIdAsync(row.Id, request)
            : await impact.ApplyPersonAgileRoleAssignmentByInternalIdAsync(row.Id, request);
        Assert.NotNull(result!.ModelChangeTask); var task = await db.ExecutionQueueItems.SingleAsync();
        var before = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!.PersonScopes[row.PersonId];
        Assert.Contains(permission.Id, before.TechnicalPermissionIds);
        connection.ConfigurationJson = "{\"host\":\"corregido.example.invalid\",\"port\":636}";
        connector.OperationalConfigurationJson = "{\"scriptCorrection\":true}"; await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Mismo alcance", flow.PublicId))).Status);
        await RunRemovalHandlerAsync(db, task.Id, requester); await RunRemovalHandlerAsync(db, task.Id, requester);
        db.ChangeTracker.Clear();
        var after = PolicyAccessReconciliationCheckpoint.Read((await db.ExecutionQueueItems.SingleAsync()).ResultJson)!.PersonScopes[row.PersonId];
        Assert.Equal(before.TechnicalPermissionIds, after.TechnicalPermissionIds);
        Assert.Equal(removal, (await db.PersonAgileRoleAssignments.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.Single(await db.ApprovalWorkflowDecisions.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileScheduledClosureAllowsProgressBeforeItsBusinessCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var (_, _, _, row) = await AgileAuthoritySourceAsync(db);
        var service = new AgileEnterpriseService(db, Tasks(db, requester));
        Assert.Equal(UseCaseHttpStatus.Created, (await service.PlanAssignmentAsync(row.PublicId, AgileAssignmentPlanOperations.Close,
            new(Convert.ToBase64String(row.RowVersion), "Finalización futura", DateTimeOffset.UtcNow.AddDays(4)))).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyAssignmentPlanAsync(row.Id, task.Id)).Status);
            await using var heartbeat = fixture.CreateContext(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == task.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, 57), timeout.Token));
            await transaction.RollbackAsync();
        });
        db.ChangeTracker.Clear(); Assert.Null((await db.PersonAgileRoleAssignments.SingleAsync()).EndDate);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileValidityEditExtendingAnEffectivePeriodDoesNotProposeAccounts()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (_, _, _, assignment) = await AgileAuthoritySourceAsync(db);
        assignment.EndDate = DateTimeOffset.UtcNow.AddHours(1);
        assignment.AssignmentMode = "Temporal";
        var config = await db.AgileStructureRoleConfigurations.SingleAsync();
        var permission = await AddAgileLogicalAccountDestinationAsync(db);
        db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = config.Id, TechnicalPermissionId = permission.Id });
        await db.SaveChangesAsync();

        var request = new AgileAssignmentPlanRequest(Convert.ToBase64String(assignment.RowVersion), null,
            Validity: new("Temporal", assignment.StartDate, assignment.EndDate.Value.AddHours(1)));
        var result = await new AgileEnterpriseService(db, Tasks(db)).PreviewAssignmentValidityAccountsAsync(assignment.PublicId, request);
        Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<LogicalAccountRequirementPreviewDto>>(result.Value));
        Assert.Empty(await db.Accounts.ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task AgileValidityEditKeepsItsAccountDecisionForTheNewStart(bool future)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var (person, _, _, assignment) = await AgileAuthoritySourceAsync(db);
        var now = DateTimeOffset.UtcNow;
        assignment.StartDate = now.AddHours(2);
        var next = future ? now.AddHours(1) : now.AddMinutes(-2);
        var configuration = await db.AgileStructureRoleConfigurations.SingleAsync();
        var permission = await AddAgileLogicalAccountDestinationAsync(db);
        db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permission.Id });
        db.AddRange(
            new ActionGovernancePolicy { Code = "EDIT-AGILE-CUENTA", Name = "Aprobar corrección Agile", EntityType = nameof(Person),
                OperationType = ExecutionOperationTypes.ExtendAgileAssignmentInChapter, ExecutionMode = ActionExecutionModes.Governed,
                Status = "Active", RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] },
            new SystemParameter { Key = LogicalAccountRecipientPolicy.ActionKey, Value = LogicalAccountRecipientPolicy.AttemptAutomatic });
        if (future)
            db.Add(new ActionGovernancePolicy { Code = "EDIT-CREAR-CUENTA", Name = "Crear Cuenta de corrección", EntityType = nameof(Account),
                OperationType = ExecutionOperationTypes.Create, ExecutionMode = ActionExecutionModes.Immediate, Status = "Active" });
        await db.SaveChangesAsync();
        var actor = new Actor(requester);
        var service = new AgileEnterpriseService(db, Tasks(db, requester), currentSysUser: actor);
        var request = new AgileAssignmentPlanRequest(Convert.ToBase64String(assignment.RowVersion), "Adelantar la vigencia",
            Validity: new("Permanente", next, null));
        var preview = await service.PreviewAssignmentValidityAccountsAsync(assignment.PublicId, request);
        var need = Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<LogicalAccountRequirementPreviewDto>>(preview.Value));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        var decision = new LogicalAccountRequirementDecision(need.ApplicationId, need.ConnectorId, false, need.PreviewVersion,
            future ? LogicalAccountDecisionMode.Manual : LogicalAccountDecisionMode.Deferred,
            ManualAccount: future ? new("cuenta-vigencia-editada", null, null, false, false, "Preparar la Cuenta") : null);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => service.PlanAssignmentAsync(assignment.PublicId,
            AgileAssignmentPlanOperations.EditValidity, request with { LogicalAccountDecisions = [decision with { PreviewVersion = "anterior" }] }));
        var response = await service.PlanAssignmentAsync(assignment.PublicId, AgileAssignmentPlanOperations.EditValidity,
            request with { LogicalAccountDecisions = [decision] });
        var receipt = Assert.IsType<AccessChangeTaskDto>(response.Value);
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(receipt.Id, new("Apruebo", workflow.PublicId))).Status);
        var approval = await db.ExecutionQueueItems.SingleAsync(item => item.Id == receipt.InternalId);
        approval.Status = ExecutionQueueStatuses.Running;
        if (future)
        {
            var unrelated = new TechnicalPermission { Code = "AGILE-EDIT-AJENO", Name = "Permiso agregado después de la propuesta",
                BusinessApplicationId = permission.BusinessApplicationId, ConnectorId = permission.ConnectorId,
                TechnicalAccessResourceId = permission.TechnicalAccessResourceId, Action = permission.Action };
            db.Add(unrelated);
            await db.SaveChangesAsync();
            db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = unrelated.Id });
        }
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyAssignmentPlanAsync(assignment.Id, approval.Id)).Status);
        approval.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());

        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), modelTasks: Tasks(db, requester), requester: actor);
        if (future)
        {
            var origin = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == "SATAxis.AgileValidity");
            Assert.Equal(next, origin.AvailableAt);
            var scope = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson)!.PersonScopes[person.Id];
            Assert.Equal(permission.Id, Assert.Single(scope.GrantTechnicalPermissionIds!));
            var preparation = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == ScheduledLogicalAccountPreparation.Source);
            Assert.Equal(approval.Id, preparation.ParentExecutionQueueItemId);
            Assert.Equal(preparation.Id, (await new ExecutionQueueService(db).ClaimNextAsync("vigencia-editada", TimeSpan.FromMinutes(2)))?.Id);
            var outcome = await model.ResolveLogicalAccountRequirementByInternalIdAsync(preparation.Id);
            Assert.True(outcome.Outcome == "Prepared", outcome.Message);
            Assert.True(await db.Accounts.AnyAsync(account => account.Username == "cuenta-vigencia-editada"));
            Assert.Single(await db.ApplicationConnectorAccountRecipients.ToArrayAsync());
            Assert.False(await db.AccessRemediationTasks.AnyAsync(item => item.TechnicalPermissionId.HasValue || item.TechnicalRoleId.HasValue));
        }
        else
        {
            var continuation = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == PersonDefinitionContinuation.AgileValidityEditSource);
            var scope = PolicyAccessReconciliationCheckpoint.Read(continuation.ResultJson)!.PersonScopes[person.Id];
            var result = await model.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Aplicar corrección de vigencia",
                internalOriginExecutionQueueItemId: continuation.Id, reconciliationScope: scope);
            Assert.True(result.Outcome == "PendingAccountResolution", result.Message);
            var registration = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == FormalLogicalAccountCause.RegistrationSource);
            Assert.Equal(LogicalAccountDecisionMode.Deferred, FormalLogicalAccountCause.Read(registration).Decision?.Mode);
            Assert.False(await db.ExecutionQueueItems.AnyAsync(item => item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileValidityEditReservesItsPeriodAndUsesBothPoliciesBeforeReplacingItsSchedule()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var (person, chapter, role, row) = await AgileAuthoritySourceAsync(db);
        var now = DateTimeOffset.UtcNow;
        row.EndDate = now.AddHours(1);
        row.AssignmentMode = "Temporal";
        var permissions = await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 2);
        var configuration = await db.AgileStructureRoleConfigurations.SingleAsync();
        db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permissions[0].Id });
        foreach (var operation in new[] { ExecutionOperationTypes.RemoveAgileAssignmentInChapter, ExecutionOperationTypes.ExtendAgileAssignmentInChapter })
            db.Add(new ActionGovernancePolicy { Code = operation, Name = operation, EntityType = nameof(Person),
                OperationType = operation, ExecutionMode = ActionExecutionModes.Governed, Status = "Active", RequiredApprovalCount = 1,
                ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        await new AgileExpirationService(db).DiscoverDueAsync(now);
        var expiration = await db.ExecutionQueueItems.SingleAsync(x => x.RequestSource == "SATAxis.AgileExpiration");
        var originalEnd = row.EndDate;
        var nextStart = now.AddHours(2);
        var service = new AgileEnterpriseService(db, Tasks(db, requester));
        var response = await service.PlanAssignmentAsync(row.PublicId, AgileAssignmentPlanOperations.EditValidity,
            new(Convert.ToBase64String(row.RowVersion), "Corregir las fechas", Validity: new("Permanente", nextStart, null)));
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var receipt = Assert.IsType<AccessChangeTaskDto>(response.Value);
        Assert.Equal(2, receipt.ApprovalRequirements.Count);
        Assert.Contains(receipt.ApprovalRequirements, x => x.OperationType == ExecutionOperationTypes.RemoveAgileAssignmentInChapter);
        Assert.Contains(receipt.ApprovalRequirements, x => x.OperationType == ExecutionOperationTypes.ExtendAgileAssignmentInChapter);
        Assert.Equal(originalEnd, (await db.PersonAgileRoleAssignments.AsNoTracking().SingleAsync()).EndDate);
        await using (var competing = fixture.CreateContext())
        {
            var other = new AgileEnterpriseService(competing, Tasks(competing, requester));
            await Assert.ThrowsAsync<PersonFunctionConflictException>(() => other.CreatePersonAgileRoleAssignmentAsync(
                new(person.PublicId, "Chapter", chapter.PublicId, role.PublicId, "Temporal", nextStart, nextStart.AddHours(1), "Otro intervalo")));
        }

        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.Id);
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == receipt.Id).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, flows.Length);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo", flows[0].PublicId))).Status);
        await db.Entry(task).ReloadAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAssignmentPlanAsync(row.Id, task.Id));
        db.ChangeTracker.Clear();
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == receipt.InternalId);
        task.Status = ExecutionQueueStatuses.Paused;
        db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permissions[1].Id });
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo", flows[1].PublicId))).Status);
        await db.Entry(task).ReloadAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyAssignmentPlanAsync(row.Id, task.Id)).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyAssignmentPlanAsync(row.Id, task.Id)).Status);

        db.ChangeTracker.Clear();
        var edited = await db.PersonAgileRoleAssignments.SingleAsync();
        Assert.Equal(nextStart, edited.StartDate);
        Assert.Null(edited.EndDate);
        Assert.Equal("Permanente", edited.AssignmentMode);
        Assert.Equal("Activo", edited.Status);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == expiration.Id)).Status);
        var start = await db.ExecutionQueueItems.SingleAsync(x => x.RequestSource == "SATAxis.AgileValidityAuthorization");
        Assert.Equal(nextStart, start.AvailableAt);
        var continuation = await db.ExecutionQueueItems.SingleAsync(x => x.RequestSource == PersonDefinitionContinuation.AgileValidityEditSource);
        Assert.Equal(task.Id, continuation.ParentExecutionQueueItemId);
        var scope = PolicyAccessReconciliationCheckpoint.Read(continuation.ResultJson)!.PersonScopes[person.Id];
        Assert.Equal([permissions[0].Id], scope.RemovedTechnicalPermissionIds);
        Assert.Empty(scope.GrantTechnicalPermissionIds!);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("AgileTribe")] [InlineData("AgileSquad")] [InlineData("AgileRole")]
    [InlineData("AgileStructureRoleConfiguration")] [InlineData("PersonAgileRoleAssignment")]
    public async Task AuthorizedAgileEndDateExecutesWithoutAnotherModelApprovalOrGraceDelay(string sourceType)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (_, approver) = await ActorsAsync(db);
        var (_, _, role, row) = await AgileAuthoritySourceAsync(db); row.StartDate = null;
        var now = DateTimeOffset.UtcNow; var end = now.AddMinutes(-1);
        if (sourceType == nameof(PersonAgileRoleAssignment)) row.EndDate = end;
        else if (sourceType == nameof(AgileRole)) role.ValidTo = end;
        else if (sourceType == nameof(AgileStructureRoleConfiguration)) (await db.AgileStructureRoleConfigurations.SingleAsync()).ValidTo = end;
        else
        {
            var tribe = new AgileTribe { Code = "END-TR", Name = "Tribu", Status = "Activo", EndDate = sourceType == nameof(AgileTribe) ? end : null };
            db.Add(tribe); await db.SaveChangesAsync();
            if (sourceType == nameof(AgileSquad)) db.Add(new AgileSquad { Code = "END-SQ", Name = "Squad", TribeId = tribe.Id, Status = "Activo", EndDate = end });
        }
        // Una política antigua en persistencia tampoco puede ampliar la fecha efectiva.
        db.Add(new ActionGovernancePolicy { Code = "OLD-EXPIRE", Name = "Vencimiento antiguo", EntityType = sourceType,
            OperationType = ExecutionOperationTypes.Expire, ExecutionMode = ActionExecutionModes.Governed, Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] }); await db.SaveChangesAsync();
        await new AgileExpirationService(db).DiscoverDueAsync(now);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Expire);
        Assert.Equal(ExecutionQueueStatuses.Queued, task.Status); Assert.True(task.AvailableAt <= now);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        Assert.Equal(0, payload.RootElement.GetProperty("requiredApprovalCount").GetInt32());
        Assert.Equal(end, payload.RootElement.GetProperty("graceUntil").GetDateTimeOffset());
        Assert.Equal("EffectiveValidity", payload.RootElement.GetProperty("authorizationSource").GetString());
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        Assert.Equal(0, await new AgileExpirationService(db).DiscoverDueAsync(now));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileFutureStartFreezesItsAccessesBeforeTheDateAndDoesNotAdoptLaterAdditions()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (_, _, role, row) = await AgileAuthoritySourceAsync(db); row.StartDate = null;
        var now = DateTimeOffset.UtcNow; role.ValidFrom = now.AddDays(90);
        var permissions = await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 3);
        var configuration = await db.AgileStructureRoleConfigurations.SingleAsync();
        db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permissions[0].Id });
        var otherChapter = new AgileChapter { Code = "AUTH-OUTSIDE", Name = "Chapter sin cruce", Status = "Activo" };
        db.Add(otherChapter); await db.SaveChangesAsync();
        var otherConfiguration = new AgileStructureRoleConfiguration { AgileRoleId = role.Id, ChapterId = otherChapter.Id,
            StructureType = "Chapter", Status = "Activo", ValidTo = role.ValidFrom };
        db.AddRange(otherConfiguration, new PersonAgileRoleAssignment { PersonId = row.PersonId, AgileRoleId = role.Id,
            ChapterId = otherChapter.Id, StructureType = "Chapter", Status = "Activo", AssignmentMode = "Permanente" });
        await db.SaveChangesAsync();
        db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = otherConfiguration.Id, TechnicalPermissionId = permissions[2].Id });
        await db.SaveChangesAsync();
        var service = new AgileExpirationService(db);
        Assert.Equal(1, await service.DiscoverDueAsync(now));
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionQueueStatuses.Completed, task.Status); Assert.Equal(role.ValidFrom, task.AvailableAt);
        Assert.Equal("SATAxis.AgileValidityAuthorization", task.RequestSource);
        var scope = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!.PersonScopes[row.PersonId];
        Assert.Equal(new[] { permissions[0].Id }, scope.GrantTechnicalPermissionIds);
        db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permissions[1].Id });
        await db.SaveChangesAsync();
        Assert.Equal(0, await service.DiscoverDueAsync(now)); db.ChangeTracker.Clear();
        scope = PolicyAccessReconciliationCheckpoint.Read((await db.ExecutionQueueItems.SingleAsync()).ResultJson)!.PersonScopes[row.PersonId];
        Assert.Equal(new[] { permissions[0].Id }, scope.GrantTechnicalPermissionIds);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Equal(2, await service.DiscoverDueAsync(role.ValidFrom!.Value));
        var execution = await db.ExecutionQueueItems.SingleAsync(x => x.RequestSource == "SATAxis.AgileValidity");
        Assert.Equal(task.Id, execution.ParentExecutionQueueItemId);
        Assert.Equal(permissions.Take(2).Select(x => x.Id).Order(), PolicyAccessReconciliationCheckpoint.Read(execution.ResultJson)!
            .PersonScopes[row.PersonId].GrantTechnicalPermissionIds!.Order());
        Assert.Equal(new[] { permissions[0].Id }, PolicyAccessReconciliationCheckpoint.Read(
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id)).ResultJson)!.PersonScopes[row.PersonId].GrantTechnicalPermissionIds);
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task GovernedAgileAssignmentRecordsItsOwnMissingAccountWithoutBlockingActivation(bool explicitDecision)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var (person, chapter, role, _) = await AgileAuthoritySourceAsync(db, persistAssignment: false);
        await AgileAuthorityPolicyAsync(db, approver, false);
        var configuration = await db.AgileStructureRoleConfigurations.SingleAsync();
        var permission = await AddAgileLogicalAccountDestinationAsync(db);
        db.Add(new AgileStructureRoleTechnicalPermission
        {
            AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permission.Id
        });
        await db.SaveChangesAsync();
        var service = new AgileEnterpriseService(db, Tasks(db, requester));
        var request = new SavePersonAgileRoleAssignmentRequest(person.PublicId, "Chapter", chapter.PublicId,
            role.PublicId, "Permanente", DateTimeOffset.UtcNow.AddMinutes(-2), null, "Alta Agile con Cuenta faltante");
        if (explicitDecision)
        {
            var need = Assert.Single(await service.PreviewAgileAssignmentAccountsAsync(request));
            Assert.Empty(await db.PersonAgileRoleAssignments.ToArrayAsync());
            var decision = new LogicalAccountRequirementDecision(need.ApplicationId, need.ConnectorId, false,
                need.PreviewVersion, LogicalAccountDecisionMode.Deferred);
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => service.CreatePersonAgileRoleAssignmentAsync(request with
            {
                LogicalAccountDecisions = [decision with { PreviewVersion = "anterior" }]
            }));
            db.Add(new SystemParameter { Key = LogicalAccountRecipientPolicy.ActionKey, Value = LogicalAccountRecipientPolicy.AttemptAutomatic });
            await db.SaveChangesAsync();
            request = request with { LogicalAccountDecisions = [decision] };
        }
        await service.CreatePersonAgileRoleAssignmentAsync(request);
        var assignment = await db.PersonAgileRoleAssignments.SingleAsync();
        var task = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.PersonAgileRoleAssignmentApplication);
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo", workflow.PublicId))).Status);
        await RunRemovalHandlerAsync(db, task.Id, requester);
        db.ChangeTracker.Clear();
        Assert.Equal("Activo", (await db.PersonAgileRoleAssignments.SingleAsync()).Status);
        var registration = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement);
        var cause = FormalLogicalAccountCause.Read(registration);
        Assert.Equal(nameof(PersonAgileRoleAssignment), cause.AssignmentType);
        Assert.Equal(assignment.Id, cause.AssignmentId);
        Assert.Equal(permission.Id, Assert.Single(cause.PermissionIds));
        Assert.Equal(explicitDecision ? LogicalAccountDecisionMode.Deferred : (LogicalAccountDecisionMode?)null, cause.Decision?.Mode);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(item => item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement));
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        var origin = await db.ExecutionQueueItems.SingleAsync(item => item.Id == task.Id);
        origin.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        Assert.True((await cause.ReadEffectiveScopeAsync(db, origin, null, default)).HasTechnicalTargets);
        (await db.AgileStructureRoleConfigurations.SingleAsync()).Status = "Inactivo";
        await db.SaveChangesAsync();
        Assert.False((await cause.ReadEffectiveScopeAsync(db, origin, null, default)).HasTechnicalTargets);
    }

    [LiveSqlServerTheory, InlineData(false, false), InlineData(true, false), InlineData(false, true), Trait("Category", "LiveConnector")]
    public async Task ApprovedAgileAssignmentPreparesItsAccountBeforeTheEffectiveStart(bool stopBeforeStart, bool clippedByRole)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var (person, chapter, role, _) = await AgileAuthoritySourceAsync(db, persistAssignment: false);
        await AgileAuthorityPolicyAsync(db, approver, false);
        var configuration = await db.AgileStructureRoleConfigurations.SingleAsync();
        var permission = await AddAgileLogicalAccountDestinationAsync(db);
        db.Add(new AgileStructureRoleTechnicalPermission
        {
            AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permission.Id
        });
        db.Add(new ActionGovernancePolicy { Code = "CREATE-AGILE-ACCOUNT", Name = "Aprobar Cuenta Agile",
            EntityType = nameof(Account), OperationType = ExecutionOperationTypes.Create, ExecutionMode = ActionExecutionModes.Governed,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }], Status = "Active" });
        await db.SaveChangesAsync();
        var actor = new Actor(requester);
        var service = new AgileEnterpriseService(db, Tasks(db, requester), currentSysUser: actor);
        var start = DateTimeOffset.UtcNow.AddSeconds(40);
        if (clippedByRole)
        {
            role.ValidFrom = start;
            await db.SaveChangesAsync();
        }
        var request = new SavePersonAgileRoleAssignmentRequest(person.PublicId, "Chapter", chapter.PublicId,
            role.PublicId, "Permanente", clippedByRole ? start.AddMinutes(-2) : start, null, "Asignar la función Agile");
        var requirement = Assert.Single(await service.PreviewAgileAssignmentAccountsAsync(request));
        var decision = new LogicalAccountRequirementDecision(requirement.ApplicationId, requirement.ConnectorId, false,
            requirement.PreviewVersion, LogicalAccountDecisionMode.Manual,
            ManualAccount: new("cuenta-agile-futura", null, null, false, false, "Preparar Cuenta Agile"));
        await service.CreatePersonAgileRoleAssignmentAsync(request with { LogicalAccountDecisions = [decision] });
        var approval = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.PersonAgileRoleAssignmentApplication);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(item => item.RequestSource == ScheduledLogicalAccountPreparation.Source));
        var approvalWorkflow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(approval.PublicId, new("Apruebo alta", approvalWorkflow.PublicId))).Status);
        await RunRemovalHandlerAsync(db, approval.Id, requester);
        db.ChangeTracker.Clear();
        approval = await db.ExecutionQueueItems.SingleAsync(item => item.Id == approval.Id);
        approval.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();

        var origin = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == "SATAxis.AgileValidity");
        var originalResult = origin.ResultJson;
        Assert.Equal(start, origin.AvailableAt);
        Assert.Equal(ExecutionQueueStatuses.Scheduled, origin.Status);
        var validity = new AgileExpirationService(db);
        await validity.DiscoverDueAsync(DateTimeOffset.UtcNow);
        Assert.False(await validity.PrepareValidityClaimAsync(origin, DateTimeOffset.UtcNow, default));
        Assert.Single(await db.ExecutionQueueItems.Where(item => item.RequestSource == "SATAxis.AgileValidity").ToArrayAsync());
        var prepare = await db.ExecutionQueueItems.SingleAsync(item => item.RequestSource == ScheduledLogicalAccountPreparation.Source);
        Assert.Equal(approval.Id, prepare.ParentExecutionQueueItemId);
        Assert.Equal(prepare.Id, (await new ExecutionQueueService(db).ClaimNextAsync("preparar-agile", TimeSpan.FromMinutes(2)))?.Id);
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), modelTasks: Tasks(db, requester), requester: actor);
        var previousPlan = new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = nameof(Person), EntityId = person.Id,
            OperationType = ExecutionOperationTypes.Create, Status = ExecutionQueueStatuses.Running,
            LockedByWorkerName = "otra-cuenta-agile", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5), Attempts = 1,
            PayloadJson = """{"operationVariant":"AccountCreationPlan","afterJson":"{}"}""" };
        db.Add(previousPlan); await db.SaveChangesAsync();
        var waiting = await model.ResolveLogicalAccountRequirementByInternalIdAsync(prepare.Id);
        Assert.Equal(LogicalAccountAutomationResult.WaitingForAccountApplication, waiting.Outcome);
        Assert.Equal(previousPlan.PublicId, waiting.ApprovalTaskId);
        var preparationQueue = new ExecutionQueueService(db);
        await preparationQueue.CompleteOwnedByInternalIdAsync(prepare.Id, "preparar-agile", new(true, JsonSerializer.Serialize(waiting)));
        Assert.Null(await preparationQueue.ClaimNextAsync("esperar-otra-cuenta-agile", TimeSpan.FromMinutes(2)));
        await preparationQueue.CompleteOwnedByInternalIdAsync(previousPlan.Id, "otra-cuenta-agile", new(true));
        Assert.Equal(prepare.Id, (await preparationQueue.ClaimNextAsync("preparar-agile", TimeSpan.FromMinutes(2)))?.Id);
        var pending = await model.ResolveLogicalAccountRequirementByInternalIdAsync(prepare.Id);
        Assert.True(pending.Outcome == "AwaitingAccountApplication", pending.Message);
        Assert.NotNull(await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(prepare.Id, "preparar-agile", new(true)));
        Assert.Empty(await db.Accounts.ToArrayAsync());
        var plan = await db.ExecutionQueueItems.SingleAsync(item => item.PublicId == pending.ApprovalTaskId);
        var workflow = await db.ApprovalWorkflows.Where(item => item.Id != approvalWorkflow.Id).SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(plan.PublicId, new("Apruebo Cuenta", workflow.PublicId))).Status);
        plan.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await model.ApplyCreationPlanByInternalIdAsync(plan.Id);
        await model.ApplyCreationPlanByInternalIdAsync(plan.Id);
        plan.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();

        var account = await db.Accounts.SingleAsync(item => item.Username == "cuenta-agile-futura");
        var recipient = await db.ApplicationConnectorAccountRecipients.SingleAsync();
        Assert.True(DateTimeOffset.UtcNow < start);
        Assert.False(await db.AccessRemediationTasks.AnyAsync(item => item.TechnicalPermissionId.HasValue || item.TechnicalRoleId.HasValue));
        var scopes = new PolicyAccessReconciliationExecutionScopeService(db);
        Assert.Empty((await scopes.ReadOriginScopeAsync(origin.Id, person.Id, default))!.PreparedAccounts);
        Assert.Equal(originalResult, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(item => item.Id == origin.Id)).ResultJson);

        if (stopBeforeStart)
        {
            var assignment = await db.PersonAgileRoleAssignments.SingleAsync();
            var cancellation = await service.PlanAssignmentAsync(assignment.PublicId, AgileAssignmentPlanOperations.CancelFuture,
                new(Convert.ToBase64String(assignment.RowVersion), "Cancelar la futura asignación Agile"));
            var task = Assert.IsType<AccessChangeTaskDto>(cancellation.Value);
            var cancelQueue = await db.ExecutionQueueItems.SingleAsync(item => item.Id == task.InternalId);
            cancelQueue.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyAssignmentPlanAsync(assignment.Id, cancelQueue.Id)).Status);
            db.ChangeTracker.Clear();
            Assert.Equal(ExecutionQueueStatuses.Cancelled, (await db.ExecutionQueueItems.SingleAsync(item => item.Id == origin.Id)).Status);
            Assert.True(await db.Accounts.AnyAsync(item => item.Id == account.Id));
            Assert.False(await db.AccessRemediationTasks.AnyAsync(item => item.TechnicalPermissionId.HasValue));
            return;
        }

        var delay = start - DateTimeOffset.UtcNow;
        if (delay > TimeSpan.Zero) await Task.Delay(delay + TimeSpan.FromMilliseconds(50));
        Assert.True(await validity.PrepareValidityClaimAsync(origin, DateTimeOffset.UtcNow, default));
        if (clippedByRole)
        {
            await validity.DiscoverDueAsync(DateTimeOffset.UtcNow);
            var roleStart = await db.ExecutionQueueItems.SingleAsync(item => item.EntityType.StartsWith("AgileActivation:AgileRole:"));
            Assert.Empty(PolicyAccessReconciliationCheckpoint.Read(roleStart.ResultJson)!.PersonScopes);
            Assert.Single(await db.ExecutionQueueItems.Where(item => item.RequestSource == "SATAxis.AgileValidity"
                && item.EntityType.StartsWith("AgileActivation:PersonAgileRoleAssignment:")).ToArrayAsync());
        }
        var authorized = (await scopes.ReadOriginScopeAsync(origin.Id, person.Id, default))!;
        Assert.True(authorized.AllowsPhysicalOperation(account.Id, null, permission.Id, "Grant", recipient.Id));
        Assert.False(authorized.AllowsPhysicalOperation(account.Id, null, permission.Id, "Grant", recipient.Id + 1));
        var evaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = person.Id, ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Running };
        db.Add(evaluation);
        await db.SaveChangesAsync();
        var result = await model.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Aplicar la vigencia Agile",
            internalOriginExecutionQueueItemId: evaluation.Id,
            reconciliationScope: PolicyAccessReconciliationCheckpoint.Read(originalResult)!.PersonScopes[person.Id]);
        Assert.True(result.Outcome == "TasksScheduled", result.Message);
        Assert.True(await db.AccessRemediationTasks.AnyAsync(item => item.AccountId == account.Id
            && item.TechnicalPermissionId == permission.Id && item.ApplicationConnectorAccountRecipientId == recipient.Id));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FutureAgileAssignmentKeepsItsAccountDecisionAtTheApprovedStart()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var (person, chapter, role, _) = await AgileAuthoritySourceAsync(db, persistAssignment: false);
        await AgileAuthorityPolicyAsync(db, approver, false);
        var configuration = await db.AgileStructureRoleConfigurations.SingleAsync();
        var permission = await AddAgileLogicalAccountDestinationAsync(db);
        db.Add(new AgileStructureRoleTechnicalPermission
        {
            AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permission.Id
        });
        await db.SaveChangesAsync();
        var service = new AgileEnterpriseService(db, Tasks(db, requester));
        var start = DateTimeOffset.UtcNow.AddMinutes(5);
        var request = new SavePersonAgileRoleAssignmentRequest(person.PublicId, "Chapter", chapter.PublicId,
            role.PublicId, "Permanente", start, null, "Asignar un Rol Agile futuro");
        var need = Assert.Single(await service.PreviewAgileAssignmentAccountsAsync(request));
        var decision = new LogicalAccountRequirementDecision(need.ApplicationId, need.ConnectorId, false,
            need.PreviewVersion, LogicalAccountDecisionMode.Deferred);
        await service.CreatePersonAgileRoleAssignmentAsync(request with { LogicalAccountDecisions = [decision] });
        var task = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.PersonAgileRoleAssignmentApplication);
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo", workflow.PublicId))).Status);
        await RunRemovalHandlerAsync(db, task.Id, requester);
        db.ChangeTracker.Clear();
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.False(await db.ExecutionQueueItems.AnyAsync(row => row.RequestSource == ScheduledLogicalAccountPreparation.Source));
        var origin = await db.ExecutionQueueItems.SingleAsync(row => row.RequestSource == "SATAxis.AgileValidity");
        Assert.Equal(ExecutionQueueStatuses.Scheduled, origin.Status);
        Assert.Equal(start, origin.AvailableAt);
        await new AgileExpirationService(db).DiscoverDueAsync(start.AddSeconds(1));
        var evaluation = await db.ExecutionQueueItems.SingleAsync(row => row.RequestSource == "SATAxis.AgileValidity"
            && row.EntityType.StartsWith("AgileActivation:PersonAgileRoleAssignment:"));
        Assert.Equal(origin.Id, evaluation.Id);
        using var payload = System.Text.Json.JsonDocument.Parse(evaluation.PayloadJson);
        var accepted = System.Text.Json.JsonSerializer.Deserialize<AcceptedLogicalAccountDecision[]>(
            payload.RootElement.GetProperty("logicalAccountDecisions").GetRawText())!;
        Assert.Equal(LogicalAccountDecisionMode.Deferred, Assert.Single(accepted).Mode);
        Assert.Equal(need.ApplicationId, accepted[0].ApplicationId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileRoleBoundaryRegistersSeparateNeedsForPeopleSharingTheSameDestination()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (first, chapter, role, _) = await AgileAuthoritySourceAsync(db);
        var second = new Person { EmployeeNumber = "AGILE-SECOND", FirstName = "Segunda", LastName = "Persona",
            EmploymentStatus = "Active" };
        db.Add(second);
        await db.SaveChangesAsync();
        db.Add(new PersonAgileRoleAssignment { PersonId = second.Id, AgileRoleId = role.Id, ChapterId = chapter.Id,
            StructureType = "Chapter", Status = "Activo", AssignmentMode = "Permanente" });
        var configuration = await db.AgileStructureRoleConfigurations.SingleAsync();
        var permission = await AddAgileLogicalAccountDestinationAsync(db);
        db.Add(new AgileStructureRoleTechnicalPermission
        {
            AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = permission.Id
        });
        var start = DateTimeOffset.UtcNow.AddSeconds(8);
        role.ValidFrom = start;
        await db.SaveChangesAsync();

        var validity = new AgileExpirationService(db);
        await validity.DiscoverDueAsync(DateTimeOffset.UtcNow);
        var delay = start - DateTimeOffset.UtcNow;
        if (delay > TimeSpan.Zero) await Task.Delay(delay + TimeSpan.FromMilliseconds(50));
        await validity.DiscoverDueAsync(DateTimeOffset.UtcNow);
        var origin = await db.ExecutionQueueItems.SingleAsync(item => item.EntityType.StartsWith("AgileActivation:AgileRole:"));
        var snapshot = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson)!;
        Assert.Equal(2, snapshot.PersonScopes.Count);
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db));
        foreach (var personId in new[] { first.Id, second.Id })
        {
            var evaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
                EntityType = nameof(Person), EntityId = personId, ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Running };
            db.Add(evaluation);
            await db.SaveChangesAsync();
            var result = await model.ReconcilePolicyAccountsByInternalIdAsync(personId, "Inicio de vigencia del Rol Agile",
                internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: snapshot.PersonScopes[personId]);
            Assert.True(result.Outcome == "PendingAccountResolution", result.Message);
        }
        var causes = (await db.ExecutionQueueItems.Where(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement)
            .ToArrayAsync()).Select(FormalLogicalAccountCause.Read).ToArray();
        Assert.Equal(new[] { first.Id, second.Id }.Order(), causes.Select(cause => cause.PersonId).Order());
        Assert.All(causes, cause =>
        {
            Assert.Equal(nameof(AgileRole), cause.AssignmentType);
            Assert.Equal(permission.Id, Assert.Single(cause.PermissionIds));
        });
        Assert.Equal(causes[0].RelationshipId, causes[1].RelationshipId);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AddedAgileCompositionUsesTheEffectivePairAndTheApprovedGrantDelta()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver) = await ActorsAsync(db);
        var (person, chapter, role, _) = await AgileAuthoritySourceAsync(db);
        var configuration = await db.AgileStructureRoleConfigurations.SingleAsync();
        var permission = await AddAgileLogicalAccountDestinationAsync(db);
        var action = ModelBusinessActionScopes.Resolve(new(nameof(AgileStructureRoleConfiguration), ExecutionOperationTypes.ChangeTechnicalComposition));
        db.Add(new ActionGovernancePolicy { Code = "COMPOSITION-192", Name = "Aprobación de composición",
            EntityType = action.EntityType, OperationType = action.OperationType, ExecutionMode = ActionExecutionModes.Governed,
            Status = "Active", RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        await new AgileEnterpriseService(db, Tasks(db, requester)).UpdateStructureRoleConfigurationAsync(configuration.PublicId,
            new SaveAgileStructureRoleConfigurationRequest("Chapter", chapter.PublicId, role.PublicId, null, null,
                [], [permission.PublicId], "Agregar Permiso a la pareja Agile")
            { RowVersion = Convert.ToBase64String(configuration.RowVersion), Status = "Activo" });
        var origin = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.AgileStructureModelApplication);
        var approvals = await db.ApprovalWorkflows.Where(item => item.SourceId == origin.PublicId).ToArrayAsync();
        foreach (var workflow in approvals)
            Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(origin.PublicId, new("Apruebo", workflow.PublicId))).Status);
        origin.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var proposed = await db.AccessChangeEntitySnapshots.Where(item => item.ExecutionQueueItemId == origin.Id)
            .Select(item => item.AfterJson).SingleAsync();
        await RemovalImpact(db, requester).ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(configuration.Id, proposed, origin.Id);
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read((await db.ExecutionQueueItems.AsNoTracking()
            .SingleAsync(item => item.Id == origin.Id)).ResultJson)!;
        var evaluation = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = person.Id, ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Running };
        db.Add(evaluation);
        await db.SaveChangesAsync();
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db));
        var result = await model.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Evaluar la composición aplicada",
            internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: checkpoint.PersonScopes[person.Id]);
        Assert.True(result.Outcome == "PendingAccountResolution", result.Message);
        var registration = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement);
        var cause = FormalLogicalAccountCause.Read(registration);
        Assert.Equal(nameof(AgileStructureRoleConfiguration), cause.AssignmentType);
        Assert.Equal(configuration.Id, cause.AssignmentId);
        Assert.Equal(permission.Id, Assert.Single(cause.PermissionIds));
    }

    private static async Task<TechnicalPermission> AddAgileLogicalAccountDestinationAsync(SataxisDbContext db)
    {
        var permission = (await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 1)).Single();
        var connector = await db.Connectors.SingleAsync(row => row.Id == permission.ConnectorId);
        var connection = await db.TechnicalConnections.SingleAsync(row => row.Id == connector.TechnicalConnectionId);
        var resource = await db.TechnicalAccessResources.SingleAsync(row => row.Id == permission.TechnicalAccessResourceId);
        connection.Type = TechnicalConnectionTypes.ActiveDirectoryLdap;
        connector.SupportsRemediation = true;
        connector.ReadOnlyMode = false;
        resource.BusinessApplicationId = permission.BusinessApplicationId;
        resource.ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup;
        resource.ExternalReference = "GRUPO_FICTICIO_192_AGILE";
        resource.ExternalReferenceType = "SamAccountName";
        permission.Action = "AdGroupMembership";
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = permission.BusinessApplicationId, ConnectorId = connector.Id });
        foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
            db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = operation, ExecutionMode = "InheritConnector" });
        await db.SaveChangesAsync();
        return permission;
    }

    private static async Task<(Person, AgileChapter, AgileRole, PersonAgileRoleAssignment)> AgileAuthoritySourceAsync(
        SataxisDbContext db, bool persistAssignment = true, string status = "Activo")
    {
        var person = new Person { EmployeeNumber = "AGILE-AUTH", FirstName = "Persona", LastName = "Agile", EmploymentStatus = "Active" };
        var chapter = new AgileChapter { Code = "AUTH-CH", Name = "Chapter", Status = "Activo" };
        var role = new AgileRole { Code = "AUTH-ROLE", Name = "Rol", Status = "Activo" };
        db.AddRange(person, chapter, role); await db.SaveChangesAsync();
        db.Add(new AgileStructureRoleConfiguration { AgileRoleId = role.Id, ChapterId = chapter.Id, StructureType = "Chapter", Status = "Activo" });
        var row = new PersonAgileRoleAssignment { PersonId = person.Id, AgileRoleId = role.Id, ChapterId = chapter.Id,
            StructureType = "Chapter", Status = status, AssignmentMode = "Permanente", StartDate = DateTimeOffset.UtcNow.AddDays(-1) };
        if (persistAssignment) db.Add(row); await db.SaveChangesAsync(); return (person, chapter, role, row);
    }

    private static async Task AgileAuthorityPolicyAsync(SataxisDbContext db, SysUser approver, bool removal)
    {
        db.Add(new ActionGovernancePolicy { Code = "AGILE-AUTH", Name = "Aprobación Agile", EntityType = nameof(Person),
            OperationType = removal ? ExecutionOperationTypes.RemoveAgileAssignmentInChapter : ExecutionOperationTypes.AssignAgileRoleInChapter,
            ExecutionMode = ActionExecutionModes.Governed, Status = "Active", RequiredApprovalCount = 1,
            ApprovalLevels = [new() { UserId = approver.PublicId }] }); await db.SaveChangesAsync();
    }
}
