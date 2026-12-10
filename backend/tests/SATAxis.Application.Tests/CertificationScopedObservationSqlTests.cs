using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationScopedObservationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ScopedCaptureRetiresOnlyTargetAccountObservation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long julianId;
        long mariaId;
        await using (var db = fixture.CreateContext())
        {
            var platform = new TechnicalPlatform { Code = "SCOPE-AD", Name = "AD de prueba" };
            var application = new BusinessApplication { Code = "SCOPE-APP", Name = "Aplicación de prueba" };
            db.AddRange(platform, application);
            await db.SaveChangesAsync();

            var connection = new TechnicalConnection
            {
                Code = "SCOPE-CONN", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id
            };
            var resource = new TechnicalAccessResource
            {
                Code = "SCOPE-RESOURCE", TechnicalConnectionId = connection.Id,
                BusinessApplicationId = application.Id, ExternalReference = "SCOPE-RESOURCE"
            };
            db.TechnicalConnections.Add(connection);
            await db.SaveChangesAsync();
            resource.TechnicalConnectionId = connection.Id;
            db.TechnicalAccessResources.Add(resource);
            await db.SaveChangesAsync();

            var connector = new Connector
            {
                Code = "SCOPE-CAPTURE", Name = "Captura de prueba", TechnicalConnectionId = connection.Id
            };
            db.Connectors.Add(connector);
            await db.SaveChangesAsync();

            var role = new TechnicalRole
            {
                Code = "SCOPE-ROLE", Name = "Rol de prueba", BusinessApplicationId = application.Id,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                ConnectorId = connector.Id
            };
            var permission = new TechnicalPermission
            {
                Code = "SCOPE-PERM", Name = "Permiso de prueba", BusinessApplicationId = application.Id,
                ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id
            };
            var julian = new Account { TechnicalPlatformId = platform.Id, Username = "julian" };
            var maria = new Account { TechnicalPlatformId = platform.Id, Username = "maria" };
            db.AddRange(role, permission, julian, maria);
            await db.SaveChangesAsync();
            julianId = julian.Id;
            mariaId = maria.Id;

            foreach (var account in new[] { julian, maria })
            {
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
                db.AddRange(roleAssignment, permissionAssignment);
                await db.SaveChangesAsync();
                db.AccountTechnicalRoleAssignmentSources.Add(new AccountTechnicalRoleAssignmentSource
                {
                    AccountTechnicalRoleAssignmentId = roleAssignment.Id,
                    SourceCategory = TechnicalAccessAssignmentSourceCategories.Observation,
                    SourceType = TechnicalAccessAssignmentSourceTypes.Connector,
                    SourceReference = "Connector:SCOPE-CAPTURE"
                });
                db.AccountTechnicalPermissionAssignmentSources.Add(new AccountTechnicalPermissionAssignmentSource
                {
                    AccountTechnicalPermissionAssignmentId = permissionAssignment.Id,
                    SourceCategory = TechnicalAccessAssignmentSourceCategories.Observation,
                    SourceType = TechnicalAccessAssignmentSourceTypes.Connector,
                    SourceReference = "Connector:SCOPE-CAPTURE"
                });
                await db.SaveChangesAsync();
            }

            await new TechnicalAccessAssignmentStateService(db).RetireMissingConnectorObservationsAsync(
                platform.Id, "Connector:SCOPE-CAPTURE", new HashSet<string>(),
                scopedAccountIds: [julianId]);
            await db.SaveChangesAsync();
        }

        await using var verify = fixture.CreateContext();
        var roles = await verify.AccountTechnicalRoleAssignments.AsNoTracking()
            .Where(x => x.AccountId == julianId || x.AccountId == mariaId).ToDictionaryAsync(x => x.AccountId);
        var permissions = await verify.AccountTechnicalPermissionAssignments.AsNoTracking()
            .Where(x => x.AccountId == julianId || x.AccountId == mariaId).ToDictionaryAsync(x => x.AccountId);
        Assert.Equal(TechnicalAccessAssignmentStates.Absent, roles[julianId].ObservedState);
        Assert.Equal(TechnicalAccessAssignmentStates.Absent, permissions[julianId].ObservedState);
        Assert.Equal(TechnicalAccessAssignmentStates.Present, roles[mariaId].ObservedState);
        Assert.Equal(TechnicalAccessAssignmentStates.Present, permissions[mariaId].ObservedState);
        var roleSources = await verify.AccountTechnicalRoleAssignmentSources.AsNoTracking()
            .Where(x => roles.Values.Select(role => role.Id).Contains(x.AccountTechnicalRoleAssignmentId))
            .ToDictionaryAsync(x => x.AccountTechnicalRoleAssignmentId);
        var permissionSources = await verify.AccountTechnicalPermissionAssignmentSources.AsNoTracking()
            .Where(x => permissions.Values.Select(permission => permission.Id).Contains(x.AccountTechnicalPermissionAssignmentId))
            .ToDictionaryAsync(x => x.AccountTechnicalPermissionAssignmentId);
        Assert.NotNull(roleSources[roles[julianId].Id].ClosedAt);
        Assert.NotNull(permissionSources[permissions[julianId].Id].ClosedAt);
        Assert.Null(roleSources[roles[mariaId].Id].ClosedAt);
        Assert.Null(permissionSources[permissions[mariaId].Id].ClosedAt);
    }
}
