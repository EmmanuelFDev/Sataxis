using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task InactiveRoleRejectsCompositionBeforePreviewOrProposal(bool existing, bool childRole)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var root = await db.TechnicalRoles.SingleAsync();
        var permission = await db.TechnicalPermissions.SingleAsync();
        root.MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement;
        root.DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleAndContents;
        root.BusinessApplicationId = permission.BusinessApplicationId;
        root.ConnectorId = permission.ConnectorId;
        root.TechnicalAccessResourceId = permission.TechnicalAccessResourceId;
        root.Action = "AdGroupMembership";
        var child = new TechnicalRole { Code = "CHILD", Name = "Rol hijo" };
        db.Add(child);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = Service(db);
        var before = (await service.GetTechnicalRoleAsync(seed.Role))!;
        var request = PutTechnicalRoleRequest.From(before).ToSaveRequest() with
        {
            Code = existing ? before.Code : "NEW-INACTIVE",
            Status = "Inactive", RowVersion = existing ? before.RowVersion : null,
            TechnicalPermissionIds = childRole ? [] : [seed.Permission],
            RoleRelations = childRole ? [new(child.PublicId)] : []
        };
        Guid? id = existing ? seed.Role : null;
        var expected = childRole ? "agregar Roles Técnicos incluidos" : "agregar Permisos Técnicos";
        var preview = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.PreviewTechnicalRoleAsync(id, "Grant", request));
        Assert.Contains(expected, preview.Message, StringComparison.Ordinal);
        var save = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveTechnicalRoleAsync(id, request));
        Assert.Contains(expected, save.Message, StringComparison.Ordinal);
        await using var check = fixture.CreateContext();
        Assert.Equal(2, await check.TechnicalRoles.CountAsync());
        Assert.Equal(1, await check.TechnicalAccessResources.CountAsync());
        Assert.Empty(await check.TechnicalRolePermissions.ToArrayAsync());
        Assert.Empty(await check.TechnicalRoleCompositions.ToArrayAsync());
        Assert.Empty(await check.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(before.RowVersion, (await Service(check).GetTechnicalRoleAsync(seed.Role))!.RowVersion);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InactiveRoleCanKeepOrRemoveItsExistingComposition(bool keep)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var root = await db.TechnicalRoles.SingleAsync();
        var permission = await db.TechnicalPermissions.SingleAsync();
        var child = new TechnicalRole { Code = "CHILD", Name = "Rol hijo" };
        db.Add(child);
        await db.SaveChangesAsync();
        db.AddRange(new TechnicalRolePermission { TechnicalRoleId = root.Id, TechnicalPermissionId = permission.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = root.Id, ContributingTechnicalRoleId = child.Id });
        root.Status = "Inactive";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = Service(db);
        var before = (await service.GetTechnicalRoleAsync(seed.Role))!;
        var request = PutTechnicalRoleRequest.From(before).ToSaveRequest() with
        {
            Description = "Edición sin altas de composición",
            TechnicalPermissionIds = keep ? [seed.Permission] : [],
            RoleRelations = keep ? [new(child.PublicId)] : []
        };
        await service.PreviewTechnicalRoleAsync(seed.Role, "Revoke", request);
        var proposed = await service.SaveTechnicalRoleAsync(seed.Role, request);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == proposed.ModelChangeTaskId);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        await using var check = fixture.CreateContext();
        Assert.Equal("Inactive", (await check.TechnicalRoles.SingleAsync(x => x.PublicId == seed.Role)).Status);
        Assert.Equal(keep ? 1 : 0, await check.TechnicalRolePermissions.CountAsync());
        Assert.Equal(keep ? 1 : 0, await check.TechnicalRoleCompositions.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ActiveRoleStillAddsPermissionsAndIncludedRolesTogether()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var child = new TechnicalRole { Code = "CHILD", Name = "Rol hijo" };
        db.Add(child);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = Service(db);
        var before = (await service.GetTechnicalRoleAsync(seed.Role))!;
        var request = PutTechnicalRoleRequest.From(before).ToSaveRequest() with
        {
            Status = "Active", TechnicalPermissionIds = [seed.Permission], RoleRelations = [new(child.PublicId)]
        };
        await service.PreviewTechnicalRoleAsync(seed.Role, "Grant", request);
        var proposed = await service.SaveTechnicalRoleAsync(seed.Role, request);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == proposed.ModelChangeTaskId);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        await using var check = fixture.CreateContext();
        Assert.Equal(1, await check.TechnicalRolePermissions.CountAsync());
        Assert.Equal(1, await check.TechnicalRoleCompositions.CountAsync());
    }
}
