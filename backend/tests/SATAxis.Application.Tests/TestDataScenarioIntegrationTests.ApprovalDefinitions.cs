using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    private static async Task<List<ApprovalLevelDefinition>> ScenarioGroupLevelsAsync(SataxisDbContext db, int count)
    {
        if (count == 0) return [];
        var group = await db.SysGroups.SingleOrDefaultAsync(value => value.Code == "SCENARIO-APPROVERS");
        if (group is null)
        {
            group = new SysGroup { Code = "SCENARIO-APPROVERS", Name = "Aprobadores del escenario", IsActive = true };
            db.SysGroups.Add(group); await db.SaveChangesAsync();
        }
        var codes = SysRoleCodes.AdminRoles.Split(',');
        var users = await (from link in db.SysUserRoles join role in db.SysRoles on link.SysRoleId equals role.Id
            where codes.Contains(role.Code) select link.SysUserId).Distinct().ToArrayAsync();
        var added = false;
        foreach (var id in users)
            if (!await db.SysUserGroups.AnyAsync(link => link.SysGroupId == group.Id && link.SysUserId == id))
            { db.SysUserGroups.Add(new() { SysGroupId = group.Id, SysUserId = id }); added = true; }
        if (added) await db.SaveChangesAsync();
        return Enumerable.Range(0, count).Select(_ => new ApprovalLevelDefinition { GroupId = group.PublicId }).ToList();
    }
    // Estos escenarios prueban el despacho; ahora también declaran quién decide cada nivel.
    private static async Task ConfigureTaskApproversAsync(SataxisDbContext db, AccessRemediationTask task, params SysUser[] approvers)
    {
        foreach (var user in approvers) if (db.Entry(user).State == EntityState.Detached) db.SysUsers.Add(user);
        await db.SaveChangesAsync();
        var roleId = await db.SysRoles.Where(role => role.Code == SysRoleCodes.SuperAdministrator).Select(role => role.Id).SingleAsync();
        foreach (var user in approvers)
            if (!await db.SysUserRoles.AnyAsync(link => link.SysUserId == user.Id && link.SysRoleId == roleId))
                db.SysUserRoles.Add(new() { SysUserId = user.Id, SysRoleId = roleId });
        if (task.TechnicalRoleId.HasValue) await EnsureApprovalResourceAsync(db, nameof(TechnicalRole), task.TechnicalRoleId.Value);
        if (task.TechnicalPermissionId.HasValue) await EnsureApprovalResourceAsync(db, nameof(TechnicalPermission), task.TechnicalPermissionId.Value);
        var policy = new AccessGovernancePolicy { Code = "APPROVAL-" + task.TaskNumber, Name = "Aprobación del escenario",
            Status = "Active", RequiresEvidence = task.RequiresEvidence,
            RequiredApprovalCount = approvers.Length, ApprovalLevels = approvers.Select(user => new ApprovalLevelDefinition { UserId = user.PublicId }).ToList() };
        db.AccessGovernancePolicies.Add(policy); await db.SaveChangesAsync();
        task.GovernancePolicyIds = policy.PublicId.ToString("D");
        task.RequiredApprovalCount = approvers.Length;
        task.RequiresJustification = approvers.Length > 0;
        task.ApprovalLevelsForNewWorkflow = policy.ApprovalLevels.ToList();
    }

    private static async Task EnsureApprovalResourceAsync(SataxisDbContext db, string entityType, long id)
    {
        var type = db.Model.GetEntityTypes().Select(entity => entity.ClrType).Single(type => type.Name == entityType);
        if (await db.FindAsync(type, id) is not null) return;
        var resource = (PublicEntity)Activator.CreateInstance(type)!;
        resource.Id = id;
        db.Add(resource); await db.SaveChangesAsync();
    }
}
