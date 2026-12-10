using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class BusinessApplicationExpectedAccessGateTests
{
    [Fact]
    public async Task InactiveApplicationSuspendsExpectedAccessWithoutDeletingItsSource()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"application-access-gate-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SataxisDbContext(options);
        var person = new Person
        {
            EmployeeNumber = "APP-GATE-PERSON",
            FirstName = "Persona",
            LastName = "Aplicación",
            EmploymentStatus = "Active"
        };
        var application = new BusinessApplication
        {
            Code = "APP-GATE",
            Name = "Aplicación con compuerta",
            Status = "Active"
        };
        var laborRole = new LaborRole
        {
            Code = "APP-GATE-LABOR",
            Name = "Rol Laboral de aplicación",
            Status = "Active"
        };
        db.AddRange(person, application, laborRole);
        await db.SaveChangesAsync();
        var technicalRole = new TechnicalRole
        {
            Code = "APP-GATE-TECHNICAL",
            Name = "Rol Técnico de aplicación",
            Status = "Active",
            BusinessApplicationId = application.Id
        };
        db.TechnicalRoles.Add(technicalRole);
        await db.SaveChangesAsync();
        var assignment = new PersonAdditionalLaborRoleAssignment
        {
            PersonId = person.Id,
            LaborRoleId = laborRole.Id,
            Status = "Active"
        };
        var requirement = new LaborRoleTechnicalRoleRequirement
        {
            LaborRoleId = laborRole.Id,
            TechnicalRoleId = technicalRole.Id
        };
        db.AddRange(assignment, requirement);
        await db.SaveChangesAsync();
        var service = new EffectiveAccessCalculationService(db);

        var active = await service.CalculateAsync(person.Id, DateTimeOffset.UtcNow);
        Assert.Contains(active!.Roles, role => role.AccessId == technicalRole.Id && role.Expected);

        application.Status = "Inactive";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var inactive = await service.CalculateAsync(person.Id, DateTimeOffset.UtcNow);
        Assert.DoesNotContain(inactive!.Roles, role => role.AccessId == technicalRole.Id && role.Expected);
        Assert.False(await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters()
            .Where(value => value.Id == assignment.Id).Select(value => value.IsDeleted).SingleAsync());
        Assert.False(await db.LaborRoleTechnicalRoleRequirements.IgnoreQueryFilters()
            .Where(value => value.Id == requirement.Id).Select(value => value.IsDeleted).SingleAsync());

        application = await db.BusinessApplications.SingleAsync(value => value.Id == application.Id);
        application.Status = "Active";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var reactivated = await service.CalculateAsync(person.Id, DateTimeOffset.UtcNow);
        Assert.Contains(reactivated!.Roles, role => role.AccessId == technicalRole.Id && role.Expected);
    }
}
