using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.LaborRoles;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class FormalModelPartialUpdateSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task PendingLaborRoleProtectsBothImmediateAndGovernedAssignmentEntries(bool immediate)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var role = new LaborRole { Code = "ADMISION", Name = "Rol original", Status = "Active" };
        var person = new Person { EmployeeNumber = "ADMISION", FirstName = "Persona", LastName = "Independiente" };
        db.AddRange(role, person, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        if (immediate) await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(PersonAdditionalLaborRoleAssignment));
        var service = LaborService(db); var original = (await service.GetAsync(role.PublicId))!;
        await service.SaveAsync(role.PublicId, PutLaborRoleModelRequest.From(original).ToSaveRequest() with { Name = "Rol propuesto" });
        var task = await db.ExecutionQueueItems.SingleAsync(); var notices = await db.NotificationOccurrences.CountAsync();
        var tasks = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser());
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!, modelTasks: tasks);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => impact.AssignLaborRoleAsync(person.PublicId, role.PublicId,
            new(Reason: "Asignar un Rol con una propuesta anterior.")));
        Assert.Equal(task.PublicId, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).PublicId);
        Assert.Empty(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync());
    }
}
