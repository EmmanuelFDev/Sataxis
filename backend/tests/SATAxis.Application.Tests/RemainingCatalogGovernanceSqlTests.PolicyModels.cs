using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    private static GovernancePolicyModelService PolicyModels(SataxisDbContext db, SysUser requester, IAuditWriter? writer = null)
    {
        var audit = writer ?? PartialUpdateSqlFixture.Audit(db);
        var access = new AccessGovernancePolicyService(db, new CrudService<AccessGovernancePolicy>(db, audit), audit: audit);
        return new(db, Tasks(db, requester), access, access, audit);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(nameof(ActionGovernancePolicy), false)]
    [InlineData(nameof(ActionGovernancePolicy), true)]
    [InlineData(nameof(AccessGovernancePolicy), false)]
    [InlineData(nameof(AccessGovernancePolicy), true)]
    public async Task PolicyAuditFailureRollsBackTheDefinitionReservationAndApproval(string entityType, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, role, _) = await SeedAsync(db);
        if (governed)
        {
            db.ActionGovernancePolicies.Add(new() { Code = "ADMIN-ALTA", Name = "Aprobar alta",
                EntityType = entityType, OperationType = "Create", ExecutionMode = "Governed", Status = "Active",
                RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
            await db.SaveChangesAsync();
        }
        var models = PolicyModels(db, requester, new PolicyAuditFailure());
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => entityType == nameof(ActionGovernancePolicy)
            ? models.CreateActionAsync(new("NO-PERSISTIR", "Alta no confirmada", nameof(Person), "Delete", "Governed", 0)
                { OperationReason = "Motivo de prueba" })
            : models.CreateAccessAsync(new("NO-PERSISTIR", "Alta no confirmada", 1, false, true, true, "", null, null, "", "", role.PublicId,
                null, "Inactive", ApprovalLevels: [new() { UserId = approver.PublicId }]) { OperationReason = "Motivo de prueba" }));
        Assert.Equal("No se pudo auditar la política de prueba.", failure.Message);
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.ActionGovernancePolicies.IgnoreQueryFilters().AnyAsync(x => x.Code == "NO-PERSISTIR"));
        Assert.False(await verify.AccessGovernancePolicies.IgnoreQueryFilters().AnyAsync(x => x.Code == "NO-PERSISTIR"));
        Assert.Empty(await verify.ExecutionQueueItems.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await verify.AccessChangeEntitySnapshots.IgnoreQueryFilters().ToArrayAsync());
        Assert.Empty(await verify.ApprovalWorkflows.ToArrayAsync());
    }

    private sealed class PolicyAuditFailure : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("No se pudo auditar la política de prueba.");
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(nameof(ActionGovernancePolicy))]
    [InlineData(nameof(AccessGovernancePolicy))]
    public async Task CancelledPolicyCreationRemainsInertAndResubmissionStillRequiresCreateApproval(string entityType)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, role, _) = await SeedAsync(db);
        db.ActionGovernancePolicies.Add(new() { Code = "GOBERNAR-ALTA", Name = "Aprobar alta de política",
            EntityType = entityType, OperationType = "Create", ExecutionMode = "Governed", Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        var models = PolicyModels(db, requester);
        var initial = entityType == nameof(ActionGovernancePolicy)
            ? await models.CreateActionAsync(new("RESERVA-CM", "Alta original", nameof(Person), "Delete", "Governed", 0)
                { OperationReason = "Proponer alta" })
            : await models.CreateAccessAsync(new("RESERVA-PA", "Alta original", 1, false, true, true, "", null, null, "", "", role.PublicId,
                null, "Inactive", ApprovalLevels: [new() { UserId = approver.PublicId }]) { OperationReason = "Proponer alta" });
        Assert.Equal(UseCaseHttpStatus.Ok, initial.Status);
        var id = initial.Value is ActionGovernancePolicyDto cm ? cm.Id : Assert.IsType<AccessGovernancePolicyResponse>(initial.Value).Id;
        var receipt = initial.Value is ActionGovernancePolicyDto action ? action.GovernedTask : ((AccessGovernancePolicyResponse)initial.Value!).GovernedTask;
        var cancelled = await Tasks(db, requester).RevertAsync(receipt!.Id, "Cancelar la primera propuesta", default);
        Assert.True((int)cancelled.Status < 400, JsonSerializer.Serialize(cancelled.Value));
        IGovernedEntityStateResolver state = entityType == nameof(ActionGovernancePolicy)
            ? new GovernancePolicyStateResolver<ActionGovernancePolicy>(db) : new GovernancePolicyStateResolver<AccessGovernancePolicy>(db);
        Assert.True((await state.GetAsync(id)).CreationPending);
        UseCaseResponse replacement;
        if (entityType == nameof(ActionGovernancePolicy))
        {
            var entity = await db.ActionGovernancePolicies.SingleAsync(x => x.PublicId == id);
            Assert.Equal("Inactive", entity.Status);
            replacement = await models.UpdateActionAsync(id, new() { RowVersion = entity.RowVersion,
                Code = entity.Code, Name = "Alta revisada", EntityType = entity.EntityType, OperationType = entity.OperationType,
                ExecutionMode = entity.ExecutionMode, RequiredApprovalCount = 0, Status = "Active", OperationReason = "Reproponer alta" });
        }
        else
        {
            var entity = await db.AccessGovernancePolicies.SingleAsync(x => x.PublicId == id);
            Assert.Equal("Inactive", entity.Status);
            var request = new PutAccessGovernancePolicyRequest { RowVersion = entity.RowVersion,
                Code = entity.Code, Name = "Alta revisada", Status = "Active", OperationReason = "Reproponer alta",
                RequiredApprovalCount = entity.RequiredApprovalCount, ApprovalLevels = entity.ApprovalLevels.ToList(),
                AppliesToGrant = entity.AppliesToGrant, AppliesToRevoke = entity.AppliesToRevoke,
                RequiresEvidence = entity.RequiresEvidence, TechnicalRoleId = role.PublicId };
            replacement = await models.UpdateAccessAsync(id, request);
        }
        Assert.Equal(UseCaseHttpStatus.Ok, replacement.Status);
        var newReceipt = replacement.Value is ActionGovernancePolicyDto value ? value.GovernedTask : ((AccessGovernancePolicyResponse)replacement.Value!).GovernedTask;
        var task = await TaskAsync(db, newReceipt!);
        Assert.Equal("Create", task.OperationType);
        await Assert.ThrowsAsync<InvalidOperationException>(() => models.ApplyByInternalTaskIdAsync(task.Id));
        await ApproveAllAsync(db, approver, task); await ApplyAsync(db, requester, task); await CompleteAsync(db, task);
        Assert.False((await state.GetAsync(id)).CreationPending);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(nameof(ActionGovernancePolicy))]
    [InlineData(nameof(AccessGovernancePolicy))]
    public async Task PolicyCrudUsesItsOwnFrozenGovernanceAndNeverSubstitutesDeactivationForDeletion(string entityType)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, role, _) = await SeedAsync(db);
        foreach (var operation in new[] { "Create", "UpdateAttributes", "Activate", "Deactivate", "Delete" })
            db.ActionGovernancePolicies.Add(new() { Code = "ADMIN-" + operation, Name = "Gobierno " + operation,
                EntityType = entityType, OperationType = operation, ExecutionMode = "Governed", Status = "Active",
                RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }] });
        await db.SaveChangesAsync();
        var model = PolicyModels(db, requester);
        var creation = entityType == nameof(ActionGovernancePolicy)
            ? await model.CreateActionAsync(new("NUEVA-CM", "Definición original", nameof(Person), "Delete", "Governed", 0, "Inactive")
                { OperationReason = "Alta pedida por una persona" })
            : await model.CreateAccessAsync(new("NUEVA-PA", "Definición original", 1, false, true, true, "", null, null, "", "", role.PublicId,
                null, "Inactive", ApprovalLevels: [new() { UserId = approver.PublicId }]) { OperationReason = "Alta pedida por una persona" });
        Assert.Equal(UseCaseHttpStatus.Ok, creation.Status);
        var created = creation.Value is ActionGovernancePolicyDto cm ? cm.Id : Assert.IsType<AccessGovernancePolicyResponse>(creation.Value).Id;
        var receipt = creation.Value is ActionGovernancePolicyDto action ? action.GovernedTask : ((AccessGovernancePolicyResponse)creation.Value!).GovernedTask;
        Assert.NotNull(receipt);
        async Task<string> Status() => entityType == nameof(ActionGovernancePolicy)
            ? await db.ActionGovernancePolicies.Where(x => x.PublicId == created).Select(x => x.Status).SingleAsync()
            : await db.AccessGovernancePolicies.Where(x => x.PublicId == created).Select(x => x.Status).SingleAsync();
        Assert.Equal("Inactive", await Status());
        IGovernedEntityStateResolver stateReader = entityType == nameof(ActionGovernancePolicy)
            ? new GovernancePolicyStateResolver<ActionGovernancePolicy>(db) : new GovernancePolicyStateResolver<AccessGovernancePolicy>(db);
        Assert.True((await stateReader.GetAsync(created)).CreationPending);
        var task = await TaskAsync(db, receipt!);
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyByInternalTaskIdAsync(task.Id));
        await ApproveAllAsync(db, approver, task); await ApplyAsync(db, requester, task);
        var audits = await db.AuditLogs.CountAsync(x => x.TargetEntityPublicId == created);
        await model.ApplyByInternalTaskIdAsync(task.Id); // reintento del mismo checkpoint, sin duplicar auditoría
        Assert.Equal(audits, await db.AuditLogs.CountAsync(x => x.TargetEntityPublicId == created));
        await CompleteAsync(db, task);
        Assert.Equal("Inactive", await Status());
        Assert.False((await stateReader.GetAsync(created)).CreationPending);

        async Task<UseCaseResponse> Patch(object changes, string reason)
        {
            var version = entityType == nameof(ActionGovernancePolicy)
                ? await db.ActionGovernancePolicies.Where(x => x.PublicId == created).Select(x => x.RowVersion).SingleAsync()
                : await db.AccessGovernancePolicies.Where(x => x.PublicId == created).Select(x => x.RowVersion).SingleAsync();
            var payload = JsonSerializer.SerializeToElement(new { rowVersion = version, changes, operationReason = reason });
            return entityType == nameof(ActionGovernancePolicy) ? await model.PatchActionAsync(created, payload) : await model.PatchAccessAsync(created, payload);
        }
        async Task ApplyProposal(UseCaseResponse result, string operation)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            var proposal = result.Value is ActionGovernancePolicyDto value ? value.GovernedTask : ((AccessGovernancePolicyResponse)result.Value!).GovernedTask;
            Assert.NotNull(proposal);
            var queued = await TaskAsync(db, proposal!);
            using var payload = JsonDocument.Parse(queued.PayloadJson);
            Assert.Equal(new[] { operation }, payload.RootElement.GetProperty("operationTypes").EnumerateArray().Select(x => x.GetString()).ToArray());
            var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queued.Id);
            using (var definition = JsonDocument.Parse(snapshot.AfterJson))
            {
                Assert.False(definition.RootElement.TryGetProperty("operationReason", out _));
                Assert.False(definition.RootElement.TryGetProperty("rowVersion", out _));
            }
            await ApproveAllAsync(db, approver, queued); await ApplyAsync(db, requester, queued); await CompleteAsync(db, queued);
        }
        var edit = await Patch(new { name = "Definición aprobada" }, "Revisar atributos");
        var unchanged = entityType == nameof(ActionGovernancePolicy)
            ? await db.ActionGovernancePolicies.Where(x => x.PublicId == created).Select(x => x.Name).SingleAsync()
            : await db.AccessGovernancePolicies.Where(x => x.PublicId == created).Select(x => x.Name).SingleAsync();
        Assert.Equal("Definición original", unchanged);
        await ApplyProposal(edit, "UpdateAttributes");
        await ApplyProposal(await Patch(new { status = "Active" }, "Activar política revisada"), "Activate");
        Assert.Equal("Active", await Status());
        if (entityType == nameof(AccessGovernancePolicy))
        {
            var activeEdit = await Patch(new { name = "Definición activa revisada" }, "Editar atributos de PA activa");
            var activeReceipt = Assert.IsType<AccessGovernancePolicyResponse>(activeEdit.Value).GovernedTask!;
            var activeTask = await TaskAsync(db, activeReceipt);
            using (var payload = JsonDocument.Parse(activeTask.PayloadJson))
                Assert.DoesNotContain(payload.RootElement.GetProperty("updateIntent").Deserialize<UpdateIntent>()!.ChangedProperties,
                    property => property.Equals("status", StringComparison.OrdinalIgnoreCase));
            await ApplyProposal(activeEdit, "UpdateAttributes");
            Assert.Equal("Inactive", await Status());
            await ApplyProposal(await Patch(new { status = "Active" }, "Activar definición revisada"), "Activate");
        }
        await ApplyProposal(await Patch(new { status = "Inactive" }, "Suspender política"), "Deactivate");
        await ApplyProposal(await Patch(new { status = "Active" }, "Restituir política"), "Activate");

        // Eliminar una política activa usa únicamente Delete. La política Deactivate no interviene.
        var deactivation = await db.ActionGovernancePolicies.SingleAsync(x => x.Code == "ADMIN-Deactivate");
        deactivation.RequiredApprovalCount = 2;
        deactivation.ApprovalLevels = [new() { UserId = approver.PublicId }, new() { UserId = requester.PublicId }];
        await db.SaveChangesAsync();
        var deletion = await model.DeleteAsync(entityType, created, "Retirar política activa");
        var deleteReceipt = Assert.IsType<AccessChangeTaskDto>(deletion.Value);
        var deleteTask = await TaskAsync(db, deleteReceipt);
        var deleteSnapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == deleteTask.Id);
        using (var afterDelete = JsonDocument.Parse(deleteSnapshot.AfterJson))
        {
            Assert.True(afterDelete.RootElement.GetProperty("isDeleted").GetBoolean());
            Assert.Equal("Active", afterDelete.RootElement.GetProperty("status").GetString());
        }
        Assert.Equal("Active", await Status());
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == deleteTask.PublicId && x.IsCurrent).ToArrayAsync();
        Assert.Single(flows); Assert.Single(flows[0].Levels);
        await ApproveAllAsync(db, approver, deleteTask); await ApplyAsync(db, requester, deleteTask);
        await using var verify = fixture.CreateContext();
        Assert.True(entityType == nameof(ActionGovernancePolicy)
            ? (await verify.ActionGovernancePolicies.IgnoreQueryFilters().SingleAsync(x => x.PublicId == created)).IsDeleted
            : (await verify.AccessGovernancePolicies.IgnoreQueryFilters().SingleAsync(x => x.PublicId == created)).IsDeleted);
        var appliedAudit = await verify.AuditLogs.SingleAsync(x => x.TargetEntityPublicId == created && x.Action == "Delete");
        Assert.Equal("Retirar política activa", appliedAudit.Justification);
        Assert.Contains(deleteTask.PublicId.ToString(), appliedAudit.OperationReasonContextJson);
    }
}
