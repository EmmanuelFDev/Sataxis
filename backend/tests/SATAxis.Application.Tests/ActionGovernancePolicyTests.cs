using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ActionGovernancePolicyTests
{
    [Fact]
    public async Task MultipleOperationsShareOnePolicyAndReleaseTheirScopesWhenDeleted()
    {
        await using var db = CreateDatabase();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser(), audit: PartialUpdateSqlFixture.Audit(db));
        var input = new SaveActionGovernancePolicyRequest("POSITION_MULTI", "Cambios en posición", nameof(Position),
            "", ActionExecutionModes.Governed, 0, GovernancePolicyStatuses.Active)
        {
            OperationTypes = [ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Activate]
        };
        var policy = await service.CreateActionGovernancePolicyAsync(input);
        Assert.Equal(new[] { ExecutionOperationTypes.Activate, ExecutionOperationTypes.UpdateAttributes }, policy.OperationTypes);
        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateActionGovernancePolicyAsync(input with
        {
            Code = "POSITION_OVERLAP", OperationTypes = [ExecutionOperationTypes.UpdateAttributes]
        }));
        Assert.Contains(ExecutionOperationTypes.UpdateAttributes, duplicate.Message);
        Assert.Equal(1, await db.ActionGovernancePolicies.CountAsync());
        foreach (var operation in policy.OperationTypes)
            Assert.Equal(policy.Id, (await ActionGovernancePolicyResolver.ResolveAsync(db, nameof(Position), operation, default)).PolicyId);
        Assert.Null((await ActionGovernancePolicyResolver.ResolveAsync(db, nameof(Position), ExecutionOperationTypes.Create, default)).PolicyId);

        await service.DeleteActionGovernancePolicyAsync(policy.Id);
        var replacement = await service.CreateActionGovernancePolicyAsync(input with { Code = "POSITION_NEW" });
        Assert.NotEqual(policy.Id, replacement.Id);
        Assert.Equal(replacement.Id, (await ActionGovernancePolicyResolver.ResolveAsync(db, nameof(Position),
            ExecutionOperationTypes.UpdateAttributes, default)).PolicyId);

        var retiredId = await db.ActionGovernancePolicies.IgnoreQueryFilters()
            .Where(row => row.PublicId == policy.Id).Select(row => row.Id).SingleAsync();
        await db.HardDeleteAsync<ActionGovernancePolicy>([retiredId]);
        Assert.False(await db.ActionGovernancePolicies.IgnoreQueryFilters().AnyAsync(row => row.Id == retiredId));
        Assert.False(await db.ActionGovernancePolicyOperations.IgnoreQueryFilters().AnyAsync(row => row.PolicyId == retiredId));
    }

    [Fact]
    public async Task GeneralReasonModeRequiresAndAuditsReasonToAdministerCmOrPaPolicies()
    {
        await using var db = CreateDatabase();
        db.SystemParameters.Add(new SystemParameter { Key = GovernanceParameterKeys.OperationReasonMode, Value = "Required" });
        await db.SaveChangesAsync();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var model = new AccessChangeTaskApplicationService(db, new CurrentSysUser(), audit: audit);
        var request = new SaveActionGovernancePolicyRequest("PERSON_DELETE_DIRECT", "Eliminar Persona",
            nameof(Person), ExecutionOperationTypes.Delete, ActionExecutionModes.Governed, 0);
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() =>
            model.CreateActionGovernancePolicyAsync(request));
        var cm = await model.CreateActionGovernancePolicyAsync(request with { OperationReason = "Revisar reglas de gobierno" });
        var access = new AccessGovernancePolicyService(db, new CrudService<AccessGovernancePolicy>(db, audit), audit: audit);
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => access.CreateAsync(new AccessGovernancePolicy
        {
            Code = "ACCESS_REJECTED", Name = "Sin Motivo", AppliesToGrant = true
        }));
        var pa = await access.CreateAsync(new AccessGovernancePolicy
        {
            Code = "ACCESS_DIRECT", Name = "Aprobar acceso", AppliesToGrant = true
        }, operationReason: "Revisar reglas de gobierno");

        Assert.NotEqual(Guid.Empty, cm.Id);
        Assert.NotEqual(Guid.Empty, pa.PublicId);
        var events = await db.AuditLogs.Where(row => row.TargetEntityPublicId == cm.Id
            || row.TargetEntityPublicId == pa.PublicId).ToArrayAsync();
        Assert.Equal(2, events.Length);
        Assert.All(events, row => Assert.Equal("Revisar reglas de gobierno", row.Justification));
    }

    [Fact]
    public async Task WithdrawingAProposalCannotCancelAnUnrelatedWorkerJob()
    {
        await using var db = CreateDatabase();
        var item = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ReportGeneration, Status = ExecutionQueueStatuses.Queued };
        db.ExecutionQueueItems.Add(item);
        await db.SaveChangesAsync();

        var response = await new AccessChangeTaskApplicationService(db, new CurrentSysUser()).RevertAsync(item.PublicId);

        Assert.Equal(UseCaseHttpStatus.NotFound, response.Status);
        Assert.Equal(ExecutionQueueStatuses.Queued, item.Status);
        Assert.False(item.CancelRequested);
    }

    [Fact]
    public async Task RevertingPendingTaskCapturesItsOwnReasonUnderGeneralMode()
    {
        await using var db = CreateDatabase();
        db.SystemParameters.Add(new SystemParameter { Key = GovernanceParameterKeys.OperationReasonMode, Value = "Required" });
        var task = new ExecutionQueueItem
        {
            QueueName = "iam-access", JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(Person), Status = ExecutionQueueStatuses.Paused, PayloadJson = "{}"
        };
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser(), audit: PartialUpdateSqlFixture.Audit(db));

        Assert.Equal(UseCaseHttpStatus.BadRequest, (await service.RevertAsync(task.PublicId)).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.RevertAsync(task.PublicId, "A", default)).Status);
        Assert.Equal("A", task.CancelReason);
        Assert.Equal("A", (await db.AuditLogs.SingleAsync()).Justification);
    }

    [Fact]
    public void ActionCatalogHasExpectedUniqueEntityOperationDefinitions()
    {
        Assert.Equal(260, ModelActionExecutionPolicies.Defaults.Count);
        foreach (var entity in new[] { nameof(ActionGovernancePolicy), nameof(AccessGovernancePolicy) })
            foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
                         ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate, ExecutionOperationTypes.Delete })
                Assert.Contains(ModelActionExecutionPolicies.Defaults, x => x.EntityType == entity && x.OperationType == operation);
        foreach (var entity in new[] { nameof(Connector), nameof(TechnicalConnection) })
            foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate })
                Assert.Contains(ModelActionExecutionPolicies.Defaults, x => x.EntityType == entity && x.OperationType == operation);
        Assert.Contains(ModelActionExecutionPolicies.Defaults, x => x.EntityType == nameof(TechnicalConnection)
            && x.OperationType == ExecutionOperationTypes.RotateCredentials);
        foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
                     ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate, ExecutionOperationTypes.Delete })
            Assert.Contains(ModelActionExecutionPolicies.Defaults, x => x.EntityType == nameof(TechnicalPlatform) && x.OperationType == operation);
        Assert.Contains(ModelActionExecutionPolicies.Defaults, x => x.EntityType == nameof(Company)
            && x.OperationType == ExecutionOperationTypes.Create);
        Assert.Contains(ModelActionExecutionPolicies.Defaults, x => x.EntityType == nameof(Company)
            && x.OperationType == ExecutionOperationTypes.UpdateAttributes);
        Assert.Equal(
            ModelActionExecutionPolicies.Defaults.Count,
            ModelActionExecutionPolicies.Defaults
                .Select(x => $"{x.EntityType}/{x.OperationType}")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count());
    }

    [Theory]
    [InlineData("PersonAgileRoleAssignment", "UpdateAttributes")]
    [InlineData("PersonOrganizationalAssignment", "Move")]
    [InlineData("PersonOrganizationalAssignment", "UpdateAttributes")]
    public void AssignmentPlansAlwaysUseTheGovernedWorker(string entityType, string operation)
    {
        var policy = ModelActionExecutionPolicies.Find(entityType, operation);
        Assert.NotNull(policy);
        Assert.Equal(ActionExecutionModes.Governed, policy.Mode);
        Assert.Equal(new[] { ActionExecutionModes.Governed }, policy.AllowedModes);
    }

    [Fact]
    public void AccessPolicyExceptionChangesAreExplicitConfigurableActions()
    {
        foreach (var operation in new[]
                 {
                     ExecutionOperationTypes.Grant,
                     ExecutionOperationTypes.UpdateAttributes,
                     ExecutionOperationTypes.ExtendValidity,
                     ExecutionOperationTypes.Revoke
                 })
        {
            var action = ModelActionExecutionPolicies.Find(
                ModelActionExecutionPolicies.AccessPolicyExceptionEntityType,
                operation);

            Assert.NotNull(action);
            Assert.Equal(ActionExecutionModes.Governed, action!.Mode);
            Assert.Equal(0, action.RequiredApprovalCount);
            Assert.Equal(ActionExecutionModes.All, action.AllowedModes);
        }
    }

    [Fact]
    public void MatrixPublicationPreservesItsExistingHumanApprovalAsAnExplicitDefaultPolicy()
    {
        var action = ModelActionExecutionPolicies.Find(
            ModelActionExecutionPolicies.SecurityMatrixEntityType,
            ExecutionOperationTypes.PublishVersion);

        Assert.NotNull(action);
        Assert.Equal(ActionExecutionModes.Governed, action!.Mode);
        Assert.Equal(1, action.RequiredApprovalCount);
        Assert.Equal(ActionExecutionModes.All, action.AllowedModes);
    }

    [Fact]
    public async Task TaskListExposesStoredExecutionDatesWithoutInventingMissingDates()
    {
        // Valida la proyección del contrato; no acredita traducción SQL ni restricciones relacionales.
        await using var db = CreateDatabase();
        var start = DateTimeOffset.Parse("2026-09-13T06:01:22Z");
        var finish = DateTimeOffset.Parse("2026-09-13T06:02:33Z");
        var completed = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            EntityType = nameof(LaborRole),
            Status = ExecutionQueueStatuses.Completed,
            StartedAt = start,
            FinishedAt = finish
        };
        var queued = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            EntityType = nameof(LaborRole),
            Status = ExecutionQueueStatuses.Queued
        };
        db.AddRange(completed, queued);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());
        var result = await service.ListAsync(1, 20, null, null);
        var completedDto = Assert.Single(result.Items, x => x.Id == completed.PublicId);
        Assert.Equal(start, completedDto.StartedAt);
        Assert.Equal(finish, completedDto.FinishedAt);
        var queuedDto = Assert.Single(result.Items, x => x.Id == queued.PublicId);
        Assert.Null(queuedDto.StartedAt);
        Assert.Null(queuedDto.FinishedAt);
    }

    [Fact]
    public async Task TaskListFiltersPausedTasksByCanonicalSnapshotLifecycleStatus()
    {
        await using var db = CreateDatabase();
        var pendingApproval = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            EntityType = nameof(LaborRole),
            Status = ExecutionQueueStatuses.Paused,
            ResultJson = "{\"approved\":false}"
        };
        var pendingExecution = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            EntityType = nameof(LaborRole),
            Status = ExecutionQueueStatuses.Paused,
            ResultJson = "{\"approved\":true}"
        };
        var scheduled = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            EntityType = nameof(LaborRole),
            Status = ExecutionQueueStatuses.Scheduled,
            ResultJson = "{\"approved\":true}"
        };
        db.AddRange(pendingApproval, pendingExecution, scheduled);
        await db.SaveChangesAsync();
        db.AddRange(
            new AccessChangeEntitySnapshot
            {
                ExecutionQueueItemId = pendingApproval.Id,
                EntityType = pendingApproval.EntityType,
                EntityId = 1,
                Status = AccessChangeSnapshotStatuses.PendingApproval
            },
            new AccessChangeEntitySnapshot
            {
                ExecutionQueueItemId = pendingExecution.Id,
                EntityType = pendingExecution.EntityType,
                EntityId = 2,
                Status = AccessChangeSnapshotStatuses.PendingExecution
            },
            new AccessChangeEntitySnapshot
            {
                ExecutionQueueItemId = scheduled.Id,
                EntityType = scheduled.EntityType,
                EntityId = 3,
                Status = AccessChangeSnapshotStatuses.Scheduled
            });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());

        var approvalPage = await service.ListAsync(
            1,
            20,
            null,
            AccessChangeSnapshotStatuses.PendingApproval);
        Assert.Equal(pendingApproval.PublicId, Assert.Single(approvalPage.Items).Id);

        var executionPage = await service.ListAsync(
            1,
            20,
            null,
            AccessChangeSnapshotStatuses.PendingExecution);
        Assert.Equal(pendingExecution.PublicId, Assert.Single(executionPage.Items).Id);

        var scheduledPage = await service.ListAsync(
            1,
            20,
            null,
            ExecutionQueueStatuses.Scheduled);
        Assert.Equal(scheduled.PublicId, Assert.Single(scheduledPage.Items).Id);

        var readyPage = await service.ListAsync(
            1,
            20,
            null,
            $"{AccessChangeSnapshotStatuses.PendingExecution},{ExecutionQueueStatuses.Scheduled},{ExecutionQueueStatuses.Queued}");
        Assert.Equal(2, readyPage.Items.Count);
        Assert.Contains(readyPage.Items, x => x.Id == pendingExecution.PublicId);
        Assert.Contains(readyPage.Items, x => x.Id == scheduled.PublicId);
    }

    [Theory]
    [InlineData(ExecutionQueueStatuses.Scheduled)]
    [InlineData(ExecutionQueueStatuses.Queued)]
    [InlineData(ExecutionQueueStatuses.Running)]
    [InlineData(ExecutionQueueStatuses.Retry)]
    [InlineData(ExecutionQueueStatuses.Completed)]
    [InlineData(ExecutionQueueStatuses.Failed)]
    [InlineData(ExecutionQueueStatuses.Cancelled)]
    [InlineData(ExecutionQueueStatuses.Rejected)]
    public async Task DispatchedTasksWithoutDecisionDoNotInventManualDispatch(string status)
    {
        // Valida la proyección de lectura; no modifica ni acredita ejecución de accesos.
        await using var db = CreateDatabase();
        var task = await NewPausedTaskAsync(db, null, requiredApprovalCount: 0, allowRequesterSelfApproval: true);
        task.JobType = ExecutionQueueTypes.AccessModelReconciliation;
        task.Status = status;
        task.ResultJson = "{\"success\":true,\"queued\":1}";
        db.Add(task);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());

        Assert.Null((await service.GetByIdAsync(task.PublicId))!.WorkerDispatch);
        var listed = Assert.Single((await service.ListAsync(1, 20, task.PublicId.ToString(), status)).Items);
        Assert.Null(listed.WorkerDispatch);
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.Equal(task.ResultJson, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).ResultJson);
    }

    [Theory]
    [InlineData(0, WorkerDispatchStatuses.WaitingManual)]
    [InlineData(1, WorkerDispatchStatuses.PendingApproval)]
    public async Task PausedTasksWithoutDecisionKeepTheirConservativeGovernanceState(int approvals, string expected)
    {
        await using var db = CreateDatabase();
        var task = await NewPausedTaskAsync(db, null, requiredApprovalCount: approvals, allowRequesterSelfApproval: true);
        db.Add(task);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());

        var decision = Assert.IsType<WorkerDispatchDecisionDto>((await service.GetByIdAsync(task.PublicId))!.WorkerDispatch);
        Assert.Equal(expected, decision.Status);
        if (expected == WorkerDispatchStatuses.PendingApproval) Assert.Empty(decision.BlockReason);
        else Assert.NotEmpty(decision.BlockReason);
        Assert.False(decision.CanRetry);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData(WorkerDispatchModes.AutomaticAfterApproval, WorkerDispatchModes.Manual)]
    [InlineData(WorkerDispatchModes.Manual, WorkerDispatchModes.AutomaticAfterApproval)]
    public async Task CompletedTasksKeepTheRecordedDispatchRegardlessOfCurrentSetting(string original, string current)
    {
        await using var db = CreateDatabase();
        var recorded = WorkerDispatchMetadata.Create(WorkerDispatchGroups.AccessModelChange, original,
            WorkerDispatchStatuses.Queued, string.Empty, "Política registrada", 0, 0);
        var result = new Dictionary<string, object?>();
        WorkerDispatchMetadata.WriteToResult(result, recorded);
        var task = await NewPausedTaskAsync(db, null, requiredApprovalCount: 0, allowRequesterSelfApproval: true);
        task.Status = ExecutionQueueStatuses.Completed;
        task.ResultJson = JsonSerializer.Serialize(result);
        db.AddRange(task, new SystemParameter { Key = WorkerDispatchParameterKeys.AccessModelChange, Value = current });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());

        Assert.Equal(recorded, (await service.GetByIdAsync(task.PublicId))!.WorkerDispatch);
        Assert.Equal(recorded, Assert.Single((await service.ListAsync(1, 20, task.PublicId.ToString(), task.Status)).Items).WorkerDispatch);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData("workerCheckpointToken")]
    [InlineData("PolicyAccessReconciliationCheckpoint")]
    [InlineData("POLICYACTIVATIONPOPULATIONCHECKPOINT")]
    [InlineData("FORMALRELATIONSHIPPOPULATIONCHECKPOINT")]
    [InlineData("APPLICATIONCONNECTORDELETIONCHECKPOINT")]
    public async Task PendingTaskContractHidesPrivateStateWithoutChangingStoredReconciliationScope(string privateProperty)
    {
        // Presentación pública; no acredita semántica relacional ni una aprobación.
        await using var db = CreateDatabase();
        var privateState = new Dictionary<string, object?> { [privateProperty] = new { PersonScopes = new Dictionary<string, object> { ["9"] = new { TechnicalPermissionIds = new[] { 24 } } }, token = "checkpoint-privado" } };
        var resultJson = JsonSerializer.Serialize(new
        {
            approved = true, approvalCount = 1, requiredApprovalCount = 1,
            affectedPersons = 1, reconciledPersons = 2, failed = 0,
            nested = privateState, encoded = JsonSerializer.Serialize(privateState), rows = new[] { privateState }
        });
        var task = new ExecutionQueueItem { JobType = ExecutionQueueTypes.LaborRoleModelApplication,
            EntityType = nameof(LaborRole), Status = ExecutionQueueStatuses.Paused,
            PayloadJson = JsonSerializer.Serialize(new { operationType = ExecutionOperationTypes.ChangeTechnicalComposition, affectedPersons = 1, beforeJson = JsonSerializer.Serialize(privateState) }),
            ResultJson = resultJson };
        db.Add(task);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());
        var dto = Assert.Single((await service.ListAsync(1, 20, null, ExecutionQueueStatuses.Paused)).Items);
        var publicJson = JsonSerializer.Serialize(dto);
        Assert.DoesNotContain(privateProperty, publicJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("checkpoint-privado", publicJson);
        using var result = JsonDocument.Parse(dto.ResultJson);
        Assert.Equal(1, result.RootElement.GetProperty("approvalCount").GetInt32());
        Assert.Equal(1, result.RootElement.GetProperty("affectedPersons").GetInt32());
        Assert.Equal(2, result.RootElement.GetProperty("reconciledPersons").GetInt32());
        db.ChangeTracker.Clear();
        Assert.Equal(resultJson, (await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == task.PublicId)).ResultJson);
    }

    [Theory]
    [InlineData(ModelActionExecutionPolicies.AgileTribeEntityType, ExecutionOperationTypes.Delete)]
    [InlineData(ModelActionExecutionPolicies.AgileSquadEntityType, ExecutionOperationTypes.Delete)]
    [InlineData(ModelActionExecutionPolicies.AgileChapterEntityType, ExecutionOperationTypes.Delete)]
    [InlineData(ModelActionExecutionPolicies.AgileGuildEntityType, ExecutionOperationTypes.Delete)]
    [InlineData(ModelActionExecutionPolicies.AgileRoleEntityType, ExecutionOperationTypes.Delete)]
    [InlineData(ModelActionExecutionPolicies.AgileStructureRoleConfigurationEntityType, ExecutionOperationTypes.RemoveRelation)]
    [InlineData(ModelActionExecutionPolicies.LaborRoleEntityType, ExecutionOperationTypes.ChangeTechnicalComposition)]
    [InlineData(ModelActionExecutionPolicies.AgileStructureRoleConfigurationEntityType, ExecutionOperationTypes.ChangeTechnicalComposition)]
    [InlineData(ModelActionExecutionPolicies.PersonAgileRoleAssignmentEntityType, ExecutionOperationTypes.RemoveRelation)]
    public void AgileDeletionsAndTechnicalCompositionChangesBelongToTheConfigurableActionCatalog(
        string entityType,
        string operationType
    )
    {
        var action = ModelActionExecutionPolicies.Find(entityType, operationType);

        Assert.NotNull(action);
        Assert.Equal(ActionExecutionModes.Governed, action!.Mode);
        Assert.Equal(0, action.RequiredApprovalCount);
        Assert.Equal(ActionExecutionModes.All, action.AllowedModes);
        Assert.Contains(operationType, ExecutionOperationTypes.All);
    }

    [Theory]
    [InlineData(ModelActionExecutionPolicies.PositionEntityType, ExecutionOperationTypes.Create)]
    [InlineData(ModelActionExecutionPolicies.PositionEntityType, ExecutionOperationTypes.UpdateAttributes)]
    [InlineData(ModelActionExecutionPolicies.PositionEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.PositionEntityType, ExecutionOperationTypes.Deactivate)]
    [InlineData(ModelActionExecutionPolicies.LaborRoleEntityType, ExecutionOperationTypes.Create)]
    [InlineData(ModelActionExecutionPolicies.LaborRoleEntityType, ExecutionOperationTypes.UpdateAttributes)]
    [InlineData(ModelActionExecutionPolicies.LaborRoleEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.LaborRoleEntityType, ExecutionOperationTypes.Deactivate)]
    [InlineData(ModelActionExecutionPolicies.TechnicalRoleEntityType, ExecutionOperationTypes.Create)]
    [InlineData(ModelActionExecutionPolicies.TechnicalRoleEntityType, ExecutionOperationTypes.UpdateAttributes)]
    [InlineData(ModelActionExecutionPolicies.TechnicalRoleEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.TechnicalRoleEntityType, ExecutionOperationTypes.Deactivate)]
    [InlineData(ModelActionExecutionPolicies.TechnicalPermissionEntityType, ExecutionOperationTypes.Create)]
    [InlineData(ModelActionExecutionPolicies.TechnicalPermissionEntityType, ExecutionOperationTypes.UpdateAttributes)]
    [InlineData(ModelActionExecutionPolicies.TechnicalPermissionEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.TechnicalPermissionEntityType, ExecutionOperationTypes.Deactivate)]
    [InlineData(ModelActionExecutionPolicies.AgileTribeEntityType, ExecutionOperationTypes.Create)]
    [InlineData(ModelActionExecutionPolicies.AgileTribeEntityType, ExecutionOperationTypes.UpdateAttributes)]
    [InlineData(ModelActionExecutionPolicies.AgileTribeEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.AgileTribeEntityType, ExecutionOperationTypes.Deactivate)]
    [InlineData(ModelActionExecutionPolicies.AgileSquadEntityType, ExecutionOperationTypes.Create)]
    [InlineData(ModelActionExecutionPolicies.AgileSquadEntityType, ExecutionOperationTypes.UpdateAttributes)]
    [InlineData(ModelActionExecutionPolicies.AgileSquadEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.AgileSquadEntityType, ExecutionOperationTypes.Deactivate)]
    [InlineData(ModelActionExecutionPolicies.AgileChapterEntityType, ExecutionOperationTypes.Create)]
    [InlineData(ModelActionExecutionPolicies.AgileChapterEntityType, ExecutionOperationTypes.UpdateAttributes)]
    [InlineData(ModelActionExecutionPolicies.AgileChapterEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.AgileChapterEntityType, ExecutionOperationTypes.Deactivate)]
    [InlineData(ModelActionExecutionPolicies.AgileGuildEntityType, ExecutionOperationTypes.Create)]
    [InlineData(ModelActionExecutionPolicies.AgileGuildEntityType, ExecutionOperationTypes.UpdateAttributes)]
    [InlineData(ModelActionExecutionPolicies.AgileGuildEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.AgileGuildEntityType, ExecutionOperationTypes.Deactivate)]
    [InlineData(ModelActionExecutionPolicies.AgileRoleEntityType, ExecutionOperationTypes.Create)]
    [InlineData(ModelActionExecutionPolicies.AgileRoleEntityType, ExecutionOperationTypes.UpdateAttributes)]
    [InlineData(ModelActionExecutionPolicies.AgileRoleEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.AgileRoleEntityType, ExecutionOperationTypes.Deactivate)]
    [InlineData(ModelActionExecutionPolicies.AgileStructureRoleConfigurationEntityType, ExecutionOperationTypes.AssignRelation)]
    [InlineData(ModelActionExecutionPolicies.AgileStructureRoleConfigurationEntityType, ExecutionOperationTypes.UpdateAttributes)]
    [InlineData(ModelActionExecutionPolicies.AgileStructureRoleConfigurationEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.AgileStructureRoleConfigurationEntityType, ExecutionOperationTypes.Deactivate)]
    [InlineData(ModelActionExecutionPolicies.PersonAgileRoleAssignmentEntityType, ExecutionOperationTypes.AssignRelation)]
    [InlineData(ModelActionExecutionPolicies.PositionLaborRoleEntityType, ExecutionOperationTypes.Create)]
    [InlineData(ModelActionExecutionPolicies.PositionLaborRoleEntityType, ExecutionOperationTypes.UpdateAttributes)]
    [InlineData(ModelActionExecutionPolicies.OrganizationUnitPositionEntityType, ExecutionOperationTypes.UpdateAttributes)]
    [InlineData(ModelActionExecutionPolicies.OrganizationUnitEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.OrganizationUnitEntityType, ExecutionOperationTypes.Deactivate)]
    [InlineData(ModelActionExecutionPolicies.PersonEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.PersonEntityType, ExecutionOperationTypes.Deactivate)]
    [InlineData(ModelActionExecutionPolicies.AccountEntityType, ExecutionOperationTypes.UpdateAttributes)]
    [InlineData(ModelActionExecutionPolicies.BusinessApplicationEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.BusinessApplicationEntityType, ExecutionOperationTypes.Deactivate)]
    [InlineData(ModelActionExecutionPolicies.AccountEntityType, ExecutionOperationTypes.Activate)]
    [InlineData(ModelActionExecutionPolicies.AccountEntityType, ExecutionOperationTypes.Deactivate)]
    public void FormerBooleanApprovalDecisionsBelongToTheConfigurableActionCatalog(
        string entityType,
        string operationType
    )
    {
        var action = ModelActionExecutionPolicies.Find(entityType, operationType);

        Assert.NotNull(action);
        Assert.Equal(ActionExecutionModes.Governed, action!.Mode);
        Assert.Equal(0, action.RequiredApprovalCount);
        Assert.Equal("Default", action.Status);
        Assert.Equal(ActionExecutionModes.All, action.AllowedModes);
    }

    [Theory]
    [InlineData(ModelActionExecutionPolicies.AgileTribeEntityType)]
    [InlineData(ModelActionExecutionPolicies.AgileSquadEntityType)]
    [InlineData(ModelActionExecutionPolicies.AgileRoleEntityType)]
    [InlineData(ModelActionExecutionPolicies.AgileStructureRoleConfigurationEntityType)]
    [InlineData(ModelActionExecutionPolicies.PersonAgileRoleAssignmentEntityType)]
    public void AuthorizedAgileExpirationIsAnExecutionEventWithoutAnotherConfigurableModelApproval(string entityType)
    {
        var action = ModelActionExecutionPolicies.Find(entityType, ExecutionOperationTypes.Expire);

        Assert.Null(action);
        Assert.Contains(ExecutionOperationTypes.Expire, ExecutionOperationTypes.All);
    }

    [Fact]
    public void ExternalIdentityConflictReconciliationBelongsToTheCommonActionCatalog()
    {
        var action = ModelActionExecutionPolicies.Find(
            ModelActionExecutionPolicies.AccountTechnicalConnectionEntityType,
            ExecutionOperationTypes.Reconcile);

        Assert.NotNull(action);
        Assert.Equal(ActionExecutionModes.Governed, action!.Mode);
        Assert.Equal(0, action.RequiredApprovalCount);
        Assert.Equal(new[] { ActionExecutionModes.Governed }, action.AllowedModes);
    }

    [Fact]
    public void ExternalIdentityConflictIsAnOperationalReviewWithoutModelApproval()
    {
        var task = new AccessRemediationTask();
        AccessImpactService.InitializeExternalIdentityConflict(task);
        Assert.Equal(AccessRemediationStatuses.Created, task.Status);
        Assert.Equal(0, task.RequiredApprovalCount);
        Assert.Empty(task.GovernancePolicyIds);
        Assert.False(task.AllowRequesterSelfApproval);
        Assert.DoesNotContain(ModelActionExecutionPolicies.Defaults, x => x.EntityType == "AccountTechnicalConnection");
    }

    [Fact]
    public void PreparationContractDoesNotExposeAnApprovalDecisionFlag()
    {
        Assert.Null(typeof(PrepareEntityAccessChangeTaskRequest).GetProperty("RequiresApproval"));
        Assert.Null(typeof(AgileRole).GetProperty("RequiresAssignmentApproval"));
    }

    [Fact]
    public async Task UncataloguedActionCannotCreateAGovernedTask()
    {
        await using var db = CreateDatabase();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());

        var response = await service.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            "EntidadSinPolitica",
            701,
            ExecutionQueueTypes.AccessModelReconciliation,
            ExecutionOperationTypes.UpdateAttributes,
            "Cambio sin política",
            "Prueba de rechazo",
            "{\"status\":\"Anterior\"}",
            "{\"status\":\"Nuevo\"}",
            Array.Empty<long>()));

        Assert.Equal(UseCaseHttpStatus.BadRequest, response.Status);
        Assert.Contains("configurable", JsonSerializer.Serialize(response.Value), StringComparison.Ordinal);
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
    }

    [Fact]
    public async Task AgileAssignmentFreezesApprovalOnlyFromItsActionPolicy()
    {
        await using var db = CreateDatabase();
        var systemRole = new SysRole
        {
            Code = SysRoleCodes.SuperAdministrator,
            Name = "Administrador",
            IsActive = true
        };
        db.AddInitialRoleGrants(systemRole);
        var firstApprover = new SysUser { Username = "aprobador-agile-1", DisplayName = "Aprobador Agile 1", IsActive = true };
        var secondApprover = new SysUser { Username = "aprobador-agile-2", DisplayName = "Aprobador Agile 2", IsActive = true };
        db.AddRange(systemRole, firstApprover, secondApprover);
        await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(
            new SysUserRole { SysUserId = firstApprover.Id, SysRoleId = systemRole.Id },
            new SysUserRole { SysUserId = secondApprover.Id, SysRoleId = systemRole.Id });
        await db.SaveChangesAsync();

        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());
        var policy = await service.CreateActionGovernancePolicyAsync(new SaveActionGovernancePolicyRequest(
            "PERSON_AGILE_ROLE_ASSIGN",
            "Asignar Rol Agile a Persona",
            nameof(Person),
            ExecutionOperationTypes.AssignAgileRoleInChapter,
            ActionExecutionModes.Governed,
            1,
            GovernancePolicyStatuses.Active, [new ApprovalLevelDefinition { UserId = firstApprover.PublicId }]));

        var response = await service.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            ModelActionExecutionPolicies.PersonAgileRoleAssignmentEntityType,
            702,
            ExecutionQueueTypes.PersonAgileRoleAssignmentApplication,
            ExecutionOperationTypes.AssignRelation,
            "Asignar Rol Agile",
            "Prueba de política central",
            "{}",
            "{\"structureType\":\"Chapter\",\"status\":\"Activo\"}",
            Array.Empty<long>()));

        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        using var payload = JsonDocument.Parse(task.PayloadJson);
        Assert.False(payload.RootElement.TryGetProperty("requiresApproval", out _));
        Assert.Equal(1, payload.RootElement.GetProperty("requiredApprovalCount").GetInt32());
        Assert.Equal(policy.Id, payload.RootElement.GetProperty("actionGovernancePolicyId").GetGuid());
        Assert.Equal(policy.Name, payload.RootElement.GetProperty("actionGovernancePolicyName").GetString());
        Assert.Equal(ActionExecutionModes.Governed, payload.RootElement.GetProperty("actionExecutionMode").GetString());

        var legacyPayload = JsonNode.Parse(task.PayloadJson)!.AsObject();
        legacyPayload.Remove("actionGovernancePolicyName");
        task.PayloadJson = legacyPayload.ToJsonString();
        await db.SaveChangesAsync();
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        var legacyFlow = await ApprovalFlowQuery.ReadAsync(db, workflow, firstApprover.Id, default, task);
        Assert.Equal(policy.Name, legacyFlow.PolicyName);
    }

    [Fact]
    public async Task DirectModelChangePolicyModeIsOptionalAndLegacyInputCannotSelectTheExecutor()
    {
        await using var db = CreateDatabase();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());
        var input = JsonSerializer.Deserialize<SaveActionGovernancePolicyRequest>(
            """{"Code":"PERSON_DELETE","Name":"Eliminar personas","EntityType":"Person","OperationType":"Delete","RequiredApprovalCount":0,"Status":"Active"}""")!;
        Assert.Null(input.ExecutionMode);
        Assert.Null(ModelActionExecutionPolicies.Validate(input));
        Assert.NotNull(ModelActionExecutionPolicies.Validate(input with { ExecutionMode = "Otro" }));
        var saved = await service.CreateActionGovernancePolicyAsync(input with { ExecutionMode = "Immediate" });
        Assert.Equal(ActionExecutionModes.Governed, saved.ExecutionMode);

        var legacy = await db.ActionGovernancePolicies.SingleAsync();
        legacy.ExecutionMode = ActionExecutionModes.Immediate;
        await db.SaveChangesAsync();
        Assert.Equal(ActionExecutionModes.Governed, await service.ResolveActionExecutionModeAsync("Person", "Delete"));
        Assert.Equal(ActionExecutionModes.Immediate, legacy.ExecutionMode);
        var settings = await service.GetActionGovernanceSettingsAsync();
        Assert.Equal(ActionExecutionModes.Governed, Assert.Single(settings.ActionPolicies,
            x => x.EntityType == "Person" && x.OperationType == "Delete").Mode);
    }

    [Fact]
    public async Task MissingPolicyDefaultsToGovernedWithZeroApprovals()
    {
        await using var db = CreateDatabase();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());

        var settings = await service.GetActionGovernanceSettingsAsync();
        var action = Assert.Single(settings.ActionPolicies.Where(x =>
            x.EntityType == ModelActionExecutionPolicies.PersonEntityType
            && x.OperationType == ExecutionOperationTypes.Delete));

        Assert.Equal(ActionExecutionModes.Governed, action.Mode);
        Assert.Equal(0, action.RequiredApprovalCount);
        Assert.Equal("Default", action.Status);
        Assert.Equal(ActionExecutionModes.Governed, await service.ResolveActionExecutionModeAsync(
            ModelActionExecutionPolicies.PersonEntityType,
            ExecutionOperationTypes.Delete));
    }

    [Fact]
    public async Task MissingPolicyUsesManualDispatchWhenWorkerIsOffline()
    {
        var current = new CurrentSysUser();
        await using var db = CreateDatabase(current);
        var queue = new ExecutionQueueService(db, current);
        var service = new AccessChangeTaskApplicationService(db, current, executionQueue: queue);

        var startedAt = DateTimeOffset.UtcNow;
        var response = await service.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            ModelActionExecutionPolicies.PersonEntityType,
            100,
            ExecutionQueueTypes.FormalOrganizationLifecycle,
            ExecutionOperationTypes.Delete,
            "Eliminar Persona",
            "Baja solicitada",
            "{\"id\":100,\"isDeleted\":false}",
            "{\"id\":100,\"isDeleted\":true}",
            Array.Empty<long>()));

        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        Assert.InRange(task.AvailableAt, startedAt, DateTimeOffset.UtcNow);
        Assert.Contains("Pendiente de Aplicar ahora o Programar", task.ProgressMessage, StringComparison.Ordinal);
        using var result = JsonDocument.Parse(task.ResultJson);
        Assert.Equal(
            WorkerDispatchModes.Manual,
            result.RootElement.GetProperty("workerDispatch").GetProperty("mode").GetString());
        Assert.Equal(
            WorkerDispatchStatuses.WaitingManual,
            result.RootElement.GetProperty("workerDispatch").GetProperty("status").GetString());
        using var payload = JsonDocument.Parse(task.PayloadJson);
        Assert.Equal(ActionExecutionModes.Governed, payload.RootElement.GetProperty("actionExecutionMode").GetString());
        Assert.Equal(0, payload.RootElement.GetProperty("requiredApprovalCount").GetInt32());
        Assert.False(payload.RootElement.GetProperty("allowRequesterSelfApproval").GetBoolean());
        Assert.Equal(JsonValueKind.Null, payload.RootElement.GetProperty("actionGovernancePolicyId").ValueKind);
        Assert.Single(await db.AccessChangeEntitySnapshots.ToListAsync());
    }

    [Fact]
    public async Task MissingPolicyUsesManualDispatchWhenTheQueueIsDisabled()
    {
        var current = new CurrentSysUser();
        await using var db = CreateDatabase(current);
        var queue = new ExecutionQueueService(db, current);
        var settings = await queue.GetSettingsAsync();
        var auditedQueue = new ExecutionQueueService(db, current,
            new AuditWriter(db, current, Microsoft.Extensions.Logging.Abstractions.NullLogger<AuditWriter>.Instance));
        await auditedQueue.UpdateSettingsAsync(PutWorkerSettingsRequest.From(settings with { Queues = settings.Queues
                .Select(item => item.QueueName == ExecutionQueueNames.IamAccess
                    ? item with { Enabled = false }
                    : item)
                .ToArray() }));
        var service = new AccessChangeTaskApplicationService(db, current, executionQueue: queue);

        var response = await service.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
            ModelActionExecutionPolicies.PersonEntityType,
            101,
            ExecutionQueueTypes.FormalOrganizationLifecycle,
            ExecutionOperationTypes.Delete,
            "Eliminar Persona",
            "Baja solicitada",
            "{\"id\":101,\"isDeleted\":false}",
            "{\"id\":101,\"isDeleted\":true}",
            Array.Empty<long>()));

        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        Assert.Contains("Pendiente de Aplicar ahora o Programar", task.ProgressMessage, StringComparison.Ordinal);
        using var result = JsonDocument.Parse(task.ResultJson);
        Assert.Equal(
            WorkerDispatchStatuses.WaitingManual,
            result.RootElement.GetProperty("workerDispatch").GetProperty("status").GetString());
        Assert.Single(await db.AccessChangeEntitySnapshots.ToListAsync());
    }

    [Fact]
    public async Task NewPolicyIsInactiveAndActivationValidatesIndependentEligibleApprovers()
    {
        await using var db = CreateDatabase();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateActionGovernancePolicyAsync(new(
            "INCOMPLETE", "Sin aprobadores", "Person", "Delete", "Governed", 1)));
        var group = new SysGroup { Code = "EMPTY_GROUP", Name = "Grupo pendiente de definir", IsActive = true };
        db.SysGroups.Add(group); await db.SaveChangesAsync();
        var policy = await service.CreateActionGovernancePolicyAsync(new("PERSON_DELETE", "Eliminar Personas", "Person", "Delete", "Governed", 1,
            ApprovalLevels: [new ApprovalLevelDefinition { GroupId = group.PublicId }]));
        Assert.Equal(GovernancePolicyStatuses.Inactive, policy.Status);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ActivateActionGovernancePolicyAsync(policy.Id));
        Assert.Contains("aprobadores elegibles distintos suficientes", error.Message, StringComparison.Ordinal);
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddInitialRoleGrants(role);
        var users = new[] { new SysUser { Username = "aprobador", IsActive = true }, new SysUser { Username = "aprobador-2", IsActive = true } };
        db.SysRoles.Add(role); db.SysUsers.AddRange(users); await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(users.Select(user => new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }));
        db.SysUserGroups.AddRange(users.Select(user => new SysUserGroup { SysUserId = user.Id, SysGroupId = group.Id }));
        await db.SaveChangesAsync();
        Assert.Equal(GovernancePolicyStatuses.Active, (await service.ActivateActionGovernancePolicyAsync(policy.Id)).Status);
    }

    [Fact]
    public async Task ApprovalPolicyRejectsMoreThanTenLevels()
    {
        await using var db = CreateDatabase();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());
        var levels = Enumerable.Range(0, ApprovalWorkflowRules.MaximumLevels + 1)
            .Select(_ => new ApprovalLevelDefinition { UserId = Guid.NewGuid() })
            .ToList();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateActionGovernancePolicyAsync(new SaveActionGovernancePolicyRequest(
                "PERSON_DELETE_TOO_MANY_LEVELS",
                "Eliminar Personas con demasiados niveles",
                ModelActionExecutionPolicies.PersonEntityType,
                ExecutionOperationTypes.Delete,
                ActionExecutionModes.Governed,
                levels.Count,
                ApprovalLevels: levels)));

        Assert.Contains("más de 10 niveles", error.Message, StringComparison.Ordinal);
        Assert.Empty(await db.ActionGovernancePolicies.ToListAsync());
    }
    [Fact]
    public async Task GovernedTaskIsRejectedWhenItsOnlyEligibleApproverIsTheRequester()
    {
        var current = new CurrentSysUser("solicitante");
        await using var db = CreateDatabase(current);
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddInitialRoleGrants(role);
        var requester = new SysUser { Username = current.Username, DisplayName = "Solicitante", IsActive = true };
        var independentApprover = new SysUser { Username = "aprobador", DisplayName = "Aprobador", IsActive = true };
        db.AddRange(role, requester, independentApprover);
        await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(
            new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id },
            new SysUserRole { SysUserId = independentApprover.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();
        current.SysUserId = requester.Id;

        var service = new AccessChangeTaskApplicationService(db, current);
        var policy = await service.CreateActionGovernancePolicyAsync(new SaveActionGovernancePolicyRequest(
            "PERSON_DELETE_WITH_SEPARATION",
            "Eliminar Personas con separación",
            ModelActionExecutionPolicies.PersonEntityType,
            ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            1, ApprovalLevels: [new ApprovalLevelDefinition { UserId = independentApprover.PublicId }]));
        await service.ActivateActionGovernancePolicyAsync(policy.Id);

        independentApprover.IsActive = false;
        await db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
                ModelActionExecutionPolicies.PersonEntityType,
                100,
                ExecutionQueueTypes.FormalOrganizationLifecycle,
                ExecutionOperationTypes.Delete,
                "Eliminar Persona",
                "Baja solicitada",
                "{\"id\":100,\"isDeleted\":false}",
                "{\"id\":100,\"isDeleted\":true}",
                Array.Empty<long>())));

        Assert.Contains("aprobadores elegibles distintos suficientes", error.Message, StringComparison.Ordinal);
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        Assert.Empty(await db.AccessChangeEntitySnapshots.ToListAsync());
    }

    [Fact]
    public async Task GovernedZeroCanBeActiveAndOnlyOneActivePolicyExistsPerAction()
    {
        await using var db = CreateDatabase();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());
        var first = await service.CreateActionGovernancePolicyAsync(new SaveActionGovernancePolicyRequest(
            "PERSON_DELETE_A",
            "Eliminar Personas A",
            ModelActionExecutionPolicies.PersonEntityType,
            ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            GovernancePolicyStatuses.Active));
        var second = await service.CreateActionGovernancePolicyAsync(new SaveActionGovernancePolicyRequest(
            "PERSON_DELETE_B",
            "Eliminar Personas B",
            ModelActionExecutionPolicies.PersonEntityType,
            ExecutionOperationTypes.Delete,
            ActionExecutionModes.Immediate,
            0));

        Assert.Equal(GovernancePolicyStatuses.Active, first.Status);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ActivateActionGovernancePolicyAsync(second.Id));
        Assert.Contains("Ya existe una política activa", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ActiveActionGovernancePolicyCanBeDeletedWithoutDeactivation()
    {
        await using var db = CreateDatabase();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());
        var policy = await service.CreateActionGovernancePolicyAsync(new SaveActionGovernancePolicyRequest(
            "PERSON_DELETE_LOGICAL",
            "Eliminar Personas",
            ModelActionExecutionPolicies.PersonEntityType,
            ExecutionOperationTypes.Delete,
            ActionExecutionModes.Governed,
            0,
            GovernancePolicyStatuses.Active));

        await service.DeleteActionGovernancePolicyAsync(policy.Id);

        Assert.False(await db.ActionGovernancePolicies.AnyAsync(x => x.PublicId == policy.Id));
        var deleted = await db.ActionGovernancePolicies.IgnoreQueryFilters()
            .SingleAsync(x => x.PublicId == policy.Id);
        Assert.True(deleted.IsDeleted);
        Assert.Equal(GovernancePolicyStatuses.Active, deleted.Status);
        Assert.NotNull(deleted.DeletedAt);
        Assert.False(await db.AuditLogs.AnyAsync(x => x.TargetEntityPublicId == policy.Id && x.Action == "Deactivate"));
    }

    [Fact]
    public async Task SameApproverCountsOnceAndRequesterCannotApproveWhenFrozenRuleIsFalse()
    {
        var current = new CurrentSysUser();
        await using var db = CreateDatabase(current);
        var user = new SysUser
        {
            PublicId = current.SysUserPublicId!.Value,
            Username = current.Username,
            DisplayName = "Aprobador",
            IsActive = true
        };
        db.SysUsers.Add(user);
        await db.SaveChangesAsync();
        current.SysUserId = user.Id;
        var service = new AccessChangeTaskApplicationService(db, current);

        var secondCurrent = new CurrentSysUser("admin2");
        var secondUser = new SysUser
        {
            PublicId = secondCurrent.SysUserPublicId!.Value,
            Username = secondCurrent.Username,
            DisplayName = "Segundo aprobador",
            IsActive = true
        };
        db.SysUsers.Add(secondUser);
        await db.SaveChangesAsync();
        secondCurrent.SysUserId = secondUser.Id;

        var ownTask = await NewPausedTaskAsync(db, current.SysUserId, requiredApprovalCount: 1, allowRequesterSelfApproval: false);
        db.ExecutionQueueItems.Add(ownTask);
        await db.SaveChangesAsync();
        var ownTaskList = await service.ListAsync(1, 100, null, ExecutionQueueStatuses.Paused);
        var ownTaskCapability = Assert.Single(ownTaskList.Items).DecisionCapability;
        var linkedTaskList = await service.ListAsync(
            1,
            100,
            ownTask.PublicId.ToString(),
            ExecutionQueueStatuses.Paused);
        Assert.Equal(ownTask.PublicId, Assert.Single(linkedTaskList.Items).Id);
        Assert.NotNull(ownTaskCapability);
        Assert.False(ownTaskCapability.CanApprove);
        Assert.False(ownTaskCapability.CanReject);
        Assert.Equal(
            "En espera de un aprobador elegible. No puede decidir esta solicitud porque es el solicitante y la autoaprobación está deshabilitada.",
            ownTaskCapability.BlockReason);
        Assert.False(ownTaskCapability.CanSchedule);
        Assert.Equal("La tarea todavía no completó todas sus aprobaciones.", ownTaskCapability.ScheduleBlockReason);
        Assert.False(ownTaskCapability.CanApply);
        Assert.Equal("La tarea todavía no completó todas sus aprobaciones.", ownTaskCapability.ApplyBlockReason);
        Assert.True(ownTaskCapability.CanRevert);
        Assert.Empty(ownTaskCapability.RevertBlockReason);
        Assert.False(ownTaskCapability.CanRetryDispatch);
        Assert.Equal(
            "La tarea no tiene un intento de despacho automático fallido que pueda reintentarse.",
            ownTaskCapability.RetryDispatchBlockReason);
        var blockedApply = await service.ApplyNowAsync(new AccessChangeTaskSelectionRequest(new[] { ownTask.PublicId }));
        Assert.Equal(UseCaseHttpStatus.BadRequest, blockedApply.Status);
        using var blockedApplyError = JsonDocument.Parse(JsonSerializer.Serialize(blockedApply.Value));
        var blockedApplyMessage = blockedApplyError.RootElement.GetProperty("error").GetString();
        Assert.Contains($"ID público {ownTask.PublicId:D}", blockedApplyMessage, StringComparison.Ordinal);
        Assert.DoesNotContain($"#{ownTask.PublicId:D}", blockedApplyMessage, StringComparison.Ordinal);
        var forbidden = await service.ApproveAsync(ownTask.PublicId, new AccessChangeApprovalDecisionRequest("Revisado"));
        Assert.Equal(UseCaseHttpStatus.Forbidden, forbidden.Status);

        var selfApprovedTask = await NewPausedTaskAsync(db, current.SysUserId, requiredApprovalCount: 2, allowRequesterSelfApproval: true);
        db.ExecutionQueueItems.Add(selfApprovedTask);
        await db.SaveChangesAsync();
        await service.ApproveAsync(selfApprovedTask.PublicId, new AccessChangeApprovalDecisionRequest("Primera"));
        await service.ApproveAsync(selfApprovedTask.PublicId, new AccessChangeApprovalDecisionRequest("Repetida"));
        db.ChangeTracker.Clear();
        var stored = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == selfApprovedTask.PublicId);
        using var result = JsonDocument.Parse(stored.ResultJson);
        Assert.Equal(1, result.RootElement.GetProperty("approvalCount").GetInt32());
        Assert.False(result.RootElement.GetProperty("approved").GetBoolean());

        var secondService = new AccessChangeTaskApplicationService(db, secondCurrent);
        var secondTaskList = await secondService.ListAsync(1, 100, null, ExecutionQueueStatuses.Paused);
        var secondTaskCapability = secondTaskList.Items.Single(x => x.Id == selfApprovedTask.PublicId).DecisionCapability;
        Assert.NotNull(secondTaskCapability);
        Assert.True(secondTaskCapability.CanApprove);
        Assert.True(secondTaskCapability.CanReject);
        Assert.Empty(secondTaskCapability.BlockReason);
        await secondService.ApproveAsync(selfApprovedTask.PublicId, new AccessChangeApprovalDecisionRequest("Segunda"));
        db.ChangeTracker.Clear();
        var approvedTask = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == selfApprovedTask.PublicId);
        using var approvedResult = JsonDocument.Parse(approvedTask.ResultJson);
        Assert.Equal(2, approvedResult.RootElement.GetProperty("approvalCount").GetInt32());
        Assert.True(approvedResult.RootElement.GetProperty("approved").GetBoolean());
        var approvedTaskList = await secondService.ListAsync(
            1,
            100,
            selfApprovedTask.PublicId.ToString(),
            ExecutionQueueStatuses.Paused);
        var approvedTaskCapability = Assert.Single(approvedTaskList.Items).DecisionCapability;
        Assert.NotNull(approvedTaskCapability);
        Assert.False(approvedTaskCapability.CanApprove);
        Assert.False(approvedTaskCapability.CanReject);
        Assert.Equal(
            "La tarea ya completó sus aprobaciones y está pendiente de ejecución.",
            approvedTaskCapability.BlockReason);
        Assert.True(approvedTaskCapability.CanSchedule);
        Assert.Empty(approvedTaskCapability.ScheduleBlockReason);
        Assert.True(approvedTaskCapability.CanApply);
        Assert.Empty(approvedTaskCapability.ApplyBlockReason);
        Assert.True(approvedTaskCapability.CanRevert);
    }

    [Theory]
    [InlineData(ExecutionQueueStatuses.Queued)]
    [InlineData(ExecutionQueueStatuses.Retry)]
    [InlineData(ExecutionQueueStatuses.Failed)]
    public async Task WorkerOwnedOrFailedTasksDoNotExposeManualExecutionActions(string status)
    {
        var current = new CurrentSysUser();
        await using var db = CreateDatabase(current);
        var task = await NewPausedTaskAsync(db, null, requiredApprovalCount: 0, allowRequesterSelfApproval: true);
        task.Status = status;
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();
        var service = new AccessChangeTaskApplicationService(db, current);

        var page = await service.ListAsync(1, 20, task.PublicId.ToString(), status);
        var capability = Assert.Single(page.Items).DecisionCapability;

        Assert.NotNull(capability);
        Assert.False(capability.CanSchedule);
        Assert.False(capability.CanApply);

        var applyResponse = await service.ApplyNowAsync(
            new AccessChangeTaskSelectionRequest(new[] { task.PublicId }));
        Assert.Equal(UseCaseHttpStatus.BadRequest, applyResponse.Status);

        var scheduleResponse = await service.ScheduleAsync(
            new ScheduleAccessChangeTaskRequest(
                new[] { task.PublicId },
                DateTimeOffset.UtcNow.AddMinutes(5)));
        Assert.Equal(UseCaseHttpStatus.BadRequest, scheduleResponse.Status);
    }

    [Theory]
    [InlineData(ExecutionQueueTypes.PositionModelApplication)]
    [InlineData(ExecutionQueueTypes.AgilePersonLifecycle)]
    [InlineData(ExecutionQueueTypes.OrganizationUnitPositionLifecycle)]
    [InlineData(ExecutionQueueTypes.FormalOrganizationLifecycle)]
    [InlineData(ExecutionQueueTypes.OperationalCatalogLifecycle)]
    public async Task RevertAndRetryCapabilitiesUseTheSameRulesAsTheirEndpoints(string jobType)
    {
        var current = new CurrentSysUser();
        await using var db = CreateDatabase(current);
        db.SysUsers.Add(new SysUser { PublicId = current.SysUserPublicId!.Value, Username = current.Username, IsActive = true });
        await db.SaveChangesAsync();
        var administratorRole = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        db.AddInitialRoleGrants(administratorRole);
        db.SysRoles.Add(administratorRole);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = (await db.SysUsers.SingleAsync()).Id, SysRoleId = administratorRole.Id });
        await db.SaveChangesAsync();
        var service = new AccessChangeTaskApplicationService(db, current);
        var cancelled = await NewPausedTaskAsync(db, null, requiredApprovalCount: 0, allowRequesterSelfApproval: true);
        cancelled.Status = ExecutionQueueStatuses.Cancelled;
        var retryable = await NewPausedTaskAsync(db, null, requiredApprovalCount: 0, allowRequesterSelfApproval: true);
        retryable.JobType = jobType;
        retryable.ResultJson = JsonSerializer.Serialize(new
        {
            workerDispatch = new
            {
                group = WorkerDispatchGroups.AccessModelChange,
                mode = WorkerDispatchModes.AutomaticAfterApproval,
                status = WorkerDispatchStatuses.DispatchFailed,
                blockReason = "No fue posible registrar el trabajo en la cola.",
                policy = "Prueba",
                approvalCount = 0,
                requiredApprovalCount = 0,
                decidedAt = DateTimeOffset.UtcNow,
                canRetry = true
            }
        });
        db.ExecutionQueueItems.AddRange(cancelled, retryable);
        await db.SaveChangesAsync();

        var cancelledList = await service.ListAsync(
            1,
            100,
            cancelled.PublicId.ToString(),
            ExecutionQueueStatuses.Cancelled);
        var cancelledCapability = Assert.Single(cancelledList.Items).DecisionCapability;
        Assert.NotNull(cancelledCapability);
        Assert.False(cancelledCapability.CanRevert);
        Assert.Equal(
            "La propuesta ya está cancelada o rechazada y no puede revertirse otra vez.",
            cancelledCapability.RevertBlockReason);
        var revertResponse = await service.RevertAsync(cancelled.PublicId);
        Assert.Equal(UseCaseHttpStatus.BadRequest, revertResponse.Status);
        using var revertError = JsonDocument.Parse(JsonSerializer.Serialize(revertResponse.Value));
        Assert.Equal(
            cancelledCapability.RevertBlockReason,
            revertError.RootElement.GetProperty("error").GetString());

        var retryableList = await service.ListAsync(
            1,
            100,
            retryable.PublicId.ToString(),
            ExecutionQueueStatuses.Paused);
        var retryableCapability = Assert.Single(retryableList.Items).DecisionCapability;
        Assert.NotNull(retryableCapability);
        Assert.True(retryableCapability.CanRetryDispatch);
        Assert.Empty(retryableCapability.RetryDispatchBlockReason);
        Assert.False(retryableCapability.CanSchedule);
        Assert.False(retryableCapability.CanApply);
    }

    [Theory]
    [InlineData(ExecutionQueueTypes.AgilePersonLifecycle)]
    [InlineData(ExecutionQueueTypes.OrganizationUnitPositionLifecycle)]
    [InlineData(ExecutionQueueTypes.FormalOrganizationLifecycle)]
    [InlineData(ExecutionQueueTypes.OperationalCatalogLifecycle)]
    public async Task ManualDispatchPersistsTheDecisionForEveryPreviouslyOmittedJobType(string jobType)
    {
        var current = new CurrentSysUser();
        await using var db = CreateDatabase(current);
        var task = await NewPausedTaskAsync(db, null, requiredApprovalCount: 0, allowRequesterSelfApproval: true);
        task.JobType = jobType;
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();
        var service = new AccessChangeTaskApplicationService(db, current);

        var response = await service.ApplyNowAsync(new AccessChangeTaskSelectionRequest(new[] { task.PublicId }));

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        Assert.Equal(ExecutionQueueStatuses.Queued, task.Status);
        using var result = JsonDocument.Parse(task.ResultJson);
        var dispatch = result.RootElement.GetProperty("workerDispatch")
            .Deserialize<WorkerDispatchDecisionDto>();
        Assert.NotNull(dispatch);
        Assert.Equal(WorkerDispatchModes.Manual, dispatch!.Mode);
        Assert.Equal(WorkerDispatchStatuses.Queued, dispatch.Status);
    }

    [Fact]
    public async Task RejectionRequiresCommentAndIsFinal()
    {
        var current = new CurrentSysUser();
        await using var db = CreateDatabase(current);
        var currentUser = new SysUser
        {
            PublicId = current.SysUserPublicId!.Value,
            Username = current.Username,
            IsActive = true
        };
        var requester = new SysUser
        {
            PublicId = Guid.NewGuid(),
            Username = "requester",
            IsActive = true
        };
        db.SysUsers.AddRange(currentUser, requester);
        await db.SaveChangesAsync();
        current.SysUserId = currentUser.Id;
        var task = await NewPausedTaskAsync(db, requester.Id, requiredApprovalCount: 1, allowRequesterSelfApproval: false);
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();
        var service = new AccessChangeTaskApplicationService(db, current);

        var invalid = await service.RejectAsync(task.PublicId, new AccessChangeApprovalDecisionRequest(""));
        Assert.Equal(UseCaseHttpStatus.BadRequest, invalid.Status);
        var rejected = await service.RejectAsync(task.PublicId, new AccessChangeApprovalDecisionRequest("No corresponde"));
        Assert.Equal(UseCaseHttpStatus.Ok, rejected.Status);
        Assert.Equal(ExecutionQueueStatuses.Rejected, task.Status);
        Assert.NotNull(task.FinishedAt);
        var queue = new ExecutionQueueService(db, current);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryByInternalIdAsync(task.Id));
        Assert.Equal(ExecutionQueueStatuses.Rejected, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == task.Id)).Status);
    }

    [Fact]
    public async Task RejectingPositionLaborRoleCreateRemovesItsInertDraft()
    {
        // Valida la decisión y la limpieza funcional; la integridad relacional se cubre con SQL Server.
        var current = new CurrentSysUser();
        await using var db = CreateDatabase(current);
        var currentUser = new SysUser
        {
            PublicId = current.SysUserPublicId!.Value,
            Username = current.Username,
            IsActive = true
        };
        var requester = new SysUser
        {
            PublicId = Guid.NewGuid(),
            Username = "requester-position-role",
            IsActive = true
        };
        db.SysUsers.AddRange(currentUser, requester);
        await db.SaveChangesAsync();
        current.SysUserId = currentUser.Id;

        var draft = new PositionLaborRole
        {
            PositionId = 101,
            LaborRoleId = 202,
            Status = "Pending"
        };
        db.PositionLaborRoles.Add(draft);
        await db.SaveChangesAsync();

        var task = await NewPausedTaskAsync(db, requester.Id, requiredApprovalCount: 1, allowRequesterSelfApproval: false);
        task.JobType = ExecutionQueueTypes.FormalOrganizationLifecycle;
        task.EntityType = ModelActionExecutionPolicies.PositionLaborRoleEntityType;
        task.EntityId = draft.Id;
        task.OperationType = ExecutionOperationTypes.Create;
        task.PayloadJson = JsonSerializer.Serialize(new
        {
            requiredApprovalCount = 1,
            allowRequesterSelfApproval = false,
            approvalLevels = JsonDocument.Parse(task.PayloadJson).RootElement.GetProperty("approvalLevels").Clone(),
            operationVariant = FormalOrganizationModelProposalVariants.PositionLaborRole
        });
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();
        db.AccessChangeEntitySnapshots.Add(new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = task.Id,
            EntityType = task.EntityType,
            EntityId = draft.Id,
            BeforeJson = "{}",
            AfterJson = JsonSerializer.Serialize(new
            {
                draft.PositionId,
                draft.LaborRoleId,
                Status = "Active"
            })
        });
        await db.SaveChangesAsync();

        var service = new AccessChangeTaskApplicationService(db, current);
        var response = await service.RejectAsync(
            task.PublicId,
            new AccessChangeApprovalDecisionRequest("La propuesta no corresponde"));

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        Assert.Equal(ExecutionQueueStatuses.Rejected, task.Status);
        Assert.False(await db.PositionLaborRoles.IgnoreQueryFilters().AnyAsync(x => x.Id == draft.Id));
        Assert.Equal(
            AccessChangeSnapshotStatuses.Rejected,
            await db.AccessChangeEntitySnapshots
                .Where(x => x.ExecutionQueueItemId == task.Id)
                .Select(x => x.Status)
                .SingleAsync());
    }

    [Fact]
    public async Task RejectingPositionCreateSoftDeletesItsInertDraft()
    {
        // La propuesta todavía no fue aplicada; rechazarla no constituye restauración administrativa.
        var current = new CurrentSysUser();
        await using var db = CreateDatabase(current);
        var currentUser = new SysUser
        {
            PublicId = current.SysUserPublicId!.Value,
            Username = current.Username,
            IsActive = true
        };
        var requester = new SysUser
        {
            PublicId = Guid.NewGuid(),
            Username = "requester-position",
            IsActive = true
        };
        db.SysUsers.AddRange(currentUser, requester);
        await db.SaveChangesAsync();
        current.SysUserId = currentUser.Id;

        var draft = new Position
        {
            Code = "PENDING-POSITION",
            Name = "Posición pendiente",
            Description = string.Empty,
            Criticality = "Medium",
            Status = "Pending"
        };
        db.Positions.Add(draft);
        await db.SaveChangesAsync();

        var task = await NewPausedTaskAsync(db, requester.Id, requiredApprovalCount: 1, allowRequesterSelfApproval: false);
        task.JobType = ExecutionQueueTypes.PositionModelApplication;
        task.EntityType = ModelActionExecutionPolicies.PositionEntityType;
        task.EntityId = draft.Id;
        task.OperationType = ExecutionOperationTypes.Create;
        task.PayloadJson = JsonSerializer.Serialize(new
        {
            requiredApprovalCount = 1,
            allowRequesterSelfApproval = false,
            approvalLevels = JsonDocument.Parse(task.PayloadJson).RootElement.GetProperty("approvalLevels").Clone(),
            operationVariant = FormalOrganizationModelProposalVariants.Position
        });
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();
        db.AccessChangeEntitySnapshots.Add(new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = task.Id,
            EntityType = task.EntityType,
            EntityId = draft.Id,
            BeforeJson = "{}",
            AfterJson = JsonSerializer.Serialize(new
            {
                draft.PublicId,
                draft.Code,
                draft.Name,
                draft.Description,
                draft.Criticality,
                Status = "Active",
                LaborRoleIds = Array.Empty<Guid>()
            })
        });
        await db.SaveChangesAsync();

        var service = new AccessChangeTaskApplicationService(db, current);
        var response = await service.RejectAsync(
            task.PublicId,
            new AccessChangeApprovalDecisionRequest("La propuesta no corresponde"));

        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        Assert.Equal(ExecutionQueueStatuses.Rejected, task.Status);
        Assert.False(await db.Positions.AnyAsync(x => x.Id == draft.Id));
        Assert.True(await db.Positions.IgnoreQueryFilters()
            .Where(x => x.Id == draft.Id)
            .Select(x => x.IsDeleted)
            .SingleAsync());
        Assert.Equal(
            AccessChangeSnapshotStatuses.Rejected,
            await db.AccessChangeEntitySnapshots
                .Where(x => x.ExecutionQueueItemId == task.Id)
                .Select(x => x.Status)
                .SingleAsync());
    }

    [Fact]
    public async Task PublicTaskProjectionIncludesCurrentAndTotalProgress()
    {
        await using var db = CreateDatabase();
        var task = await NewPausedTaskAsync(db, null, requiredApprovalCount: 0, allowRequesterSelfApproval: true);
        task.Status = ExecutionQueueStatuses.Running;
        task.ProgressPercent = 60;
        task.ProgressCurrent = 3;
        task.ProgressTotal = 5;
        db.ExecutionQueueItems.Add(task);
        await db.SaveChangesAsync();
        var service = new AccessChangeTaskApplicationService(db, new CurrentSysUser());

        var result = await service.ListAsync(
            1,
            10,
            task.PublicId.ToString(),
            ExecutionQueueStatuses.Running);

        var projected = Assert.Single(result.Items);
        Assert.Equal(60, projected.ProgressPercent);
        Assert.Equal(3L, projected.ProgressCurrent);
        Assert.Equal(5L, projected.ProgressTotal);
    }

    private static SataxisDbContext CreateDatabase(ICurrentSysUserService? current = null)
    {
        return new(
            new DbContextOptionsBuilder<SataxisDbContext>()
                .UseInMemoryDatabase($"action-governance-{Guid.NewGuid():N}")
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options,
            current);
    }

    private static async Task<ExecutionQueueItem> NewPausedTaskAsync(SataxisDbContext db,
        long? requesterId,
        int requiredApprovalCount,
        bool allowRequesterSelfApproval
    )
    {
        var approvalGroupId = requiredApprovalCount > 0 ? await ConfigureApprovalGroupAsync(db) : (Guid?)null;
        return new()
        {
            PublicId = Guid.NewGuid(),
            QueueName = "iam-access",
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            EntityType = ModelActionExecutionPolicies.PersonEntityType,
            EntityId = db.Persons.Local.FirstOrDefault()?.Id,
            OperationType = ExecutionOperationTypes.Delete,
            Status = ExecutionQueueStatuses.Paused,
            PayloadJson = JsonSerializer.Serialize(new
            {
                approvalLevels = Enumerable.Range(0, requiredApprovalCount).Select(_ => new ApprovalLevelDefinition { GroupId = approvalGroupId }).ToArray(),
                requiredApprovalCount,
                allowRequesterSelfApproval
            }),
            ResultJson = "{}",
            CreatedBySysUserId = requesterId
        };
    }

    private static async Task<Guid> ConfigureApprovalGroupAsync(SataxisDbContext db)
    {
        var group = await db.SysGroups.SingleOrDefaultAsync(value => value.Code == "TEST_APPROVERS");
        if (group is null) { group = new SysGroup { Code = "TEST_APPROVERS", Name = "Aprobadores seleccionados", IsActive = true }; db.SysGroups.Add(group); }
        var role = await db.SysRoles.SingleOrDefaultAsync(value => value.Code == SysRoleCodes.SuperAdministrator);
        if (role is null) { role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true }; db.AddInitialRoleGrants(role); }
        if (!await db.SysUsers.AnyAsync()) db.SysUsers.Add(new SysUser { Username = "admin", DisplayName = "Aprobador de prueba", IsActive = true });
        await db.SaveChangesAsync();
        foreach (var user in await db.SysUsers.Where(value => value.IsActive).ToArrayAsync())
        {
            if (!await db.SysUserRoles.AnyAsync(value => value.SysUserId == user.Id && value.SysRoleId == role.Id)) db.SysUserRoles.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
            if (!await db.SysUserGroups.AnyAsync(value => value.SysUserId == user.Id && value.SysGroupId == group.Id)) db.SysUserGroups.Add(new SysUserGroup { SysUserId = user.Id, SysGroupId = group.Id });
        }
        await db.SaveChangesAsync();
        return group.PublicId;
    }
    private sealed class CurrentSysUser : ICurrentSysUserService
    {
        public CurrentSysUser(string username = "admin")
        {
            Username = username;
        }

        public Guid? SysUserPublicId { get; } = Guid.NewGuid();
        public long? SysUserId { get; set; }
        public string Username { get; }
        public IReadOnlyList<string> Roles => new[] { SysRoleCodes.SuperAdministrator };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "tests";
        public string CorrelationId => "tests";
        public string RequestPath => "/tests";
        public string HttpMethod => "POST";
    }
}
