using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RejectionOfOneUserFlowRejectsTheWholeProposalAndPreservesItsOtherDecisions()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, _, _) = await SeedAsync(db);
        var target = new SysUser { Username = "rechazo", Email = "rechazo@example.invalid", DisplayName = "Conservar", IsActive = true };
        db.Add(target); await db.SaveChangesAsync();
        var service = Users(db, requester); var current = (await service.GetSysUserAsync(target.PublicId))!;
        var request = new PutSysUserRequest { Username = current.Username, Email = current.Email, DisplayName = "No aplicar", IsActive = false, PersonId = current.PersonId,
            RowVersion = current.RowVersion, SysGroupIds = current.SysGroupIds, SysRoleIds = current.SysRoleIds,
            SysGroupCollectionVersion = current.SysGroupCollectionVersion, SysRoleCollectionVersion = current.SysRoleCollectionVersion,
            OperationReason = "Revisar asignaciones de usuario." };
        var response = await service.UpdateSysUserAsync(target.PublicId, request);
        Assert.True(response.Status == OperationStatus.Success, response.Error);
        var task = await TaskAsync(db, response.Value!.GovernedTask!);
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, flows.Length);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Primero aprobado", flows[0].PublicId))).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).RejectAsync(task.PublicId, new("Segundo rechazado", flows[1].PublicId))).Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyModelByInternalTaskIdAsync(task.Id));
        await using var verify = fixture.CreateContext();
        var unchanged = await verify.SysUsers.SingleAsync(x => x.Id == target.Id);
        Assert.Equal("Conservar", unchanged.DisplayName); Assert.True(unchanged.IsActive);
        Assert.Equal("Approved", (await verify.ApprovalWorkflows.SingleAsync(x => x.Id == flows[0].Id)).Status);
        Assert.Equal("Rejected", (await verify.ApprovalWorkflows.SingleAsync(x => x.Id == flows[1].Id)).Status);
        Assert.Equal(ExecutionQueueStatuses.Rejected, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id)).Status);
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UserProfileStateGroupsAndDirectRolesWaitForThreeFlowsAndPreserveObservedAdMemberships()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, _, _) = await SeedAsync(db);
        var target = new SysUser { Username = "destino", Email = "destino@example.invalid", DisplayName = "Nombre original", IsActive = true };
        var first = new SysRole { Code = "PRIMER_ACCESO", Name = "Primer acceso", IsActive = true };
        var second = new SysRole { Code = "SEGUNDO_ACCESO", Name = "Segundo acceso", IsActive = true };
        var firstGroup = new SysGroup { Code = "GRUPO_A", Name = "Grupo A", GroupSource = SysGroupSources.Internal, IsActive = true };
        var secondGroup = new SysGroup { Code = "GRUPO_B", Name = "Grupo B", GroupSource = SysGroupSources.Internal, IsActive = true };
        var adGroup = new SysGroup { Code = "AD", Name = "Observado en AD", GroupSource = SysGroupSources.ActiveDirectory, IsActive = true };
        db.AddRange(target, first, second, firstGroup, secondGroup, adGroup); await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = target.Id, SysRoleId = first.Id },
            new SysUserGroup { SysUserId = target.Id, SysGroupId = firstGroup.Id, Source = SysGroupSources.Internal },
            new SysUserGroup { SysUserId = target.Id, SysGroupId = adGroup.Id, Source = SysGroupSources.ActiveDirectory }); await db.SaveChangesAsync();
        var service = Users(db, requester); var current = (await service.GetSysUserAsync(target.PublicId))!;
        var request = new PutSysUserRequest { Username = current.Username, Email = current.Email, DisplayName = "Nombre aprobado", IsActive = false, PersonId = null,
            RowVersion = current.RowVersion, SysGroupIds = [secondGroup.PublicId], SysRoleIds = [second.PublicId],
            SysGroupCollectionVersion = current.SysGroupCollectionVersion, SysRoleCollectionVersion = current.SysRoleCollectionVersion,
            OperationReason = "Actualizar perfil y asignaciones." };
        var result = await service.UpdateSysUserAsync(current.Id, request); Assert.True(result.Status == OperationStatus.Success, result.Error);
        var task = await TaskAsync(db, result.Value!.GovernedTask!);
        // Grupos y Roles directos comparten la intención pública de asignaciones.
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal(3, flows.Length);
        foreach (var flow in flows)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Revisado", flow.PublicId))).Status);
            await using var pending = fixture.CreateContext(); var effective = await pending.SysUsers.SingleAsync(x => x.Id == target.Id);
            Assert.True(effective.IsActive); Assert.Equal("Nombre original", effective.DisplayName);
            Assert.Equal(first.Id, (await pending.SysUserRoles.SingleAsync(x => x.SysUserId == target.Id)).SysRoleId);
        }
        await ApplyAsync(db, requester, task);
        await using var verify = fixture.CreateContext(); var saved = await verify.SysUsers.SingleAsync(x => x.Id == target.Id);
        Assert.False(saved.IsActive); Assert.Equal("Nombre aprobado", saved.DisplayName);
        Assert.Equal(second.Id, (await verify.SysUserRoles.SingleAsync(x => x.SysUserId == target.Id)).SysRoleId);
        Assert.True(await verify.SysUserGroups.AnyAsync(x => x.SysUserId == target.Id && x.SysGroupId == secondGroup.Id && x.Source == SysGroupSources.Internal));
        Assert.True(await verify.SysUserGroups.AnyAsync(x => x.SysUserId == target.Id && x.SysGroupId == adGroup.Id && x.Source == SysGroupSources.ActiveDirectory));
        var appliedAudits = await verify.AuditLogs.Where(x =>
            (x.TargetEntityType == nameof(SysUser) && x.Action == "Update")
            || ((x.TargetEntityType == nameof(SysUserGroup) || x.TargetEntityType == nameof(SysUserRole))
                && (x.Action == "Create" || x.Action == "Delete"))).ToArrayAsync();
        Assert.Equal(5, appliedAudits.Length);
        Assert.All(appliedAudits, audit =>
        {
            Assert.Equal(request.OperationReason, audit.Justification);
            using var context = JsonDocument.Parse(audit.OperationReasonContextJson);
            Assert.Equal("HumanReused", context.RootElement.GetProperty("origin").GetString());
            Assert.Equal(task.PublicId.ToString(), context.RootElement.GetProperty("originTaskId").GetString());
        });
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UserCreationReservesInactiveIdentityWithoutPrivilegesAndNeverPublishesPasswordOrHash()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, _, _) = await SeedAsync(db);
        var role = new SysRole { Code = "ACCESO", Name = "Acceso", IsActive = true }; db.Add(role); await db.SaveChangesAsync();
        const string password = "Clave-ficticia-del-caso-123!";
        var result = await Users(db, requester).CreateSysUserAsync(new("alta", "alta@example.invalid", "Alta pendiente", SysUserTypes.Internal, true, null, password, password)
            { SysRoleIds = [role.PublicId], OperationReason = "Crear usuario con rol de prueba." });
        Assert.True(result.Status == OperationStatus.Success, result.Error); var response = result.Value!;
        Assert.True(response.CreationPending); Assert.False(response.IsActive); Assert.Empty(response.SysRoleIds);
        Assert.False(await db.SysUsers.AnyAsync(x => x.PublicId == response.Id));
        var reserved = await db.SysUsers.IgnoreQueryFilters().SingleAsync(x => x.PublicId == response.Id);
        Assert.True(new Pbkdf2PasswordHasher().VerifyPassword(password, reserved.PasswordHash));
        // Una reserva no autentica ni llega a invocar el directorio o emitir un token.
        var auth = new SATAxis.Infrastructure.Services.AuthService(db, new Pbkdf2PasswordHasher(), null!, new Actor(requester),
            PartialUpdateSqlFixture.Audit(db), null!, new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => auth.LoginAsync(new(reserved.Username, password)));
        Assert.True(await db.AuditLogs.AnyAsync(x => x.Action == "LoginFailed" && x.TargetEntityPublicId == reserved.PublicId));
        var task = await TaskAsync(db, response.GovernedTask!); var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id);
        foreach (var text in new[] { task.PayloadJson, snapshot.BeforeJson, snapshot.AfterJson, snapshot.ApplicationCheckpointJson! })
        { Assert.DoesNotContain(password, text); Assert.DoesNotContain(reserved.PasswordHash, text); }
        await ApproveAllAsync(db, approver, task); await ApplyAsync(db, requester, task);
        await using var verify = fixture.CreateContext(); var effective = await verify.SysUsers.SingleAsync(x => x.Id == reserved.Id);
        Assert.True(effective.IsActive); Assert.False(effective.CreationPending);
        Assert.Equal(role.Id, (await verify.SysUserRoles.SingleAsync(x => x.SysUserId == effective.Id)).SysRoleId);
        foreach (var entityType in new[] { nameof(SysUser), nameof(SysUserRole) })
        {
            var audit = await verify.AuditLogs.SingleAsync(x => x.TargetEntityType == entityType && x.Action == "Create");
            Assert.Equal("Crear usuario con rol de prueba.", audit.Justification);
            using var context = JsonDocument.Parse(audit.OperationReasonContextJson);
            Assert.Equal(task.PublicId.ToString(), context.RootElement.GetProperty("originTaskId").GetString());
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LastAdministratorCanReplaceGroupPrivilegeWithDirectRoleInOneImmediateAtomicCommand()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, _, _) = await SeedAsync(db);
        requester.IsActive = false; approver.IsActive = false;
        foreach (var policy in await db.ActionGovernancePolicies.Where(x => x.EntityType == nameof(SysUser)).ToArrayAsync())
        { policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = []; }
        var target = new SysUser { Username = "ultimo", Email = "ultimo@example.invalid", DisplayName = "Último administrador", IsActive = true };
        var group = new SysGroup { Code = "ADMIN_GRUPO", Name = "Administradores", IsActive = true };
        db.AddRange(target, group); await db.SaveChangesAsync(); var admin = await db.SysRoles.SingleAsync(x => x.Code == SysRoleCodes.SuperAdministrator);
        db.AddRange(new SysGroupRole { SysGroupId = group.Id, SysRoleId = admin.Id }, new SysUserGroup { SysUserId = target.Id, SysGroupId = group.Id, Source = SysGroupSources.Internal }); await db.SaveChangesAsync();
        var service = Users(db, target, new AuditWriter(db, new Actor(target), NullLogger<AuditWriter>.Instance), local: true);
        var original = (await service.GetSysUserAsync(target.PublicId))!;
        var after = new PutSysUserRequest { Username = original.Username, Email = original.Email, DisplayName = original.DisplayName, IsActive = true, PersonId = null,
            RowVersion = original.RowVersion, SysGroupIds = [], SysRoleIds = [admin.PublicId],
            SysGroupCollectionVersion = original.SysGroupCollectionVersion, SysRoleCollectionVersion = original.SysRoleCollectionVersion,
            OperationReason = "Reemplazar asignación administrativa." };
        var result = await service.UpdateSysUserAsync(original.Id, after); Assert.True(result.Status == OperationStatus.Success, result.Error);
        Assert.Equal("Applied", result.Value!.GovernedTask!.ApplicationStatus);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        await using var verify = fixture.CreateContext(); Assert.Empty(await verify.SysUserGroups.Where(x => x.SysUserId == target.Id).ToArrayAsync());
        Assert.True(await verify.SysUserRoles.AnyAsync(x => x.SysUserId == target.Id && x.SysRoleId == admin.Id));
        var directAudits = await verify.AuditLogs.Where(x =>
            (x.TargetEntityType == nameof(SysUserGroup) || x.TargetEntityType == nameof(SysUserRole))
            && (x.Action == "Create" || x.Action == "Delete")).ToArrayAsync();
        Assert.Equal(2, directAudits.Length);
        Assert.All(directAudits, audit =>
        {
            Assert.Equal(after.OperationReason, audit.Justification);
            using var context = JsonDocument.Parse(audit.OperationReasonContextJson);
            Assert.Equal(result.Value.GovernedTask.Id, context.RootElement.GetProperty("originTaskId").GetGuid());
        });
    }

    private static SysUserSecurityAssignmentService Users(SataxisDbContext db, SysUser actor, IAuditWriter? audit = null, bool local = false)
    {
        var current = new Actor(actor) { ModelSubmissionKey = local ? Guid.NewGuid() : null };
        return new(new EfApplicationDataSession(db), audit ?? PartialUpdateSqlFixture.Audit(db), new Pbkdf2PasswordHasher(), current,
            local ? new AccessChangeTaskApplicationService(db, current, audit: audit ?? PartialUpdateSqlFixture.Audit(db)) : Tasks(db, actor));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentAdministratorWithdrawalsPreserveOneEffectiveAdministrator()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var administrator = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var first = new SysUser { Username = "primero", Email = "primero@example.invalid", DisplayName = "Primero", IsActive = true };
        var second = new SysUser { Username = "segundo", Email = "segundo@example.invalid", DisplayName = "Segundo", IsActive = true };
        var group = new SysGroup { Code = "ADMIN_INTERNO", Name = "Administradores internos", IsActive = true };
        setup.AddRange(administrator, first, second, group);
        await setup.SaveChangesAsync();
        setup.AddRange(new SysUserRole { SysUserId = first.Id, SysRoleId = administrator.Id },
            new SysGroupRole { SysGroupId = group.Id, SysRoleId = administrator.Id },
            new SysUserGroup { SysUserId = second.Id, SysGroupId = group.Id, Source = SysGroupSources.Internal });
        await setup.SaveChangesAsync();

        await using var firstContext = fixture.CreateContext();
        await using var secondContext = fixture.CreateContext();
        var firstService = Users(firstContext, first, local: true);
        var secondService = Users(secondContext, second, local: true);
        var firstOriginal = (await firstService.GetSysUserAsync(first.PublicId))!;
        var secondOriginal = (await secondService.GetSysUserAsync(second.PublicId))!;
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstWithdrawal = WithdrawAsync(firstService, firstOriginal);
        var secondWithdrawal = WithdrawAsync(secondService, secondOriginal);
        start.SetResult();
        var results = await Task.WhenAll(firstWithdrawal, secondWithdrawal);

        Assert.Single(results, result => result.Value?.GovernedTask?.ApplicationStatus == "Applied");
        var refused = Assert.Single(results, result => result.Value?.GovernedTask?.ApplicationStatus != "Applied");
        if (refused.Status == OperationStatus.ValidationError)
            Assert.Contains("administrador efectivo", refused.Error);
        else
            Assert.Equal("Failed", refused.Value?.GovernedTask?.ApplicationStatus);
        await using var verify = fixture.CreateContext();
        var direct = await verify.SysUserRoles.CountAsync(link => link.SysRoleId == administrator.Id);
        var inherited = await verify.SysUserGroups.CountAsync(link => link.SysGroupId == group.Id);
        Assert.Equal(1, direct + inherited);
        var remaining = direct == 1 ? first : second;
        var remainingService = Users(verify, remaining, local: true);
        var retry = await WithdrawAsync(remainingService, (await remainingService.GetSysUserAsync(remaining.PublicId))!);
        Assert.Equal(OperationStatus.ValidationError, retry.Status);
        Assert.Contains("administrador efectivo", retry.Error);

        async Task<OperationResult<SysUserResponse>> WithdrawAsync(SysUserSecurityAssignmentService service, SysUserResponse original)
        {
            await start.Task;
            return await service.UpdateSysUserAsync(original.Id, new PutSysUserRequest
            {
                Username = original.Username,
                Email = original.Email,
                DisplayName = original.DisplayName,
                IsActive = true,
                RowVersion = original.RowVersion,
                SysRoleIds = [],
                SysRoleCollectionVersion = original.SysRoleCollectionVersion,
                SysGroupIds = [],
                SysGroupCollectionVersion = original.SysGroupCollectionVersion,
                OperationReason = "Retiro administrativo concurrente."
            });
        }
    }
}
