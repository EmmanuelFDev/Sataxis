using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class EffectiveAccessInactiveDirectSourceTests
{
    [Fact]
    public async Task InactiveCatalogSuspendsDirectJustificationsButPreservesObservedAccessAndSources()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"inactive-direct-access-{Guid.NewGuid():N}")
            .Options;
        var now = DateTimeOffset.UtcNow;
        long personId;
        long roleId;
        long permissionId;

        await using (var setup = new SataxisDbContext(options))
        {
            var person = new Person
            {
                EmployeeNumber = "DIRECT-INACTIVE",
                FirstName = "Persona",
                LastName = "Acceso directo",
                EmploymentStatus = "Active"
            };
            var platform = new TechnicalPlatform { Code = "DIRECT-PLATFORM", Name = "Plataforma" };
            setup.AddRange(person, platform);
            await setup.SaveChangesAsync();

            var connection = new TechnicalConnection
            {
                Code = "DIRECT-CONNECTION", Name = "Conexión", TechnicalPlatformId = platform.Id
            };
            var resource = new TechnicalAccessResource
            {
                Code = "DIRECT-RESOURCE", TechnicalConnectionId = connection.Id
            };
            var account = new Account
            {
                PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "direct-inactive"
            };
            setup.AddRange(connection, resource, account);
            await setup.SaveChangesAsync();

            var connector = new Connector
            {
                Code = "DIRECT-CONNECTOR", Name = "Conector", TechnicalConnectionId = connection.Id
            };
            setup.Connectors.Add(connector);
            await setup.SaveChangesAsync();

            var role = new TechnicalRole
            {
                Code = "DIRECT-ROLE", Name = "Rol directo", Status = "Active", ConnectorId = connector.Id
            };
            var permission = new TechnicalPermission
            {
                Code = "DIRECT-PERMISSION", Name = "Permiso directo", Status = "Active",
                ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id
            };
            setup.AddRange(role, permission);
            await setup.SaveChangesAsync();

            var roleAssignment = new AccountTechnicalRoleAssignment
            {
                AccountId = account.Id, TechnicalRoleId = role.Id,
                ObservedState = TechnicalAccessAssignmentStates.Present
            };
            var permissionAssignment = new AccountTechnicalPermissionAssignment
            {
                AccountId = account.Id, TechnicalPermissionId = permission.Id,
                ObservedState = TechnicalAccessAssignmentStates.Present
            };
            setup.AddRange(roleAssignment, permissionAssignment);
            await setup.SaveChangesAsync();

            setup.AddRange(
                new AccountTechnicalRoleAssignmentSource
                {
                    AccountTechnicalRoleAssignmentId = roleAssignment.Id,
                    SourceName = "Asignación directa", ValidFrom = now.AddDays(-1)
                },
                new AccountTechnicalPermissionAssignmentSource
                {
                    AccountTechnicalPermissionAssignmentId = permissionAssignment.Id,
                    SourceName = "Asignación directa", ValidFrom = now.AddDays(-1)
                });
            await setup.SaveChangesAsync();
            personId = person.Id;
            roleId = role.Id;
            permissionId = permission.Id;
        }

        await using (var activeDb = new SataxisDbContext(options))
        {
            var active = (await new EffectiveAccessCalculationService(activeDb).CalculateAsync(personId, now))!;
            Assert.True(Assert.Single(active.Roles, x => x.AccessId == roleId).Expected);
            Assert.True(Assert.Single(active.Permissions, x => x.AccessId == permissionId).Expected);

            var role = await activeDb.TechnicalRoles.SingleAsync(x => x.Id == roleId);
            var permission = await activeDb.TechnicalPermissions.SingleAsync(x => x.Id == permissionId);
            role.Status = "Inactive";
            permission.Status = "Inactive";
            await activeDb.SaveChangesAsync();
        }

        await using (var inactiveDb = new SataxisDbContext(options))
        {
            var inactive = (await new EffectiveAccessCalculationService(inactiveDb).CalculateAsync(personId, now))!;
            var inactiveRole = Assert.Single(inactive.Roles, x => x.AccessId == roleId);
            var inactivePermission = Assert.Single(inactive.Permissions, x => x.AccessId == permissionId);
            Assert.False(inactiveRole.Expected);
            Assert.True(inactiveRole.Observed);
            Assert.Equal("Inactive", inactiveRole.ConfiguredStatus);
            Assert.False(inactivePermission.Expected);
            Assert.True(inactivePermission.Observed);
            Assert.Equal("Inactive", inactivePermission.ConfiguredStatus);
            Assert.Single(await inactiveDb.AccountTechnicalRoleAssignmentSources.ToArrayAsync());
            Assert.Single(await inactiveDb.AccountTechnicalPermissionAssignmentSources.ToArrayAsync());

            var role = await inactiveDb.TechnicalRoles.SingleAsync(x => x.Id == roleId);
            var permission = await inactiveDb.TechnicalPermissions.SingleAsync(x => x.Id == permissionId);
            role.Status = "Active";
            permission.Status = "Active";
            await inactiveDb.SaveChangesAsync();
        }

        await using var reactivatedDb = new SataxisDbContext(options);
        var reactivated = (await new EffectiveAccessCalculationService(reactivatedDb).CalculateAsync(personId, now))!;
        Assert.True(Assert.Single(reactivated.Roles, x => x.AccessId == roleId).Expected);
        Assert.True(Assert.Single(reactivated.Permissions, x => x.AccessId == permissionId).Expected);
    }
}
