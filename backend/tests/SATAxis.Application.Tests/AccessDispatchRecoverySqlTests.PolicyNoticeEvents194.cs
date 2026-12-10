using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessDispatchRecoverySqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task PolicyReauthorizationEvent194KeepsTheExistingAccessIntentAndItsRequesterSeparateFromTheCatalogFact(bool governed, bool automatic)
        => await VerifyPolicyReauthorizationEvent194Async(governed, automatic, ExecutionOperationTypes.Delete);

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false, "Deactivate"), InlineData(false, true, "Deactivate")]
    [InlineData(true, false, "Deactivate"), InlineData(true, true, "Deactivate")]
    [InlineData(false, false, "UpdateAttributes"), InlineData(false, true, "UpdateAttributes")]
    [InlineData(true, false, "UpdateAttributes"), InlineData(true, true, "UpdateAttributes")]
    public async Task PolicyDefinitionAndStateEvent194ReauthorizeTheSamePendingAccessInBothModes(bool governed, bool automatic, string operation)
        => await VerifyPolicyReauthorizationEvent194Async(governed, automatic, operation);

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task PolicyActivationEvent194KeepsEarlierUnrelatedAccessUnchangedAndItsRequesterSeparate(bool governed, bool automatic)
        => await VerifyPolicyReauthorizationEvent194Async(governed, automatic, ExecutionOperationTypes.Activate);

    private async Task VerifyPolicyReauthorizationEvent194Async(bool governed, bool automatic, string operation)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var (actor, permission) = await SeedAsync(setup);
        var originalRequester = new SysUser { Username = "solicitante-anterior194", Email = "solicitante-anterior194@example.invalid", IsActive = true };
        var policy = new AccessGovernancePolicy { Code = "PA-PENDIENTE194", Name = "Política con solicitud anterior",
            Status = operation == ExecutionOperationTypes.Activate ? "Inactive" : "Active", TechnicalPermissionId = permission.Id };
        setup.AddRange(originalRequester, policy); await setup.SaveChangesAsync();
        setup.Add(new SysUserRole { SysUserId = originalRequester.Id, SysRoleId = await setup.SysRoles.Select(x => x.Id).SingleAsync() });
        var task = NewTask(permission.Id); task.CreatedBySysUserId = originalRequester.Id; task.IsAutomatic = automatic;
        task.GovernancePolicyIds = operation == ExecutionOperationTypes.Activate ? "" : policy.PublicId.ToString();
        task.WorkerDispatchMetadataJson = WorkerDispatchMetadata.Serialize(WorkerDispatchMetadata.Create(WorkerDispatchGroups.TechnicalAccessChange,
            automatic ? WorkerDispatchModes.AutomaticAfterApproval : WorkerDispatchModes.Manual,
            automatic ? WorkerDispatchStatuses.Blocked : WorkerDispatchStatuses.WaitingManual,
            "Solicitud anterior a la edición de la política", policy.Name, 0, 0));
        setup.Add(task); await setup.SaveChangesAsync();
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(AccessGovernancePolicy));
        foreach (var cm in await setup.ActionGovernancePolicies.Where(x => x.EntityType == nameof(AccessGovernancePolicy)).ToArrayAsync())
            cm.ExecutionMode = governed ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;
        await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, actor); var audit = PartialUpdateSqlFixture.Audit(db);
        var queue = new ExecutionQueueService(db, actor, audit); var actions = new AccessChangeTaskApplicationService(db, actor, audit: audit);
        var access = new AccessGovernancePolicyService(db, audit: audit, executionQueue: queue);
        var models = new GovernancePolicyModelService(db, actions, access, access, audit);
        var result = operation == ExecutionOperationTypes.Delete
            ? await models.DeleteAsync(nameof(AccessGovernancePolicy), policy.PublicId, "Retirar política y revisar su autorización pendiente")
            : await models.PatchAccessAsync(policy.PublicId, JsonSerializer.SerializeToElement(new
            {
                rowVersion = Convert.ToBase64String(policy.RowVersion), operationReason = "Renovar autorización de la solicitud anterior",
                changes = operation == ExecutionOperationTypes.UpdateAttributes
                    ? new { name = "Política editada e inactiva" } : (object)new { status = operation == ExecutionOperationTypes.Activate ? "Active" : "Inactive" }
            }));
        Assert.True((int)result.Status < 400, JsonSerializer.Serialize(new { operation, governed, result }));
        if (governed)
        {
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
            var root = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(AccessGovernancePolicy));
            root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await models.ApplyByInternalTaskIdAsync(root.Id); await models.ApplyByInternalTaskIdAsync(root.Id);
            await queue.CompleteByInternalIdAsync(root.Id, new(true));
        }
        var final = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == policy.PublicId).ToArrayAsync());
        Assert.Equal("ProcessResult", final.Kind); Assert.Equal("Success", final.Severity);
        Assert.Equal(actor.InternalId, Assert.Single(await db.UserNotifications.Where(x => x.NotificationOccurrenceId == final.Id).ToArrayAsync()).RecipientSysUserId);
        var existing = await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
        Assert.Equal(originalRequester.Id, existing.CreatedBySysUserId); Assert.Null(existing.ExecutedAt); Assert.Null(existing.VerifiedAt);
        // Activar una PA no adopta intenciones anteriores que no dependían de
        // ella. No ejecuta accesos al guardar; conserva el contrato de las
        // autorizaciones ya completas para la misma propuesta.
        var activatesUnrelatedPolicy = operation == ExecutionOperationTypes.Activate;
        Assert.Equal(activatesUnrelatedPolicy ? AccessRemediationStatuses.Approved
            : automatic ? AccessRemediationStatuses.PendingExecution : AccessRemediationStatuses.Created, existing.Status);
        Assert.Empty(existing.GovernancePolicyIds);
        if (activatesUnrelatedPolicy) Assert.Equal(task.WorkerDispatchMetadataJson, existing.WorkerDispatchMetadataJson);
        var work = await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id).ToArrayAsync();
        Assert.Equal(automatic && !activatesUnrelatedPolicy ? 1 : 0, work.Length);
        if (automatic && !activatesUnrelatedPolicy)
        {
            Assert.Equal(ExecutionQueueTypes.AccessRemediationExecution, work[0].JobType);
            Assert.Null(work[0].ParentExecutionQueueItemId); Assert.Null(work[0].StartedAt); Assert.Equal(0, work[0].Attempts);
        }
        Assert.Empty(await db.AccessRemediationTaskOrigins.Where(x => x.AccessRemediationTaskId == task.Id).ToArrayAsync());
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessStarted" || x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
        var storedPolicy = await db.AccessGovernancePolicies.IgnoreQueryFilters().SingleAsync(x => x.Id == policy.Id);
        Assert.Equal(operation == ExecutionOperationTypes.Delete, storedPolicy.IsDeleted);
        if (operation != ExecutionOperationTypes.Delete) Assert.Equal(operation == ExecutionOperationTypes.Activate ? "Active" : "Inactive", storedPolicy.Status);
    }
}
