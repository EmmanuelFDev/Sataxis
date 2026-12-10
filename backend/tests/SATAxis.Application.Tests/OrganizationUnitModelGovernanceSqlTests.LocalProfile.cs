using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class OrganizationUnitModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AppliedAdditionalRoleAllowsLaborRoleLabelsWhileItsContinuationIsFailed()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db, approvals: false);
        var root = new ExecutionQueueItem
        {
            EntityType = nameof(Person), EntityId = data.Person.Id, OperationType = ExecutionOperationTypes.AssignRelation,
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, Status = ExecutionQueueStatuses.Completed,
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                operationVariant = PersonDefinitionModelCommand.AdditionalRole,
                modelAdmission = new ModelChangeAdmissionEvidence(1,
                    [new(nameof(Person), data.Person.Id, true), new(nameof(LaborRole), data.Role.Id, false)])
            })
        };
        db.Add(root);
        await db.SaveChangesAsync();
        var child = new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = root.Id, EntityType = nameof(Person), EntityId = data.Person.Id,
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation, Status = ExecutionQueueStatuses.Failed
        };
        db.Add(child);
        await db.SaveChangesAsync();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var actor = new LocalModelChangeTestActor(data.Requester);
        var population = new AccessImpactPopulationQuery(db);
        var service = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db), audit,
            new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit), population, null!);
        var role = (await service.GetAsync(data.Role.PublicId))!;
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => EditAsync(role.Code, "Denegado antes de aplicar"));
        db.AccessChangeEntitySnapshots.Add(new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = root.Id, EntityType = nameof(Person), EntityId = data.Person.Id,
            Status = AccessChangeSnapshotStatuses.Applied, AppliedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => EditAsync("CODIGO-NUEVO", "La reserva se mantiene"));
        var result = await EditAsync(role.Code, "Etiqueta revisada");
        Assert.Equal("Etiqueta revisada", result.Name);
        Assert.Equal(ModelChangeRequestStatuses.Applied, result.GovernedTask?.ApplicationStatus);
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
        Assert.Equal(ExecutionQueueStatuses.Failed, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(row => row.Id == child.Id)).Status);

        Task<LaborRoleModelReadModel> EditAsync(string code, string name) => service.SaveAsync(role.Id,
            new(code, name, role.Description, role.Criticality, role.Status,
                role.TechnicalRoles.Select(row => row.Id).ToArray(), role.TechnicalPermissions.Select(row => row.Id).ToArray(), role.RowVersion));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AppliedUnitWithFailedChildAllowsReferencedLabelsButKeepsOtherReservations()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db, approvals: false);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var actor = new LocalModelChangeTestActor(data.Requester);
        AccessChangeTaskApplicationService Submit() => new(db, actor.ForSubmission(), audit: audit);
        var population = new AccessImpactPopulationQuery(db);
        var unit = new OrganizationTreeAdministrationService(db, Lifecycle(db, data), Tasks(db, data), audit);
        await unit.UpdateAsync("unit", data.Unit.PublicId, Request(data, "deactivate"));
        var root = await db.ExecutionQueueItems.SingleAsync();

        async Task<PositionLaborRoleModelReadModel> EditPositionAsync(Guid? responsible = null)
        {
            var service = new PositionLaborRoleModelService(db, audit, Submit(), population, null!);
            var position = (await service.GetAsync(data.Position.PublicId))!;
            return await service.SaveAsync(position.Id, new(position.Code, "Analista revisado", "Descripción revisada",
                position.Criticality, position.Status, position.LaborRoles.Select(role => role.Id).ToArray(),
                position.RowVersion, "Editar la ficha") { ResponsiblePersonId = responsible });
        }

        var pendingConflict = await Assert.ThrowsAsync<InvalidOperationException>(() => EditPositionAsync());
        Assert.Contains("La Posición ya tiene una propuesta", pendingConflict.Message);
        await RunningAsync(db, root);
        await unit.ApplyModelByInternalTaskIdAsync(root.Id);
        root = await db.ExecutionQueueItems.SingleAsync();
        root.Status = ExecutionQueueStatuses.Completed;
        var child = new ExecutionQueueItem
        {
            ParentExecutionQueueItemId = root.Id, JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = data.Person.Id, Status = ExecutionQueueStatuses.Failed, PayloadJson = "{}"
        };
        db.Add(child);
        await db.SaveChangesAsync();

        var relationshipConflict = await Assert.ThrowsAsync<ResourceVersionConflictException>(() => EditPositionAsync(data.Person.PublicId));
        Assert.Equal(ModelChangeAdmissionGuard.ConflictMessage, relationshipConflict.Message);
        var edited = await EditPositionAsync();
        Assert.Equal(ModelChangeRequestStatuses.Applied, edited.GovernedTask?.ApplicationStatus);
        Assert.Equal("Analista revisado", edited.Name);
        Assert.Equal("Descripción revisada", edited.Description);

        var service = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db), audit, Submit(), population, null!);
        var role = (await service.GetAsync(data.Role.PublicId))!;
        var renamedRole = await service.SaveAsync(role.Id, new(role.Code, "Rol revisado", role.Description, role.Criticality, role.Status,
            role.TechnicalRoles.Select(row => row.Id).ToArray(), role.TechnicalPermissions.Select(row => row.Id).ToArray(), role.RowVersion));
        Assert.Equal(ModelChangeRequestStatuses.Applied, renamedRole.GovernedTask?.ApplicationStatus);
        Assert.Equal("Rol revisado", renamedRole.Name);
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
        Assert.Equal(ExecutionQueueStatuses.Failed, await db.ExecutionQueueItems.Where(x => x.Id == child.Id).Select(x => x.Status).SingleAsync());
        Assert.Single(await db.OrganizationUnitPositionLaborRoles.AsNoTracking().ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IndependentUnitRenameAndResponsibleProposalsCanBothApplyWithoutWorker()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var actor = new LocalModelChangeTestActor(data.Requester);
        OrganizationTreeAdministrationService Model() => new(db, Lifecycle(db, data),
            new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit), audit);
        var first = Assert.IsType<OrganizationUnitSaveResponse>((await Model().UpdateAsync("unit", data.Unit.PublicId, Request(data, "name"))).Value);
        var second = Assert.IsType<OrganizationUnitSaveResponse>((await Model().UpdateAsync("unit", data.Unit.PublicId, Request(data, "responsible"))).Value);
        var approvals = new AccessChangeTaskApplicationService(db, new Actor(data.Approver), audit: audit);

        foreach (var result in new[] { second, first })
        {
            var pending = Assert.IsType<AccessChangeTaskDto>(result.GovernedTask);
            Assert.Equal(ModelChangeRequestStatuses.PendingApproval, pending.ApplicationStatus);
            var flow = await db.ApprovalWorkflows.SingleAsync(row => row.SourceId == pending.Id);
            var vote = await approvals.ApproveAsync(pending.Id, new("Aprobado", flow.PublicId));
            Assert.Equal(ModelChangeRequestStatuses.Applied, Assert.IsType<AccessChangeTaskDto>(vote.Value).ApplicationStatus);
        }
        var unit = await db.OrganizationUnits.AsNoTracking().SingleAsync(row => row.Id == data.Unit.Id);
        Assert.Equal("Nuevo", unit.Name);
        Assert.Equal(data.Person.Id, unit.ResponsiblePersonId);
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PositionAndLaborRoleProfilesApplyWithoutChangingTheirAccessComposition()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db, approvals: false);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var actor = new LocalModelChangeTestActor(data.Requester);
        AccessChangeTaskApplicationService Tasks() => new(db, actor.ForSubmission(), audit: audit);
        var population = new AccessImpactPopulationQuery(db);
        var model = new PositionLaborRoleModelService(db, audit, Tasks(), population, null!);
        var current = (await model.GetAsync(data.Position.PublicId))!;
        var update = new SavePositionLaborRoleModelRequest("POS-NUEVA", current.Name, current.Description,
            "High", current.Status, current.LaborRoles.Select(role => role.Id).ToArray(),
            current.RowVersion, "Cambiar responsable") { ResponsiblePersonId = data.Person.PublicId };
        var result = await model.SaveAsync(data.Position.PublicId, update);
        Assert.Equal(ModelChangeRequestStatuses.Applied, result.GovernedTask?.ApplicationStatus);
        Assert.Equal(data.Person.PublicId, result.ResponsiblePersonId);
        Assert.Equal("POS-NUEVA", result.Code);
        Assert.Equal("High", result.Criticality);
        var roles = new LaborRoleModelService(db, new TechnicalAccessCatalogService(db), audit, Tasks(), population, null!);
        var roleModel = (await roles.GetAsync(data.Role.PublicId))!;
        var roleUpdate = await roles.SaveAsync(data.Role.PublicId, new("ROL-NUEVO", roleModel.Name, roleModel.Description, "High",
            roleModel.Status, roleModel.TechnicalRoles.Select(role => role.Id).ToArray(),
            roleModel.TechnicalPermissions.Select(permission => permission.Id).ToArray(), roleModel.RowVersion, "Cambiar perfil"));
        Assert.Equal(ModelChangeRequestStatuses.Applied, roleUpdate.GovernedTask?.ApplicationStatus);
        Assert.Equal("ROL-NUEVO", roleUpdate.Code);
        Assert.Equal("High", roleUpdate.Criticality);
        var positionNotice = await db.NotificationOccurrences.AsNoTracking().SingleAsync(row =>
            row.EventKey == CatalogModelNotice.Key(result.GovernedTask!.Id));
        var positionChanges = NotificationCatalogContext.Read(positionNotice.ContextJson)!.Changes;
        Assert.Contains(positionChanges, value => value.Field == "Responsable");
        Assert.Contains(positionChanges, value => value.Field == "Código" && value.After == "POS-NUEVA");
        Assert.DoesNotContain(positionChanges, value => value.Field is "Nombre" or "Estado" or "Roles Laborales");
        var roleNotice = await db.NotificationOccurrences.AsNoTracking().SingleAsync(row =>
            row.EventKey == CatalogModelNotice.Key(roleUpdate.GovernedTask!.Id));
        var roleChanges = NotificationCatalogContext.Read(roleNotice.ContextJson)!.Changes;
        Assert.Contains(roleChanges, value => value.Field == "Código" && value.After == "ROL-NUEVO");
        Assert.DoesNotContain(roleChanges, value => value.Field is "Nombre" or "Estado" or "Roles Técnicos" or "Permisos Técnicos");
        Assert.Single(await db.OrganizationUnitPositionLaborRoles.AsNoTracking().ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnitProfileAppliesThroughApiAfterApprovalWithoutChangingPositionComposition()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, new LocalModelChangeTestActor(data.Requester).ForSubmission(), audit: audit);
        var model = new OrganizationTreeAdministrationService(db, Lifecycle(db, data), tasks, audit);
        var command = Request(data, "responsible") with { Name = "Contabilidad" };
        var result = Assert.IsType<OrganizationUnitSaveResponse>((await model.UpdateAsync("unit", data.Unit.PublicId, command)).Value);
        var task = Assert.IsType<AccessChangeTaskDto>(result.GovernedTask);
        Assert.False(result.Saved);
        Assert.Equal(ModelChangeRequestStatuses.PendingApproval, task.ApplicationStatus);
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
        Assert.Equal("Original", (await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == data.Unit.Id)).Name);

        var approver = new AccessChangeTaskApplicationService(db, new Actor(data.Approver), audit: audit);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.Id);
        var approved = Assert.IsType<AccessChangeTaskDto>((await approver.ApproveAsync(task.Id, new("Revisado", flow.PublicId))).Value);
        Assert.Equal(ModelChangeRequestStatuses.Applied, approved.ApplicationStatus);
        var effective = await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == data.Unit.Id);
        Assert.Equal("Contabilidad", effective.Name);
        Assert.Equal(data.Person.Id, effective.ResponsiblePersonId);
        Assert.Equal(data.Pair.PublicId, (await db.OrganizationUnitPositions.AsNoTracking().SingleAsync()).PublicId);
        Assert.Equal(data.Role.Id, (await db.OrganizationUnitPositionLaborRoles.AsNoTracking().SingleAsync()).LaborRoleId);
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovingUnitAndChangingUnitTypeDoesNotEnqueueWorkOrChangePositionComposition()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db, approvals: false);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var tasks = new AccessChangeTaskApplicationService(db, new LocalModelChangeTestActor(data.Requester).ForSubmission(), audit: audit);
        var model = new OrganizationTreeAdministrationService(db, Lifecycle(db, data), tasks, audit);
        var command = Request(data, "move") with { OrganizationUnitTypeId = data.OtherType.PublicId };
        var result = Assert.IsType<OrganizationUnitSaveResponse>((await model.UpdateAsync("unit", data.Unit.PublicId, command)).Value);
        Assert.True(result.Saved);
        Assert.Equal(ModelChangeRequestStatuses.Applied, result.GovernedTask?.ApplicationStatus);
        var effective = await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == data.Unit.Id);
        Assert.Equal(data.Parent.Id, effective.ParentOrganizationUnitId);
        Assert.Equal(data.OtherType.Id, effective.OrganizationUnitTypeId);
        Assert.Equal(data.Pair.PublicId, (await db.OrganizationUnitPositions.AsNoTracking().SingleAsync()).PublicId);
        var notice = await db.NotificationOccurrences.AsNoTracking().SingleAsync(row =>
            row.EventKey == CatalogModelNotice.Key(result.GovernedTask!.Id));
        var changes = NotificationCatalogContext.Read(notice.ContextJson)!.Changes;
        Assert.Contains(changes, value => value.Field == "Unidad superior" && value.After.Contains(data.Parent.Name));
        Assert.Contains(changes, value => value.Field == "Tipo de Unidad Organizativa" && value.After.Contains(data.OtherType.Name));
        Assert.DoesNotContain(changes, value => value.Field is "Posiciones" or "Estado");
        Assert.Empty(await db.ExecutionQueueItems.AsNoTracking().ToArrayAsync());
    }
}
