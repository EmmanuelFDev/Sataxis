using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Notifications;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task WorkerRelationshipRemovalAppliesOnceAndProcessesItsFrozenPopulation(bool contextual)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        await using var db = new SataxisDbContext(fixture.Options, new Actor(actors.Requester));
        await AssignAsync(db, seed, 0); await AssignAsync(db, seed, 1);
        var entityType = contextual ? nameof(OrganizationUnitPositionLaborRole) : nameof(PositionLaborRole);
        var policy = ModelBusinessActionScopes.Resolve(new(entityType, ExecutionOperationTypes.Delete));
        db.Add(new ActionGovernancePolicy { Code = "RETIRO194", Name = "Baja inmediata de prueba", EntityType = policy.EntityType,
            OperationType = policy.OperationType, ExecutionMode = ActionExecutionModes.Immediate,
            Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 0 });
        await db.SaveChangesAsync();
        var relationships = new FormalOrganizationRelationshipLifecycleService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, new Actor(actors.Requester)), new AccessImpactPopulationQuery(db), null!);
        var relationId = contextual ? (await db.OrganizationUnitPositionLaborRoles.SingleAsync(row => row.OrganizationUnitPositionId == seed.Pairs[0].Id)).Id
            : (await db.PositionLaborRoles.SingleAsync()).Id;
        var response = contextual ? await relationships.DeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(relationId)
            : await relationships.DeletePositionLaborRoleByInternalIdAsync(relationId);
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var root = await db.ExecutionQueueItems.SingleAsync();
        Assert.False((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt.HasValue);
        var queue = new ExecutionQueueService(db);
        var actions = new AccessChangeTaskApplicationService(db, new Actor(actors.Requester));
        await ClaimRelationshipAsync(queue, actions, root.PublicId);
        if (contextual) await relationships.ApplyDeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(relationId, root.Id);
        else await relationships.ApplyDeletePositionLaborRoleByInternalIdAsync(relationId, root.Id);
        Assert.False(contextual ? await db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters().AnyAsync(row => row.Id == relationId)
            : await db.PositionLaborRoles.IgnoreQueryFilters().AnyAsync(row => row.Id == relationId));
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
        Assert.NotNull(snapshot.AppliedAt);
        var frozen = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!;
        Assert.Equal(seed.People.Take(2).Select(person => person.Id).Order(), frozen.PersonScopes.Keys.Order());
        var destinations = frozen.PersonScopes.Values.SelectMany(scope => scope.TechnicalPermissionIds).ToHashSet();
        Assert.Equal(new[] { seed.Permissions[contextual ? 2 : 0].Id }, destinations);
        Assert.Equal("ProcessStarted", Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync()).Kind);
        Assert.Empty(await db.ExecutionQueueItems.Where(item => item.ParentExecutionQueueItemId == root.Id).ToArrayAsync());
        // Una Persona posterior y un nuevo destino no amplían la operación ya aplicada.
        await AssignAsync(db, seed, 2);
        db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = seed.Roles[contextual ? 2 : 0].Id, TechnicalPermissionId = seed.Permissions[4].Id });
        await db.SaveChangesAsync();
        var handler = new AccessImpactQueueJobHandler(null!, new AccessImpactPopulationQuery(db), null!, null!, relationships, null!, null!, executionQueue: queue);
        for (var replay = 0; replay < 2; replay++)
            await handler.HandleAsync(new((await queue.GetByInternalIdAsync(root.Id))!, QueuePayload.Parse(root.PayloadJson), new SqlRuntime(fixture, root.Id)), default);
        var children = await db.ExecutionQueueItems.Where(item => item.ParentExecutionQueueItemId == root.Id).ToArrayAsync();
        Assert.Equal(seed.People.Take(2).Select(person => person.Id).Order(), children.Select(item => item.EntityId!.Value).Order());
        Assert.Equal(2, children.Length);
        db.ChangeTracker.Clear();
        await queue.CompleteOwnedByInternalIdAsync(root.Id, "worker-posicion", new(true, "{}", ""));
        Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync());
        children = await db.ExecutionQueueItems.Where(item => item.ParentExecutionQueueItemId == root.Id).ToArrayAsync();
        foreach (var child in children) { child.Status = "Completed"; child.FinishedAt = DateTimeOffset.UtcNow; }
        await db.SaveChangesAsync();
        var facts = await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.Contains(facts, fact => fact.Kind == "ProcessResult");
        Assert.Equal(1, await db.AuditLogs.CountAsync(log => log.Action == "Delete" && log.TargetEntityType == entityType));
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task WorkerRelationshipRemovalRollsBackItsApplicationWithItsAudit(bool contextual)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db); var actors = await ActorsAsync(db);
        await AssignAsync(db, seed, 0);
        var entityType = contextual ? nameof(OrganizationUnitPositionLaborRole) : nameof(PositionLaborRole);
        var policy = ModelBusinessActionScopes.Resolve(new(entityType, ExecutionOperationTypes.Delete));
        db.Add(new ActionGovernancePolicy { Code = "ROLLBACK194", Name = "Baja inmediata de prueba", EntityType = policy.EntityType,
            OperationType = policy.OperationType, ExecutionMode = ActionExecutionModes.Immediate,
            Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 0 });
        await db.SaveChangesAsync();
        var id = contextual ? (await db.OrganizationUnitPositionLaborRoles.SingleAsync(row => row.OrganizationUnitPositionId == seed.Pairs[0].Id)).Id
            : (await db.PositionLaborRoles.SingleAsync()).Id;
        var actions = new AccessChangeTaskApplicationService(db, new Actor(actors.Requester));
        var population = new AccessImpactPopulationQuery(db);
        var submission = new FormalOrganizationRelationshipLifecycleService(db, PartialUpdateSqlFixture.Audit(db), actions, population, null!);
        var proposed = contextual ? await submission.DeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(id)
            : await submission.DeletePositionLaborRoleByInternalIdAsync(id);
        Assert.Equal(UseCaseHttpStatus.Created, proposed.Status);
        var root = await db.ExecutionQueueItems.SingleAsync();
        await ClaimRelationshipAsync(new ExecutionQueueService(db), actions, root.PublicId);
        var relationships = new FormalOrganizationRelationshipLifecycleService(db, new FailingAudit(), actions, population, null!);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            if (contextual) await relationships.ApplyDeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(id, root.Id);
            else await relationships.ApplyDeletePositionLaborRoleByInternalIdAsync(id, root.Id);
        });
        Assert.Contains("Fallo de auditoría", failure.ToString());
        await using var verify = fixture.CreateContext();
        Assert.True(contextual ? await verify.OrganizationUnitPositionLaborRoles.AnyAsync(row => row.Id == id)
            : await verify.PositionLaborRoles.AnyAsync(row => row.Id == id));
        Assert.Equal(root.Id, Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync()).Id);
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.False(await verify.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog"));
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task WorkerRelationshipWithoutPopulationKeepsOneResultAndNoChildren(bool contextual)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        await using var db = new SataxisDbContext(fixture.Options, new Actor(actors.Requester));
        var entityType = contextual ? nameof(OrganizationUnitPositionLaborRole) : nameof(PositionLaborRole);
        var policy = ModelBusinessActionScopes.Resolve(new(entityType, ExecutionOperationTypes.Delete));
        db.Add(new ActionGovernancePolicy { Code = "SINPOBLACION194", Name = "Baja inmediata de prueba", EntityType = policy.EntityType,
            OperationType = policy.OperationType, ExecutionMode = ActionExecutionModes.Immediate,
            Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 0 });
        await db.SaveChangesAsync();
        var id = contextual ? (await db.OrganizationUnitPositionLaborRoles.SingleAsync(row => row.OrganizationUnitPositionId == seed.Pairs[0].Id)).Id
            : (await db.PositionLaborRoles.SingleAsync()).Id;
        var actions = new AccessChangeTaskApplicationService(db, new Actor(actors.Requester));
        var population = new AccessImpactPopulationQuery(db);
        var relationships = new FormalOrganizationRelationshipLifecycleService(db, PartialUpdateSqlFixture.Audit(db), actions, population, null!);
        var result = contextual ? await relationships.DeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(id)
            : await relationships.DeletePositionLaborRoleByInternalIdAsync(id);
        Assert.Equal(UseCaseHttpStatus.Created, result.Status);
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog"));
        var root = await db.ExecutionQueueItems.SingleAsync();
        var queue = new ExecutionQueueService(db);
        var claimed = await ClaimRelationshipAsync(queue, actions, root.PublicId);
        var handler = new AccessImpactQueueJobHandler(null!, population, null!, null!, relationships, null!, null!, executionQueue: queue);
        await handler.HandleAsync(new(claimed, QueuePayload.Parse(claimed.PayloadJson), new SqlRuntime(fixture, root.Id)), default);
        db.ChangeTracker.Clear();
        await queue.CompleteOwnedByInternalIdAsync(root.Id, "worker-posicion", new(true) { ExpectedAttempt = claimed.Attempts });
        var fact = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync());
        Assert.Equal("ProcessResult", fact.Kind);
        Assert.DoesNotContain(await db.ExecutionQueueItems.ToArrayAsync(), item => item.ParentExecutionQueueItemId == root.Id);
        Assert.Equal(actors.Requester.Id, Assert.Single(await db.UserNotifications.Where(copy => copy.NotificationOccurrenceId == fact.Id).ToArrayAsync()).RecipientSysUserId);
    }

    private static async Task<ExecutionQueueItemDto> ClaimRelationshipAsync(ExecutionQueueService queue,
        AccessChangeTaskApplicationService actions, Guid id)
    {
        var ready = (await actions.GetByIdAsync(id))!;
        if (ready.WorkerDispatch?.Status == WorkerDispatchStatuses.WaitingManual)
            Assert.Equal(UseCaseHttpStatus.Ok, (await actions.ApplyNowAsync(new([id]))).Status);
        var claimed = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-posicion", TimeSpan.FromMinutes(10)));
        Assert.Equal(id, claimed.PublicId);
        return claimed;
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task LaborCatalogResultNotifiesOnlyRequesterAndWaitsForItsAppliedScope(bool impact)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        var actor = new Actor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var affected = new SysUser { Username = "poblacion-rol194", Email = "rol194@example.invalid", PersonId = seed.People[2].Id };
        db.Add(affected); await db.SaveChangesAsync();
        if (impact) await AssignAsync(db, seed, 2);
        var models = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db), PartialUpdateSqlFixture.Audit(db),
            new AccessChangeTaskApplicationService(db, actor), new AccessImpactPopulationQuery(db), null!);
        var current = (await models.GetAsync(seed.Roles[0].PublicId))!;
        await models.SaveAsync(current.Id, PutLaborRoleModelRequest.From(current).ToSaveRequest() with
            { TechnicalPermissionIds = [seed.Permissions[1].PublicId], Reason = "Motivo reservado del Rol" });
        var task = await db.ExecutionQueueItems.SingleAsync(); await RunAsync(db, task);
        var after = (await db.AccessChangeEntitySnapshots.SingleAsync()).AfterJson;
        var application = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
        await application.ApplyLaborRoleModelChangeByInternalIdAsync(seed.Roles[0].Id, after, task.Id);
        await application.ApplyLaborRoleModelChangeByInternalIdAsync(seed.Roles[0].Id, after, task.Id);
        var child = impact ? new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = seed.People[2].Id, ParentExecutionQueueItemId = task.Id, Status = "Running" } : null;
        if (child is not null) db.Add(child);
        task.Status = "Completed"; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var first = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync());
        Assert.Equal(impact ? "ProcessStarted" : "ProcessResult", first.Kind);
        if (child is not null)
        {
            var role = await db.LaborRoles.SingleAsync(x => x.Id == seed.Roles[0].Id);
            role.Name = "Nombre posterior ajeno al hecho aplicado";
            child.Status = "Completed"; child.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        }
        var facts = await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync();
        Assert.Equal(impact ? 2 : 1, facts.Length);
        if (impact)
        {
            var final = Assert.Single(facts, x => x.Kind == "ProcessResult");
            Assert.Equal(first.Title.Replace(": revisión de accesos pendiente de completar", ": revisión de accesos finalizada", StringComparison.Ordinal), final.Title);
            Assert.DoesNotContain("Nombre posterior", final.Title);
        }
        var copies = await db.UserNotifications.Include(copy => copy.Occurrence).Where(copy => copy.Occurrence.SourceType == "Catalog").ToArrayAsync();
        Assert.Equal(facts.Length, copies.Length); Assert.All(copies, copy => Assert.Equal(actors.Requester.Id, copy.RecipientSysUserId));
        Assert.All(facts, fact => Assert.DoesNotContain("Motivo reservado", fact.Summary));
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceId == task.PublicId && notice.SourceType == "Model" && notice.Kind == "ProcessResult"));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Unit", false), InlineData("Unit", true), InlineData("Position", true)]
    public async Task FormalResponsibilityChangeNotifiesTheActualPreviousAndNewOwners(string kind, bool legacyGoverned)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        var actor = new Actor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var previous = await db.SysUsers.SingleAsync(user => user.Id == actors.Approver.Id); previous.PersonId = seed.People[0].Id;
        var next = new SysUser { Username = "nuevo-responsable194", Email = "nuevo194@example.invalid", PersonId = seed.People[1].Id };
        var unit = await db.OrganizationUnits.SingleAsync(row => row.Id == seed.Pairs[0].OrganizationUnitId);
        var position = await db.Positions.SingleAsync(row => row.Id == seed.Position.Id);
        unit.ResponsiblePersonId = previous.PersonId; position.ResponsiblePersonId = previous.PersonId;
        db.Add(next);
        if (kind == "Unit") db.Add(new ActionGovernancePolicy { Code = "RESP194", Name = "Responsabilidad de prueba",
            EntityType = nameof(OrganizationUnit), OperationType = ExecutionOperationTypes.UpdateAttributes,
            ExecutionMode = legacyGoverned ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate,
            Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 0 });
        await db.SaveChangesAsync();
        var units = new OrganizationTreeAdministrationService(db, null!, new AccessChangeTaskApplicationService(db, actor), PartialUpdateSqlFixture.Audit(db));
        async Task Save()
        {
            if (kind == "Unit") await units.UpdateAsync("unit", unit.PublicId, (await FormalUnitRequestAsync(db, seed))
                with { ResponsiblePersonId = seed.People[1].PublicId });
            else
            {
                var current = (await Models(db, actor).GetAsync(position.PublicId))!;
                await Models(db, actor).SaveAsync(position.PublicId, PutPositionLaborRoleModelRequest.From(current).ToSaveRequest()
                    with { ResponsiblePersonId = seed.People[1].PublicId });
            }
        }
        await Save();
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.SourceType == "Catalog"));
        await RunAsync(db, task);
        if (kind == "Unit") await units.ApplyModelByInternalTaskIdAsync(task.Id);
        else await Models(db, actor).ApplyProposedModelByInternalTaskIdAsync(task.Id);
        task.Status = "Completed"; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var fact = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync());
        var copies = await db.UserNotifications.Where(copy => copy.NotificationOccurrenceId == fact.Id).ToArrayAsync();
        Assert.Equal(3, copies.Length);
        Assert.Contains("Responsable anterior", copies.Single(copy => copy.RecipientSysUserId == previous.Id).ReceiptReason);
        Assert.Contains("Nuevo responsable", copies.Single(copy => copy.RecipientSysUserId == next.Id).ReceiptReason);
        Assert.Contains("Solicitante", copies.Single(copy => copy.RecipientSysUserId == actors.Requester.Id).ReceiptReason);
        await Save();
        Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Position", false), InlineData("Position", true)]
    [InlineData("Context", false), InlineData("Context", true)]
    [InlineData("ContextSame", false)]
    [InlineData("Unit", false), InlineData("Unit", true)]
    public async Task FormalCatalogMilestonesFollowActualImpactAndTheExactOwners(string kind, bool impact)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup);
        var actors = await ActorsAsync(setup); var actor = new Actor(actors.Requester);
        await using var db = new SataxisDbContext(fixture.Options, actor);
        var requester = await db.SysUsers.SingleAsync(user => user.Id == actors.Requester.Id);
        var owner = await db.SysUsers.SingleAsync(user => user.Id == actors.Approver.Id);
        var unit = await db.OrganizationUnits.SingleAsync(row => row.Id == seed.Pairs[0].OrganizationUnitId);
        var position = await db.Positions.SingleAsync(row => row.Id == seed.Position.Id);
        unit.ResponsiblePersonId = seed.People[0].Id; position.ResponsiblePersonId = kind == "ContextSame" ? seed.People[0].Id : seed.People[1].Id;
        owner.PersonId = seed.People[1].Id;
        var affected = new SysUser { Username = "afectado194", Email = "afectado194@example.invalid", DisplayName = "Persona alcanzada", PersonId = seed.People[2].Id };
        db.Add(affected);
        SysUser? unitOwner = null;
        if (kind == "Position")
        {
            unitOwner = new() { Username = "responsable-unidad194", Email = "unidad194@example.invalid", DisplayName = "Responsable de Unidad", PersonId = seed.People[0].Id };
            db.Add(unitOwner);
        }
        else requester.PersonId = seed.People[0].Id;
        foreach (var item in ModelActionExecutionPolicies.Defaults.Where(row => row.EntityType == nameof(OrganizationUnit)))
            db.Add(new ActionGovernancePolicy { Code = "AVISO194" + item.OperationType, Name = "Aplicación inmediata de prueba",
                EntityType = item.EntityType, OperationType = item.OperationType, ExecutionMode = ActionExecutionModes.Immediate,
                Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 0 });
        await db.SaveChangesAsync();
        if (impact) await AssignAsync(db, seed, 2);
        var tasks = new AccessChangeTaskApplicationService(db, actor);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var contextual = new OrganizationUnitPositionLifecycleService(db, audit, tasks, null!);
        var units = new OrganizationTreeAdministrationService(db, null!, tasks, audit);
        var contextKind = kind.StartsWith("Context", StringComparison.Ordinal);
        var resourceId = kind == "Position" ? seed.Position.PublicId : contextKind ? seed.Pairs[0].PublicId : unit.PublicId;
        if (kind == "Position")
        {
            var current = (await Models(db, actor).GetAsync(seed.Position.PublicId))!;
            await Models(db, actor).SaveAsync(seed.Position.PublicId,
                PutPositionLaborRoleModelRequest.From(current).ToSaveRequest() with { LaborRoleIds = [seed.Roles[1].PublicId], Reason = "Motivo privado 194" });
        }
        else if (contextKind)
            await contextual.SyncLaborRolesAsync(seed.Pairs[0].PublicId, new([seed.Roles[1].PublicId])
                { RowVersion = seed.Pairs[0].RowVersion, OperationReason = "Motivo privado 194" });
        else
            Assert.True((await units.UpdateAsync("unit", unit.PublicId, (await FormalUnitRequestAsync(db, seed, [seed.Roles[1].PublicId]))
                with { ResponsiblePersonId = seed.People[0].PublicId, OperationReason = "Motivo privado 194" })).Status is UseCaseHttpStatus.Ok or UseCaseHttpStatus.Accepted);
        var task = await db.ExecutionQueueItems.SingleOrDefaultAsync();
        if (task is not null)
        {
            Assert.False(await db.NotificationOccurrences.AnyAsync(row => row.SourceType == "Catalog" && row.ResourceId == resourceId));
            await RunAsync(db, task);
            var after = (await db.AccessChangeEntitySnapshots.SingleAsync(row => row.ExecutionQueueItemId == task.Id)).AfterJson;
            async Task Apply()
            {
                if (kind == "Position") await Models(db, actor).ApplyProposedModelByInternalTaskIdAsync(task.Id);
                else if (contextKind) await contextual.ApplyLaborRoleChangeByInternalIdAsync(seed.Pairs[0].Id, after, task.Id);
                else await units.ApplyModelByInternalTaskIdAsync(task.Id);
            }
            await Apply(); await Apply();
            if (impact)
            {
                var start = Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.ResourceId == resourceId).ToArrayAsync());
                Assert.Equal("ProcessStarted", start.Kind);
                var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, EntityType = nameof(Person),
                    EntityId = seed.People[2].Id, ParentExecutionQueueItemId = task.Id, Status = "Running" };
                var access = new AccessRemediationTask { TaskNumber = "COMPARTIDO194", Status = "Running" };
                db.AddRange(child, access); await db.SaveChangesAsync();
                var shared = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution, EntityType = nameof(AccessRemediationTask),
                    EntityId = access.Id, Status = "Running" };
                db.AddRange(shared, new AccessRemediationTaskOrigin { AccessRemediationTaskId = access.Id, ExecutionQueueItemId = child.Id });
                task.Status = "Completed"; task.FinishedAt = DateTimeOffset.UtcNow;
                child.Status = "Completed"; child.FinishedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync();
                Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.ResourceId == resourceId).ToArrayAsync());
                shared.Status = "Completed"; shared.FinishedAt = DateTimeOffset.UtcNow;
                access.Status = "Verified"; access.ExecutedAt = DateTimeOffset.UtcNow; access.VerifiedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync();
                child.FinishedAt = child.FinishedAt.Value.AddMinutes(1); task.Attempts++;
                await db.SaveChangesAsync();
            }
            else { task.Status = "Completed"; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); }
            Assert.False(await db.NotificationOccurrences.AnyAsync(row => row.SourceId == task.PublicId && (row.SourceType == "Model" || row.SourceType == "Execution") && row.Kind == "ProcessResult"));
        }
        var facts = await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.ResourceId == resourceId).OrderBy(row => row.OccurredAt).ToArrayAsync();
        Assert.Equal(impact ? 2 : 1, facts.Length);
        Assert.Equal("ProcessResult", facts[^1].Kind);
        Assert.All(facts, fact => Assert.DoesNotContain("Motivo privado 194", fact.Summary));
        var copies = await db.UserNotifications.Include(row => row.Occurrence).Where(row => row.Occurrence.SourceType == "Catalog" && row.Occurrence.ResourceId == resourceId).ToArrayAsync();
        Assert.Equal(facts.Length * (kind == "ContextSame" ? 1 : 2), copies.Length);
        Assert.All(copies, copy => Assert.Contains(copy.RecipientSysUserId, new[] { requester.Id, owner.Id }));
        Assert.DoesNotContain(copies, copy => copy.RecipientSysUserId == affected.Id || copy.RecipientSysUserId == unitOwner?.Id);
        if (kind != "Position") Assert.All(copies.Where(copy => copy.RecipientSysUserId == requester.Id), copy =>
        { Assert.Contains("Solicitante", copy.ReceiptReason); Assert.Contains("Responsable de Unidad", copy.ReceiptReason); });
        if (kind == "ContextSame") Assert.Contains("Responsable de Posición", Assert.Single(copies).ReceiptReason);
        db.SysUserRoles.RemoveRange(await db.SysUserRoles.Where(row => row.SysUserId == owner.Id).ToArrayAsync()); await db.SaveChangesAsync();
        var center = new UserNotificationCenterService(db, new Actor(owner));
        foreach (var copy in copies.Where(copy => copy.RecipientSysUserId == owner.Id))
        {
            var detail = (await center.DetailAsync(copy.PublicId, default))!;
            Assert.Null(detail.Context); Assert.Empty(detail.Resources ?? []); Assert.False(detail.CanOpenOrigin);
            if (copy.Occurrence.Kind == "ProcessStarted") Assert.Equal("Started", detail.Notification.State!.Code);
        }
    }
}
