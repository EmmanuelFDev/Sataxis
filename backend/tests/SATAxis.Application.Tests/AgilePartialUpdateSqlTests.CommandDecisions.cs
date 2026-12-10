using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    public static IEnumerable<object[]> RootCommandDecisions()
    {
        foreach (var kind in new[] { "Tribe", "Squad", "Chapter", "Guild", "Role" })
            foreach (var operation in new[] { "Create", "UpdateAttributes", "Activate", "Deactivate", "Delete" })
                foreach (var approve in new[] { false, true }) yield return [kind, operation, approve];
    }

    [LiveSqlServerTheory, MemberData(nameof(RootCommandDecisions)), Trait("Category", "LiveConnector")]
    public async Task AgileRootCommandNotifiesItsOwnApproverAndWaitsForTheExactDecision(string kind, string operation, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seeds = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var (requester, approver) = await DecisionActorsAsync(db);
        var seed = seeds.Single(x => x.Kind == kind);
        if (kind == "Tribe" && operation == ExecutionOperationTypes.Delete)
            db.AgileSquads.RemoveRange(await db.AgileSquads.ToArrayAsync());
        if (operation == ExecutionOperationTypes.Activate) SetDecisionRootStatus(await EntityAsync(db, seed), "Inactivo");
        db.Add(DecisionPolicy("Agile" + kind, operation, approver)); await db.SaveChangesAsync();
        var service = DecisionService(db, requester);
        if (operation == ExecutionOperationTypes.Delete)
        {
            if (kind == "Role") await service.DeleteRoleModelAsync(seed.PublicId, "Baja con decisión propia");
            else await service.DeleteStructureAsync(kind, seed.PublicId, "Baja con decisión propia");
        }
        else if (kind == "Role")
        {
            var current = await db.AgileRoles.SingleAsync(x => x.Id == seed.Id);
            var request = new SaveAgileRoleModelRequest(operation == "Create" ? "ROL-NUEVO" : current.Code,
                operation == "UpdateAttributes" ? "Nombre aprobado" : current.Name, current.Description,
                operation == "Deactivate" ? "Inactivo" : "Activo", current.ValidFrom, current.ValidTo, "Decisión propia")
                { RowVersion = operation == "Create" ? null : Convert.ToBase64String(current.RowVersion) };
            var saved = await service.SaveRoleModelAsync(operation == "Create" ? null : seed.PublicId, request);
            var row = await db.AgileRoles.SingleAsync(x => x.PublicId == saved.Id); seed = new(kind, row.Id, row.PublicId);
        }
        else
        {
            var current = (await service.GetStructureAsync(kind, seed.PublicId))!;
            var request = AgileStructureUpdateContract.FromModel(current) with
            {
                Code = operation == "Create" ? "NUEVA-" + kind : current.Code,
                Name = operation == "UpdateAttributes" ? "Nombre aprobado" : current.Name,
                Status = operation == "Deactivate" ? "Inactivo" : "Activo", Reason = "Decisión propia"
            };
            var saved = await service.SaveStructureAsync(kind, operation == "Create" ? null : seed.PublicId, request);
            seed = new(kind, saved.InternalId, saved.Id);
        }
        db.ChangeTracker.Clear(); var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal("Agile" + kind, task.EntityType); Assert.Equal(seed.Id, task.EntityId); Assert.Equal(operation, task.OperationType);
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(); var before = await EntityIncludingDeletedAsync(db, seed);
        var version = before.RowVersion.ToArray(); var previousStatus = ReadEntityStatus(before);
        async Task Apply() => await ApplyAsync(db, seed, snapshot.AfterJson, task.Id);
        await DecideCommandAsync(db, task, approver, approve, Apply, async () =>
        {
            await using var check = fixture.CreateContext(); var unchanged = await EntityIncludingDeletedAsync(check, seed);
            Assert.Equal(version, unchanged.RowVersion); Assert.Equal(previousStatus, ReadEntityStatus(unchanged)); Assert.False(unchanged.IsDeleted);
        });
        await using var verify = fixture.CreateContext(); var savedEntity = await EntityIncludingDeletedAsync(verify, seed);
        var applied = await verify.AccessChangeEntitySnapshots.SingleAsync();
        if (!approve)
        {
            Assert.Null(applied.AppliedAt);
            Assert.True(operation == "Create" ? savedEntity.IsDeleted || ReadEntityStatus(savedEntity) is "Pendiente" or "Pending"
                : !savedEntity.IsDeleted && ReadEntityStatus(savedEntity) == previousStatus);
            Assert.Empty(await verify.AuditLogs.Where(x => x.Action == "ApplyAgileModelChange").ToArrayAsync()); return;
        }
        Assert.NotNull(applied.AppliedAt); Assert.Equal(operation == "Delete", savedEntity.IsDeleted);
        if (operation != "Delete") Assert.Equal(operation == "Deactivate" ? "Inactivo" : "Activo", ReadEntityStatus(savedEntity));
        if (operation == "UpdateAttributes") Assert.Equal("Nombre aprobado", DecisionRootName(savedEntity));
        Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "ApplyAgileModelChange"));
        await Apply();
        await using var replay = fixture.CreateContext();
        Assert.Equal(savedEntity.RowVersion, (await EntityIncludingDeletedAsync(replay, seed)).RowVersion);
        Assert.Equal(applied.AppliedAt, (await verify.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
        Assert.Equal(1, await verify.AuditLogs.CountAsync(x => x.Action == "ApplyAgileModelChange"));
    }

    private static async Task DecideCommandAsync(SataxisDbContext db, ExecutionQueueItem task, SysUser approver,
        bool approve, Func<Task> apply, Func<Task> assertPending)
    {
        Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, approver.Id, task.PublicId, flow.PublicId);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(apply); await assertPending(); db.ChangeTracker.Clear();
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new DecisionActor(approver));
        var result = approve ? await decisions.ApproveAsync(task.PublicId, new("Aprobado", flow.PublicId))
            : await decisions.RejectAsync(task.PublicId, new("Rechazado", flow.PublicId));
        Assert.Equal(UseCaseHttpStatus.Ok, result.Status); db.ChangeTracker.Clear();
        task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (approve) await apply(); else await Assert.ThrowsAsync<InvalidOperationException>(apply);
    }

    private static async Task<(SysUser Requester, SysUser Approver)> DecisionActorsAsync(SataxisDbContext db)
    {
        var requester = new SysUser { Username = "solicita", DisplayName = "Solicitante", Email = "solicita@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprueba", DisplayName = "Aprobador", Email = "aprueba@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Superadministrador", IsActive = true };
        db.AddRange(requester, approver, role); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync(); return (requester, approver);
    }

    private static ActionGovernancePolicy DecisionPolicy(string entity, string operation, SysUser approver) => new()
    {
        Code = "DECISION", Name = "Decisión propia Agile", EntityType = entity, OperationType = operation,
        ExecutionMode = ActionExecutionModes.Governed, Status = GovernancePolicyStatuses.Active,
        RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }]
    };
    private static AgileEnterpriseService DecisionService(SataxisDbContext db, SysUser requester) =>
        new(db, new AccessChangeTaskApplicationService(db, new DecisionActor(requester), audit: PartialUpdateSqlFixture.Audit(db)));
    private static string DecisionRootName(PublicEntity entity) => entity switch
    { AgileTribe x => x.Name, AgileSquad x => x.Name, AgileChapter x => x.Name, AgileGuild x => x.Name, AgileRole x => x.Name, _ => throw new ArgumentException("Entidad Agile inválida.") };
    private static void SetDecisionRootStatus(PublicEntity entity, string status)
    {
        switch (entity)
        { case AgileTribe x: x.Status = status; break; case AgileSquad x: x.Status = status; break; case AgileChapter x: x.Status = status; break;
            case AgileGuild x: x.Status = status; break; case AgileRole x: x.Status = status; break; default: throw new ArgumentException("Entidad Agile inválida."); }
    }
    private sealed class DecisionActor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de decisiones Agile"; public string CorrelationId => "decision-agile";
        public string RequestPath => "/api/agile"; public string HttpMethod => "POST";
    }
}
