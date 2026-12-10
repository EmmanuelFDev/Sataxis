using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class FormalModelPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PositionDescriptionRetainsInactiveLaborRoleAndRejectsNewInactiveRole()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.SystemParameters.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        var position = new Position { Code = "POS", Name = "Posición" };
        var retained = new LaborRole { Code = "RET", Name = "Existente", Status = "Inactive" };
        var other = new LaborRole { Code = "NEW", Name = "No asignado", Status = "Inactive" };
        db.AddRange(position, retained, other);
        await db.SaveChangesAsync();
        db.Add(new PositionLaborRole { PositionId = position.Id, LaborRoleId = retained.Id });
        await db.SaveChangesAsync();

        var model = PositionService(db);
        var before = (await model.GetAsync(position.PublicId))!;
        Assert.Equal(retained.PublicId, Assert.Single(before.LaborRoles).Id);
        var request = PutPositionLaborRoleModelRequest.From(before).ToSaveRequest() with
        { Description = "Descripción corregida", Reason = "Corregir ficha" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.SaveAsync(position.PublicId,
            request with { LaborRoleIds = [retained.PublicId, other.PublicId] }));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());

        await model.SaveAsync(position.PublicId, request);
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await model.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        await using var verify = fixture.CreateContext();
        Assert.Equal("Descripción corregida", (await verify.Positions.SingleAsync()).Description);
        Assert.Equal(retained.Id, (await verify.PositionLaborRoles.SingleAsync()).LaborRoleId);
    }
}
