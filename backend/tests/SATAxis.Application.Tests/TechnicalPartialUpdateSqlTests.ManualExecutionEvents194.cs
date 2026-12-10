using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualExecutionEvent194RecordsOnlyTheReportedFactAndDoesNotInventVerification()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var permission = await setup.TechnicalPermissions.SingleAsync();
        var user = new SysUser { Username = "ejecutor194", Email = "ejecutor194@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador de prueba", IsActive = true };
        var deviation = new AccessDeviation { DeviationNumber = "MANUAL194", TechnicalPermissionId = permission.Id,
            DeviationType = "MissingRequiredAccess", RecommendedAction = "Grant" };
        setup.AddRange(user, role, deviation, new AccessGovernancePolicy { Code = "MANUAL194", Name = "Acceso manual",
            Status = "Active", TechnicalPermissionId = permission.Id, AppliesToGrant = true, RequiredApprovalCount = 0, RequiresEvidence = true });
        await setup.SaveChangesAsync(); setup.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await setup.SaveChangesAsync();
        var actor = new ManualReadinessActor(user);
        await using var db = new SataxisDbContext(fixture.Options, actor);
        var service = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), new AccessImpactService(db, null!, null!, null!), actor);
        var task = await service.CreateAsync(new(deviation.PublicId, null, null, "Grant", "Grant", IsAutomatic: false, Justification: "Corrección manual"));
        Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());
        var done = await service.CompleteManualAsync(task.PublicId, new("Ejecución informada", "Comentario del ejecutor", "Referencia de evidencia"));
        Assert.Equal(AccessRemediationStatuses.VerificationPending, done!.Status); Assert.Null(done.VerifiedAt); Assert.NotNull(done.ExecutedAt);
        var fact = Assert.Single(await db.NotificationOccurrences.ToArrayAsync());
        Assert.Equal("AccessExecutionResult", fact.Kind); Assert.Equal("Information", fact.Severity);
        Assert.Equal(task.PublicId, fact.ResourceId);
        Assert.Equal(user.Id, Assert.Single(await db.UserNotifications.ToArrayAsync()).RecipientSysUserId);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CompleteManualAsync(task.PublicId, new("Otra vez", "Sin reejecutar", "Misma evidencia")));
        Assert.Single(await db.NotificationOccurrences.ToArrayAsync()); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }
}
