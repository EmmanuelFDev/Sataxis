using Microsoft.EntityFrameworkCore;
using SATAxis.Application.LaborRoles;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class LaborRoleModelApplicationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LaborDescriptionRetainsInactiveTechnicalRoleButCannotAddAnother()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db);
        db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = seed.Labor.Id, TechnicalRoleId = seed.Technical.Id });
        seed.Technical.Status = "Inactive";
        var other = new TechnicalRole { Code = "OTRO", Name = "Otro contenedor", Status = "Inactive" };
        db.Add(other);
        await db.SaveChangesAsync();

        var model = Models(db);
        var current = (await model.GetAsync(seed.Labor.PublicId))!;
        Assert.Equal(seed.Technical.PublicId, Assert.Single(current.TechnicalRoles).Id);
        var request = PutLaborRoleModelRequest.From(current).ToSaveRequest() with { Description = "Descripción nueva" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.SaveAsync(seed.Labor.PublicId,
            request with { TechnicalRoleIds = [seed.Technical.PublicId, other.PublicId] }));
        await model.SaveAsync(seed.Labor.PublicId, request);
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await ApplyAsync(db, task);

        await using var verify = fixture.CreateContext();
        Assert.Equal("Descripción nueva", (await verify.LaborRoles.SingleAsync()).Description);
        Assert.Equal(seed.Technical.Id, (await verify.LaborRoleTechnicalRoleRequirements.SingleAsync()).TechnicalRoleId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LaborDescriptionRetainsInactiveTechnicalPermissionButCannotAddAnother()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db);
        var retained = seed.Permissions[0];
        db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = seed.Labor.Id, TechnicalPermissionId = retained.Id });
        retained.Status = "Inactive";
        var other = new TechnicalPermission
        {
            Code = "OTRO", Name = "Otro permiso", Status = "Inactive",
            BusinessApplicationId = retained.BusinessApplicationId, ConnectorId = retained.ConnectorId,
            TechnicalAccessResourceId = retained.TechnicalAccessResourceId, Action = retained.Action
        };
        db.Add(other);
        await db.SaveChangesAsync();

        var model = Models(db);
        var current = (await model.GetAsync(seed.Labor.PublicId))!;
        Assert.Equal(retained.PublicId, Assert.Single(current.TechnicalPermissions).Id);
        var request = PutLaborRoleModelRequest.From(current).ToSaveRequest() with { Description = "Descripción nueva" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.SaveAsync(seed.Labor.PublicId,
            request with { TechnicalPermissionIds = [retained.PublicId, other.PublicId] }));
        await model.SaveAsync(seed.Labor.PublicId, request);
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await ApplyAsync(db, task);

        await using var verify = fixture.CreateContext();
        Assert.Equal("Descripción nueva", (await verify.LaborRoles.SingleAsync()).Description);
        Assert.Equal(retained.Id, (await verify.LaborRoleTechnicalPermissionRequirements.SingleAsync()).TechnicalPermissionId);
    }
}
