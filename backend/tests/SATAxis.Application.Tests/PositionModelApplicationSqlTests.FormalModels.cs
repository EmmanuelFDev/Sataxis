using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task PositionRoleLinkRequiresHumanReasonAndKeepsItOutsideDefinition(bool creating)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        var (requester, approver) = await ActorsAsync(db);
        db.Add(Policy(nameof(Position), "AddLaborRole", approver));
        if (!creating) db.Add(Policy(nameof(Position), "RemoveLaborRole", approver));
        await db.SaveChangesAsync();
        var link = await db.PositionLaborRoles.SingleAsync();
        var service = new FormalOrganizationRelationshipLifecycleService(db,
            new AuditWriter(db, new Actor(requester), Microsoft.Extensions.Logging.Abstractions.NullLogger<AuditWriter>.Instance),
            new AccessChangeTaskApplicationService(db, new Actor(requester)), new AccessImpactPopulationQuery(db), null!);
        var request = new SavePositionLaborRoleRequest(seed.Position.PublicId, seed.Roles[1].PublicId, "Active")
        { RowVersion = creating ? null : link.RowVersion };
        await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() =>
            service.SavePositionLaborRoleAsync(creating ? null : link.PublicId, request));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        var result = await service.SavePositionLaborRoleAsync(creating ? null : link.PublicId,
            request with { OperationReason = "Se modificó la función" });
        Assert.Equal(creating ? UseCaseHttpStatus.Created : UseCaseHttpStatus.Ok, result.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        using var payload = JsonDocument.Parse(task.PayloadJson);
        Assert.Equal("Se modificó la función", payload.RootElement.GetProperty("reason").GetString());
        var reasonContext = payload.RootElement.GetProperty("reasonContext");
        Assert.Equal("HumanCaptured", reasonContext.GetProperty("origin").GetString());
        Assert.Equal(requester.PublicId, reasonContext.GetProperty("authorUserId").GetGuid());
        using var definition = JsonDocument.Parse(payload.RootElement.GetProperty("modelDefinitionJson").GetString()!);
        Assert.False(definition.RootElement.TryGetProperty("OperationReason", out _));
        Assert.False(definition.RootElement.TryGetProperty("operationReason", out _));
        var audit = await db.AuditLogs.SingleAsync(x => x.TargetEntityType == nameof(PositionLaborRole));
        Assert.Equal("Se modificó la función", audit.Justification);
        using var auditContext = JsonDocument.Parse(audit.OperationReasonContextJson);
        Assert.Equal("HumanCaptured", auditContext.RootElement.GetProperty("origin").GetString());
        Assert.Equal(requester.PublicId, auditContext.RootElement.GetProperty("authorUserId").GetGuid());
        Assert.True(auditContext.RootElement.GetProperty("required").GetBoolean());
        var detail = await NotificationContextQuery.ForExecutionAsync(db, task, "", default);
        Assert.Equal("Se modificó la función", detail.RequestReason);
        Assert.Equal(requester.Username, detail.OperationReasonAuthor);
        Assert.Equal(requester.Username, detail.OperationReasonInitiator);
    }

    public static IEnumerable<object[]> FormalModelAuthorities() =>
        from kind in new[] { "Context", "LinkCreate", "LinkUpdate", "Unit" }
        from change in new[] { "Version", "Job", "Identity", "Before", "After", "Payload", "Approval", "Checkpoint" }
        select new object[] { kind, change };

    [LiveSqlServerTheory, MemberData(nameof(FormalModelAuthorities)), Trait("Category", "LiveConnector")]
    public async Task FormalModelCommandsRequireTheirOwnApprovedEvidence(string kind, string change)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var command = await PrepareFormalModelCaseAsync(db, kind, approvals: change == "Approval");
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == command.TaskId); await RunAsync(db, task);
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id);
        switch (change)
        {
            case "Version":
                if (kind == "Unit") (await db.OrganizationUnits.SingleAsync(x => x.Id == command.EntityId)).Name += " concurrente";
                else if (kind == "Context") (await db.OrganizationUnitPositions.SingleAsync(x => x.Id == command.EntityId)).UpdatedAt = DateTimeOffset.UtcNow;
                else (await db.PositionLaborRoles.SingleAsync(x => x.Id == command.EntityId)).Status = "Inactive";
                break;
            case "Job": task.JobType = ExecutionQueueTypes.RoleModelApplication; break;
            case "Identity": task.EntityId += 100000; break;
            case "Before": snapshot.BeforeJson = "{\"otraFotografia\":true}"; break;
            case "After": snapshot.AfterJson = "{\"otraPropuesta\":true}"; break;
            case "Payload": var payload = JsonNode.Parse(task.PayloadJson)!.AsObject(); payload["execute"] = false; task.PayloadJson = payload.ToJsonString(); break;
            case "Checkpoint": snapshot.ApplicationCheckpointJson = null; break;
        }
        await db.SaveChangesAsync(); db.ChangeTracker.Clear(); var version = await FormalModelVersionAsync(db, command);
        UseCaseResponse? response = null;
        var error = await Record.ExceptionAsync(async () => response = await ApplyFormalModelCaseAsync(db, command));
        Assert.True(error is not null || response is not null && (int)response.Status >= 400);
        db.ChangeTracker.Clear(); Assert.Equal(version, await FormalModelVersionAsync(db, command));
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == command.TaskId)).AppliedAt);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.ParentExecutionQueueItemId == command.TaskId));
    }

    [LiveSqlServerTheory, InlineData("Context"), InlineData("LinkCreate"), InlineData("LinkUpdate"), InlineData("Unit"), Trait("Category", "LiveConnector")]
    public async Task FormalModelApplicationIsAtomicAndLeavesItsQueueFree(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var command = await PrepareFormalModelCaseAsync(db, kind, approvals: true);
        await ApproveFormalCaseAsync(db, command);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == command.TaskId); await RunAsync(db, task);
        var version = await FormalModelVersionAsync(db, command);
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyFormalModelCaseAsync(db, command, new FailingAudit()));
        db.ChangeTracker.Clear(); Assert.Equal(version, await FormalModelVersionAsync(db, command));
        var rollback = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == command.TaskId);
        Assert.Null(rollback.AppliedAt); Assert.Null(PolicyAccessReconciliationCheckpoint.Read(rollback.ApplicationCheckpointJson));
        var duration = System.Diagnostics.Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            Assert.True((int)(await ApplyFormalModelCaseAsync(db, command)).Status < 400);
            await AssertProgressAsync(fixture, command.TaskId); return true;
        }, CancellationToken.None, IsolationLevel.Serializable);
        output.WriteLine($"Modelo {kind} y publicación independiente de heartbeat/progreso antes del commit: {duration.Elapsed.TotalMilliseconds:F0} ms.");
        db.ChangeTracker.Clear(); var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == command.TaskId);
        Assert.NotNull(snapshot.AppliedAt); var confirmed = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!;
        Assert.True(confirmed.PopulationResolved); Assert.NotEmpty(confirmed.PersonScopes);
        var frozen = confirmed.Write(null); var appliedVersion = await FormalModelVersionAsync(db, command);
        await AssignAsync(db, command.Seed, 2);
        db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = command.Seed.Roles[1].Id, TechnicalPermissionId = command.Seed.Permissions[4].Id });
        var connection = await db.TechnicalConnections.SingleAsync(); connection.ConfigurationJson = "{\"server\":\"corregido.invalid\",\"port\":636}"; await db.SaveChangesAsync();
        Assert.True((int)(await ApplyFormalModelCaseAsync(db, command)).Status < 400); db.ChangeTracker.Clear();
        Assert.Equal(appliedVersion, await FormalModelVersionAsync(db, command));
        Assert.Equal(frozen, PolicyAccessReconciliationCheckpoint.Read((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == command.TaskId)).ApplicationCheckpointJson)!.Write(null));
    }

    [LiveSqlServerTheory, InlineData("Context", false), InlineData("Context", true), InlineData("LinkCreate", false), InlineData("LinkCreate", true),
        InlineData("LinkUpdate", false), InlineData("LinkUpdate", true), InlineData("Unit", false), InlineData("Unit", true), Trait("Category", "LiveConnector")]
    public async Task FormalModelsConfirmCurrentPeopleWithoutAddingForeignTargets(string kind, bool initial)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var command = await PrepareFormalModelCaseAsync(db, kind, initiallyAssigned: initial);
        if (!initial) await AssignAsync(db, command.Seed, 0);
        await AssignAsync(db, command.Seed, 2, otherPair: true);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == command.TaskId); await RunAsync(db, task);
        Assert.True((int)(await ApplyFormalModelCaseAsync(db, command)).Status < 400); db.ChangeTracker.Clear();
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == command.TaskId)).ApplicationCheckpointJson)!;
        Assert.True(checkpoint.PopulationResolved); Assert.Contains(command.Seed.People[0].Id, checkpoint.PersonScopes.Keys);
        if (kind is "Context" or "Unit") Assert.DoesNotContain(command.Seed.People[2].Id, checkpoint.PersonScopes.Keys);
        foreach (var scope in checkpoint.PersonScopes.Values)
        {
            Assert.DoesNotContain(command.Seed.Permissions[4].Id, scope.TechnicalPermissionIds);
            Assert.DoesNotContain(command.Seed.Permissions[3].Id, scope.TechnicalPermissionIds);
            if (kind == "Context") Assert.DoesNotContain(command.Seed.Permissions[0].Id, scope.TechnicalPermissionIds);
        }
    }

    [LiveSqlServerTheory, InlineData("Context"), InlineData("LinkCreate"), InlineData("LinkUpdate"), InlineData("Unit"), Trait("Category", "LiveConnector")]
    public async Task FormalModelsRejectAnExpandedPhysicalCompositionBeforeApplication(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var command = await PrepareFormalModelCaseAsync(db, kind);
        db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = command.Seed.Roles[1].Id, TechnicalPermissionId = command.Seed.Permissions[4].Id });
        await db.SaveChangesAsync(); var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == command.TaskId); await RunAsync(db, task);
        var version = await FormalModelVersionAsync(db, command);
        await Assert.ThrowsAnyAsync<Exception>(() => ApplyFormalModelCaseAsync(db, command)); db.ChangeTracker.Clear();
        Assert.Equal(version, await FormalModelVersionAsync(db, command));
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == command.TaskId)).AppliedAt);
    }

    [LiveSqlServerTheory, InlineData("Context"), InlineData("LinkCreate"), InlineData("LinkUpdate"), InlineData("Unit"), Trait("Category", "LiveConnector")]
    public async Task RejectingOneFormalFlowPreservesVotesAndPreventsTheWholeChange(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var command = await PrepareFormalModelCaseAsync(db, kind, approvals: true); var version = await FormalModelVersionAsync(db, command);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == command.TaskId);
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).OrderBy(x => x.Id).ToArrayAsync();
        Assert.True(flows.Length > 0, task.PayloadJson);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(command.Approver));
        foreach (var flow in flows.SkipLast(1)) Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Aprobado", flow.PublicId))).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.RejectAsync(task.PublicId, new("Rechazar el guardado completo", flows.Last().PublicId))).Status);
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == command.TaskId); Assert.Equal(ExecutionQueueStatuses.Rejected, task.Status);
        Assert.Equal(flows.Length - 1, await db.ApprovalWorkflows.CountAsync(x => x.SourceId == task.PublicId && x.Status == "Approved"));
        // Una alta rechazada puede retirar su reserva, pero nunca vuelve efectivo el vínculo.
        if (kind != "LinkCreate") Assert.Equal(version, await FormalModelVersionAsync(db, command));
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == command.TaskId)).AppliedAt);
    }

    private static async Task<FormalModelCase> PrepareFormalModelCaseAsync(SataxisDbContext db, string kind, bool approvals = false, bool initiallyAssigned = true)
    {
        var seed = await SeedAsync(db); var (requester, approver) = await ActorsAsync(db);
        if (initiallyAssigned) await AssignAsync(db, seed, 0);
        var actor = new Actor(requester); var audit = PartialUpdateSqlFixture.Audit(db);
        var unit = await db.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId);
        if (approvals)
        {
            if (kind is "Unit" or "Context")
            {
                if (kind == "Unit") db.Add(Policy(nameof(OrganizationUnit), ExecutionOperationTypes.UpdateAttributes, approver));
                db.AddRange(Policy(nameof(OrganizationUnit), "AddContextualLaborRole", approver),
                    Policy(nameof(OrganizationUnit), "RemoveContextualLaborRole", approver));
            }
            else
            {
                db.Add(Policy(nameof(Position), "AddLaborRole", approver));
                if (kind == "LinkUpdate") db.Add(Policy(nameof(Position), "RemoveLaborRole", approver));
            }
            await db.SaveChangesAsync();
        }
        var tasks = new AccessChangeTaskApplicationService(db, actor);
        var relationships = new FormalOrganizationRelationshipLifecycleService(db, audit, tasks, new AccessImpactPopulationQuery(db), null!);
        if (kind == "Context") Assert.Equal(UseCaseHttpStatus.Ok, (await new OrganizationUnitPositionLifecycleService(db, audit, tasks, relationships)
            .SyncLaborRolesAsync(seed.Pairs[0].PublicId, new([seed.Roles[1].PublicId]) { RowVersion = seed.Pairs[0].RowVersion, OperationReason = "Cambió la función" })).Status);
        else if (kind == "Unit")
        {
            var type = await db.OrganizationUnitTypes.SingleAsync(x => x.Id == unit.OrganizationUnitTypeId);
            Assert.True((int)(await new OrganizationTreeAdministrationService(db, null!, tasks, audit).UpdateAsync("unit", unit.PublicId,
                new(unit.Code, "Unidad corregida", unit.Description, unit.Status, type.PublicId, null, null, null, unit.RowVersion,
                    Positions: [new(seed.Position.PublicId, [seed.Roles[1].PublicId])], PositionVersions: [new(seed.Pairs[0].PublicId, seed.Pairs[0].RowVersion)], OperationReason: "Cambió la función"))).Status < 400);
        }
        else if (kind == "LinkCreate") Assert.Equal(UseCaseHttpStatus.Created, (await relationships.SavePositionLaborRoleAsync(null, new(seed.Position.PublicId, seed.Roles[1].PublicId, "Active") { OperationReason = "Cambió la función" })).Status);
        else
        {
            var position = new Position { Code = "DESTINO", Name = "Posición destino" }; db.Add(position); await db.SaveChangesAsync();
            var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id }; db.Add(pair); await db.SaveChangesAsync();
            var link = await db.PositionLaborRoles.SingleAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await relationships.SavePositionLaborRoleAsync(link.PublicId,
                new(position.PublicId, seed.Roles[1].PublicId, "Active") { RowVersion = link.RowVersion, OperationReason = "Cambió la función" })).Status);
        }
        var task = await db.ExecutionQueueItems.SingleAsync(); return new(kind, seed, task.Id, task.EntityId!.Value, requester, approver);
    }

    private static async Task<UseCaseResponse> ApplyFormalModelCaseAsync(SataxisDbContext db, FormalModelCase command, IAuditWriter? audit = null)
    {
        audit ??= PartialUpdateSqlFixture.Audit(db); var tasks = new AccessChangeTaskApplicationService(db, new Actor(command.Requester));
        var relationships = new FormalOrganizationRelationshipLifecycleService(db, audit, tasks, new AccessImpactPopulationQuery(db), null!);
        var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == command.TaskId);
        if (command.Kind == "Context") return await new OrganizationUnitPositionLifecycleService(db, audit, tasks, relationships)
            .ApplyLaborRoleChangeByInternalIdAsync(command.EntityId, snapshot.AfterJson, command.TaskId);
        if (command.Kind == "Unit")
        {
            await new OrganizationTreeAdministrationService(db, null!, tasks, audit).ApplyModelByInternalTaskIdAsync(command.TaskId);
            return UseCaseResponse.Ok();
        }
        return await relationships.ApplyPositionLaborRoleChangeByInternalIdAsync(command.EntityId, snapshot.AfterJson, command.TaskId);
    }

    private static Task<byte[]> FormalModelVersionAsync(SataxisDbContext db, FormalModelCase command) => command.Kind switch
    {
        "Context" => db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == command.EntityId).Select(x => x.RowVersion).SingleAsync(),
        "Unit" => db.OrganizationUnits.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == command.EntityId).Select(x => x.RowVersion).SingleAsync(),
        _ => db.PositionLaborRoles.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == command.EntityId).Select(x => x.RowVersion).SingleAsync()
    };

    private static async Task ApproveFormalCaseAsync(SataxisDbContext db, FormalModelCase command)
    {
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == command.TaskId);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(command.Approver));
        foreach (var flow in await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId && x.Status == "Pending").OrderBy(x => x.Id).ToArrayAsync())
            Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Aprobado", flow.PublicId))).Status);
    }

    private sealed record FormalModelCase(string Kind, Seed Seed, long TaskId, long EntityId, SysUser Requester, SysUser Approver);
}
