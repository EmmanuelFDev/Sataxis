using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManualPermissionWithoutApprovalsCanCompleteAndReachNegativeVerification(bool storedCreated)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var permission = await db.TechnicalPermissions.SingleAsync();
        var verifier = new SysUser { Username = "qa152-manual", IsActive = true };
        var deviation = new AccessDeviation
        {
            DeviationNumber = "MANUAL-ZERO", TechnicalPermissionId = permission.Id,
            DeviationType = "MissingRequiredAccess", RecommendedAction = "Grant"
        };
        db.Add(verifier);
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador de prueba", IsActive = true };
        db.Add(role);
        db.AddRange(deviation, new AccessGovernancePolicy
        {
            Code = "MANUAL-ZERO", Name = "Acceso manual sin aprobación", Status = "Active",
            TechnicalPermissionId = permission.Id, AppliesToGrant = true, AppliesToRevoke = false,
            RequiredApprovalCount = 0, RequiresEvidence = true
        });
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = verifier.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessImpactService(db, null!, null!, null!), new ManualReadinessActor(verifier));
        var created = await service.CreateAsync(new(deviation.PublicId, null, null, "Grant", "Grant",
            IsAutomatic: false, Justification: "Corrección manual de prueba"));
        var taskId = created.PublicId;
        db.ChangeTracker.Clear();
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.PublicId == taskId);
        Assert.Equal(AccessRemediationStatuses.Approved, task.Status);
        Assert.Equal(0, task.RequiredApprovalCount);
        Assert.Equal(0, task.ApprovalCount);
        Assert.False(task.IsAutomatic);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.AccessRemediationApprovals.ToArrayAsync());
        if (storedCreated)
        {
            // Reproduce la solicitud retenida antes de esta corrección, sin aprobarla artificialmente.
            task.Status = AccessRemediationStatuses.Created;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
        var row = await service.GetOperationalAsync(taskId);
        Assert.True(row!.ActionCapabilities!.CanCompleteManual.Allowed);
        Assert.False(row.ActionCapabilities.CanApprove.Allowed);
        Assert.False(row.ActionCapabilities.CanQueue.Allowed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CompleteManualAsync(taskId,
            new("Ejecución manual informada", "Se conserva la exigencia de evidencia", "")));
        var completed = await service.CompleteManualAsync(taskId,
            new("Ejecución manual informada", "Prueba aislada sin cambios en plataformas", "evidencia-ficticia"));
        Assert.Equal(AccessRemediationStatuses.VerificationPending, completed!.Status);
        Assert.NotNull(completed.ExecutedAt);
        Assert.Null(completed.VerifiedAt);
        var verified = await service.VerifyAsync(taskId, new(false, "La comprobación manual no confirma el resultado."));
        Assert.Equal(AccessRemediationStatuses.Failed, verified!.Status);
        db.ChangeTracker.Clear();
        var persisted = await db.AccessRemediationTasks.SingleAsync(x => x.PublicId == taskId);
        Assert.Equal(AccessRemediationStatuses.Failed, persisted.Status);
        Assert.NotNull(persisted.VerifiedAt);
        Assert.Equal(verifier.Id, persisted.VerifierSysUserId);
        Assert.Equal(0, persisted.ApprovalCount);
        Assert.Empty(await db.AccessRemediationApprovals.ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Created", 1, 0, false)]
    [InlineData("Created", 1, 1, false)]
    [InlineData("PendingApproval", 1, 1, false)]
    [InlineData("PendingExecution", 1, 0, false)]
    [InlineData("Created", 0, 0, true)]
    public async Task ManualCompletionCannotBypassPendingApprovalOrAutomaticExecution(
        string status, int required, int obtained, bool automatic)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var levels = required > 0 ? (await PackageApprovalLevelsAsync(db)).Take(required).ToList() : [];
        var policy = new AccessGovernancePolicy { Code = "MANUAL-BLOCKED", Name = "Política de prueba", Status = "Active",
            RequiredApprovalCount = required, ApprovalLevels = levels };
        db.Add(policy);
        await db.SaveChangesAsync();
        var task = new AccessRemediationTask
        {
            TaskNumber = "MANUAL-BLOCKED", Status = status, RequiredApprovalCount = required,
            ApprovalCount = obtained, IsAutomatic = automatic, GovernancePolicyIds = policy.PublicId.ToString(),
            ApprovalLevelsForNewWorkflow = levels, Justification = "Solicitud humana para probar el bloqueo de ejecución"
        };
        db.Add(task);
        await db.SaveChangesAsync();
        var service = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db),
            new AccessImpactService(db, null!, null!, null!), PartialUpdateSqlFixture.CurrentUser());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CompleteManualAsync(task.PublicId,
            new("Resultado que no debe aplicarse", "Intento sin autorización de ejecución", "evidencia-ficticia")));
        db.ChangeTracker.Clear();
        var persisted = await db.AccessRemediationTasks.SingleAsync();
        Assert.Equal(status, persisted.Status);
        Assert.Null(persisted.ExecutedAt);
        Assert.Null(persisted.VerifiedAt);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    private sealed class ManualReadinessActor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL aislada de ejecución manual";
        public string CorrelationId => "qa152-manual";
        public string RequestPath => "/api/accessremediationtasks";
        public string HttpMethod => "POST";
    }
}
