using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ImmediatePolicyAdministrationIsAuditedAndReassignsPendingModelApprovals()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, _, _) = await SeedAsync(db);
        var replacement = new SysUser { Username = "segundo", Email = "segundo@example.invalid", DisplayName = "Segundo aprobador", IsActive = true };
        var first = new Person { EmployeeNumber = "PRIMERO", FirstName = "Primera", LastName = "Identidad" };
        var second = new Person { EmployeeNumber = "SEGUNDO", FirstName = "Segunda", LastName = "Identidad" };
        db.AddRange(replacement, first, second); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = replacement.Id, SysRoleId = (await db.SysRoles.SingleAsync()).Id }); await db.SaveChangesAsync();
        var service = Tasks(db, requester);
        var policy = await service.CreateActionGovernancePolicyAsync(new("BORRAR_PERSONA", "Baja de Identidad", nameof(Person),
            ExecutionOperationTypes.Delete, ActionExecutionModes.Governed, 1, ApprovalLevels: [new() { UserId = approver.PublicId }]));
        Assert.Equal(GovernancePolicyStatuses.Inactive, policy.Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        await service.ActivateActionGovernancePolicyAsync(policy.Id);
        async Task<ExecutionQueueItem> Prepare(Person person)
        {
            var result = await service.PrepareEntityAsync(new(nameof(Person), person.Id, ExecutionQueueTypes.FormalOrganizationLifecycle,
                ExecutionOperationTypes.Delete, "Baja de prueba", "Revisar", "{\"isDeleted\":false}", "{\"isDeleted\":true}", []));
            Assert.True(result.Status == UseCaseHttpStatus.Created, System.Text.Json.JsonSerializer.Serialize(result.Value));
            return await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person) && x.EntityId == person.Id);
        }
        var firstTask = await Prepare(first);
        var entity = await db.ActionGovernancePolicies.SingleAsync(x => x.PublicId == policy.Id);
        var updated = await service.UpdateActionGovernancePolicyAsync(policy.Id, new()
        {
            RowVersion = entity.RowVersion, Code = entity.Code, Name = "Otro aprobador", EntityType = entity.EntityType,
            OperationType = entity.OperationType, ExecutionMode = entity.ExecutionMode, Status = entity.Status,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = replacement.PublicId }]
        });
        Assert.Equal(UseCaseHttpStatus.Ok, updated.Status);
        var secondTask = await Prepare(second);
        Assert.Equal(replacement.PublicId, (await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == firstTask.PublicId)).Levels[0].UserId);
        Assert.Equal(replacement.PublicId, (await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == secondTask.PublicId)).Levels[0].UserId);
        await Assert.ThrowsAsync<GovernancePolicyChangeBlockedException>(() => service.DeleteActionGovernancePolicyAsync(policy.Id));
        await ApproveAllAsync(db, replacement, firstTask);
        await ApproveAllAsync(db, replacement, secondTask);
        await service.DeleteActionGovernancePolicyAsync(policy.Id);
        await using var verify = fixture.CreateContext();
        Assert.True((await verify.ActionGovernancePolicies.IgnoreQueryFilters().SingleAsync(x => x.PublicId == policy.Id)).IsDeleted);
        Assert.Equal(2, await verify.ExecutionQueueItems.CountAsync());
        Assert.Equal(4, await verify.AuditLogs.CountAsync(x => x.TargetEntityPublicId == policy.Id && x.TargetEntityType == nameof(ActionGovernancePolicy)));
        Assert.False(await verify.AuditLogs.AnyAsync(x => x.TargetEntityPublicId == policy.Id && x.Action == "Deactivate"));
        Assert.Equal(2, await verify.ApprovalWorkflows.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PolicyCreationAndDeletionRollBackWhenTheirAuditCannotBeWritten()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _, _, _) = await SeedAsync(db);
        var failing = new CallbackAudit((_, _) => throw new InvalidOperationException("Fallo de auditoría simulado."));
        var model = new AccessChangeTaskApplicationService(db, new Actor(requester), audit: failing);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.CreateActionGovernancePolicyAsync(new("FALLA", "Falla", nameof(Person), "Delete", "Governed", 0)));
        var crud = new CrudService<AccessGovernancePolicy>(db, failing);
        var access = new AccessGovernancePolicyService(db, crud, audit: failing);
        await Assert.ThrowsAsync<InvalidOperationException>(() => access.CreateAsync(new() { Code = "FALLA", Name = "Falla", AppliesToGrant = true }));
        await using (var verify = fixture.CreateContext())
        {
            Assert.False(await verify.ActionGovernancePolicies.IgnoreQueryFilters().AnyAsync(x => x.Code == "FALLA"));
            Assert.Empty(await verify.AccessGovernancePolicies.ToArrayAsync());
        }
        var policy = await Tasks(db, requester).CreateActionGovernancePolicyAsync(new("CONSERVAR", "Conservar", nameof(Person), "Delete", "Governed", 0));
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.DeleteActionGovernancePolicyAsync(policy.Id));
        await using var final = fixture.CreateContext();
        Assert.False((await final.ActionGovernancePolicies.IgnoreQueryFilters().SingleAsync(x => x.PublicId == policy.Id)).IsDeleted);
        Assert.Empty(await final.ExecutionQueueItems.ToArrayAsync());
    }
}
