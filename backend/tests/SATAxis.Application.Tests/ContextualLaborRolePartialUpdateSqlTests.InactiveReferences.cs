using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class ContextualLaborRolePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ContextualRoleCanRemainOrBeRemovedAfterDeactivationButCannotBeAdded()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var role = await db.LaborRoles.SingleAsync(x => x.PublicId == seed.RoleId);
        role.Status = "Inactive";
        var other = new LaborRole { Code = "OTHER", Name = "Otro inactivo", Status = "Inactive" };
        db.Add(other);
        await db.SaveChangesAsync();

        var model = Service(db);
        var visible = (OrganizationUnitPositionLaborRoleModel)(await model.GetLaborRolesAsync(seed.PublicId)).Value!;
        Assert.Equal(seed.RoleId, Assert.Single(visible.LaborRoles).LaborRoleId);
        Assert.Equal(UseCaseHttpStatus.Ok, (await model.SyncLaborRolesAsync(seed.PublicId,
            new([seed.RoleId]) { RowVersion = seed.Version })).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(UseCaseHttpStatus.BadRequest, (await model.SyncLaborRolesAsync(seed.PublicId,
            new([seed.RoleId, other.PublicId]) { RowVersion = seed.Version })).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());

        var result = await model.SyncLaborRolesAsync(seed.PublicId, new([]) { RowVersion = seed.Version });
        Assert.True((int)result.Status < 400);
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok,
            (await model.ApplyLaborRoleChangeByInternalIdAsync(seed.Id, snapshot.AfterJson, task.Id)).Status);
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.OrganizationUnitPositionLaborRoles.ToArrayAsync());
    }
}
