using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class EffectiveAccessMirroredJustificationTests
{
    [Fact]
    public async Task FormalJustificationStoredOnAccountDoesNotBecomeAnotherExpectedOrigin()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"mirrored-justification-{Guid.NewGuid():N}")
            .Options;
        var now = DateTimeOffset.UtcNow;
        long personId;
        long roleId;
        long permissionId;
        long positionRoleId;
        long manualSourceId;

        await using (var setup = new SataxisDbContext(options))
        {
            var person = new Person
            {
                EmployeeNumber = "MIRRORED-SOURCE",
                FirstName = "Persona",
                LastName = "Cajero",
                EmploymentStatus = "Active"
            };
            var unit = new OrganizationUnit { Code = "MIRRORED-UNIT", Name = "Sucursal" };
            var position = new Position { Code = "MIRRORED-POSITION", Name = "Cajero" };
            var laborRole = new LaborRole { Code = "MIRRORED-LABOR", Name = "Cajero" };
            var application = new BusinessApplication { Code = "MIRRORED-APP", Name = "Aplicación" };
            var platform = new TechnicalPlatform { Code = "MIRRORED-PLATFORM", Name = "Windows AD" };
            setup.AddRange(person, unit, position, laborRole, application, platform);
            await setup.SaveChangesAsync();

            var unitPosition = new OrganizationUnitPosition
            {
                OrganizationUnitId = unit.Id,
                PositionId = position.Id
            };
            var connection = new TechnicalConnection
            {
                Code = "MIRRORED-CONNECTION", Name = "AD", TechnicalPlatformId = platform.Id
            };
            var resource = new TechnicalAccessResource
            {
                Code = "MIRRORED-RESOURCE", TechnicalConnectionId = connection.Id
            };
            var account = new Account
            {
                PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "mirrored-account"
            };
            setup.AddRange(unitPosition, connection, resource, account);
            await setup.SaveChangesAsync();

            var connector = new Connector
            {
                Code = "MIRRORED-CONNECTOR", Name = "AD", TechnicalConnectionId = connection.Id
            };
            setup.Connectors.Add(connector);
            await setup.SaveChangesAsync();

            var role = new TechnicalRole
            {
                Code = "MIRRORED-ROLE", Name = "Rol técnico", Status = "Active",
                ConnectorId = connector.Id, BusinessApplicationId = application.Id
            };
            var permission = new TechnicalPermission
            {
                Code = "MIRRORED-PERMISSION", Name = "Permiso técnico", Status = "Active",
                ConnectorId = connector.Id, BusinessApplicationId = application.Id,
                TechnicalAccessResourceId = resource.Id
            };
            setup.AddRange(role, permission);
            await setup.SaveChangesAsync();

            var formalAssignment = new PersonOrganizationalAssignment
            {
                PersonId = person.Id,
                OrganizationUnitPositionId = unitPosition.Id,
                ValidFrom = now.AddDays(-1)
            };
            var positionRole = new PositionLaborRole { PositionId = position.Id, LaborRoleId = laborRole.Id };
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
            setup.AddRange(formalAssignment, positionRole, roleAssignment, permissionAssignment,
                new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRole.Id, TechnicalRoleId = role.Id },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRole.Id, TechnicalPermissionId = permission.Id });
            await setup.SaveChangesAsync();

            var formalReason = "La posición Cajero deriva el rol laboral Cajero.";
            var mirroredRoleSource = new AccountTechnicalRoleAssignmentSource
            {
                AccountTechnicalRoleAssignmentId = roleAssignment.Id,
                SourceType = TechnicalAccessAssignmentSourceTypes.PersonOrganizationalAssignment,
                SourceReference = formalAssignment.Id.ToString(),
                SourceName = "Cajero / Cajero",
                Reason = $"{formalReason} Su composición incluye el rol técnico {role.Name}.",
                ValidFrom = now.AddDays(-1)
            };
            var mirroredPermissionSource = new AccountTechnicalPermissionAssignmentSource
            {
                AccountTechnicalPermissionAssignmentId = permissionAssignment.Id,
                SourceType = TechnicalAccessAssignmentSourceTypes.PersonOrganizationalAssignment,
                SourceReference = formalAssignment.Id.ToString(),
                SourceName = "Cajero / Cajero",
                Reason = $"{formalReason} Su composición incluye el permiso técnico {permission.Name}.",
                ValidFrom = now.AddDays(-1)
            };
            var manualSource = new AccountTechnicalPermissionAssignmentSource
            {
                AccountTechnicalPermissionAssignmentId = permissionAssignment.Id,
                SourceType = TechnicalAccessAssignmentSourceTypes.Manual,
                SourceReference = "approved-direct-access",
                SourceName = "Acceso directo aprobado",
                Reason = "Aprobación independiente del modelo formal.",
                ValidFrom = now.AddDays(-1)
            };
            setup.AddRange(mirroredRoleSource, mirroredPermissionSource, manualSource);
            await setup.SaveChangesAsync();

            personId = person.Id;
            roleId = role.Id;
            permissionId = permission.Id;
            positionRoleId = positionRole.Id;
            manualSourceId = manualSource.Id;
        }

        await using (var db = new SataxisDbContext(options))
        {
            var access = (await new EffectiveAccessCalculationService(db).CalculateAsync(personId, now))!;
            var role = Assert.Single(access.Roles, item => item.AccessId == roleId);
            var permission = Assert.Single(access.Permissions, item => item.AccessId == permissionId);
            Assert.True(role.Observed);
            Assert.True(permission.Observed);
            Assert.Equal("FormalPositionRole", Assert.Single(role.ExpectedOrigins).SourceType);
            Assert.Collection(permission.ExpectedOrigins,
                origin => Assert.Equal("FormalPositionRole", origin.SourceType),
                origin => Assert.Equal("TechnicalAssignmentSource", origin.SourceType));
            Assert.Equal("Acceso directo aprobado", permission.ExpectedOrigins[1].SourceName);

            var positionRole = await db.PositionLaborRoles.SingleAsync(item => item.Id == positionRoleId);
            positionRole.IsDeleted = true;
            await db.SaveChangesAsync();

            db.ChangeTracker.Clear();
            var onlyDirect = (await new EffectiveAccessCalculationService(db).CalculateAsync(personId, now))!;
            Assert.False(Assert.Single(onlyDirect.Roles, item => item.AccessId == roleId).Expected);
            var directPermission = Assert.Single(onlyDirect.Permissions, item => item.AccessId == permissionId);
            Assert.Equal("Acceso directo aprobado", Assert.Single(directPermission.ExpectedOrigins).SourceName);

            var manualSource = await db.AccountTechnicalPermissionAssignmentSources.SingleAsync(item => item.Id == manualSourceId);
            manualSource.Status = TechnicalAccessAssignmentSourceStatuses.Closed;
            manualSource.ClosedAt = now;
            await db.SaveChangesAsync();
        }

        await using var refreshedDb = new SataxisDbContext(options);
        var refreshed = (await new EffectiveAccessCalculationService(refreshedDb).CalculateAsync(personId, now))!;
        Assert.False(Assert.Single(refreshed.Roles, item => item.AccessId == roleId).Expected);
        Assert.False(Assert.Single(refreshed.Permissions, item => item.AccessId == permissionId).Expected);
        Assert.Equal(1, await refreshedDb.AccountTechnicalRoleAssignmentSources.CountAsync());
        Assert.Equal(2, await refreshedDb.AccountTechnicalPermissionAssignmentSources.CountAsync());
    }
}
