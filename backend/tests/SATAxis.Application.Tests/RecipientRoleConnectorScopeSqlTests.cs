using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class RecipientRoleConnectorScopeSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConnectorPlanKeepsOnlyItsRequestedRolesForRolesAndContainedPermissions()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "SQL", Name = "SQL" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CON", Name = "Conexión", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        db.Add(connection);
        await db.SaveChangesAsync();
        var first = new Connector { Code = "UNO", Name = "Primero", TechnicalConnectionId = connection.Id };
        var second = new Connector { Code = "DOS", Name = "Segundo", TechnicalConnectionId = connection.Id };
        db.AddRange(first, second);
        await db.SaveChangesAsync();
        var firstResource = Resource("UNO");
        var secondResource = Resource("DOS");
        var permissionResource = Resource("PERM");
        db.AddRange(firstResource, secondResource, permissionResource);
        await db.SaveChangesAsync();
        var firstRole = Role("ROL1", first.Id, firstResource.Id);
        var secondRole = Role("ROL2", second.Id, secondResource.Id);
        var unrelatedRole = Role("AJENO", first.Id, firstResource.Id);
        firstRole.DefaultTargetScope = "RoleAndContents";
        var permission = new TechnicalPermission { Code = "PERM", Name = "Permiso contenido", BusinessApplicationId = application.Id,
            ConnectorId = first.Id, TechnicalAccessResourceId = permissionResource.Id, Action = "SqlDatabaseRole" };
        db.AddRange(firstRole, secondRole, unrelatedRole, permission);
        await db.SaveChangesAsync();
        db.Add(new TechnicalRolePermission { TechnicalRoleId = firstRole.Id, TechnicalPermissionId = permission.Id });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var calculation = new EffectiveAccessCalculation(1, DateTimeOffset.UtcNow, true,
            [Access(firstRole), Access(secondRole)], []);
        var service = new ApplicationConnectorAccountRecipientAccessService(db, null!, null!, null!);
        var firstPlan = await Resolve(first.Id);
        Assert.True(await service.HasExpectedRecipientAccessAsync(calculation, application.Id, platform.Id, first.Id, 101));
        var firstRoleOnly = calculation with { Roles = [Access(firstRole)] };
        Assert.False(await service.HasExpectedRecipientAccessAsync(firstRoleOnly, application.Id, platform.Id, second.Id, 101));
        var firstTarget = Assert.Single(firstPlan.GetProperty("Roles").EnumerateObject());
        Assert.Equal(firstRole.Id.ToString(), firstTarget.Name);
        AssertRoots(firstTarget.Value, firstRole.Id);
        var permissionTarget = Assert.Single(firstPlan.GetProperty("Permissions").EnumerateObject());
        Assert.Equal(permission.Id.ToString(), permissionTarget.Name);
        AssertRoots(permissionTarget.Value, firstRole.Id);
        var secondPlan = await Resolve(second.Id);
        var secondTarget = Assert.Single(secondPlan.GetProperty("Roles").EnumerateObject());
        Assert.Equal(secondRole.Id.ToString(), secondTarget.Name);
        AssertRoots(secondTarget.Value, secondRole.Id);
        Assert.Empty(secondPlan.GetProperty("Permissions").EnumerateObject());

        var accountPermission = new EffectiveTechnicalAccess("Permission", permission.Id, permission.PublicId,
            permission.Code, permission.Name, platform.Id, platform.Name, application.Id, application.Name,
            true, false, "Missing", [new EffectiveAccessOrigin("AuthorizedException", 1, "Asignación directa",
                "Sólo para la Cuenta indicada", AccountId: 101)], []);
        var accountScoped = calculation with { Roles = [], Permissions = [accountPermission] };
        Assert.True(await service.HasExpectedRecipientAccessAsync(accountScoped, application.Id, platform.Id, first.Id, 101));
        Assert.False(await service.HasExpectedRecipientAccessAsync(accountScoped, application.Id, platform.Id, first.Id, 102));
        Assert.False(await service.HasExpectedRecipientAccessAsync(accountScoped, application.Id, platform.Id, second.Id, 101));

        var emptyLogicalRole = new TechnicalRole { Code = "VACIO", Name = "Contenedor sin destinos",
            MaterializationMode = "LogicalContainer",
            DefaultTargetScope = "ContentsOnly" };
        db.Add(emptyLogicalRole);
        await db.SaveChangesAsync();
        var emptyExpected = calculation with { Roles = [Access(emptyLogicalRole)], Permissions = [] };
        Assert.False(await service.HasExpectedRecipientAccessAsync(emptyExpected, application.Id, platform.Id, first.Id, 101));

        // Un cambio ajeno no invalida el fingerprint aprobado para este Conector.
        var changed = await db.TechnicalRoles.SingleAsync(x => x.Id == secondRole.Id);
        changed.DefaultTargetScope = "ContentsOnly";
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var afterOtherChange = await Resolve(first.Id);
        Assert.Equal(firstTarget.Value.GetProperty("RoleResolution").GetProperty("ResolutionFingerprint").GetString(),
            Assert.Single(afterOtherChange.GetProperty("Roles").EnumerateObject()).Value
                .GetProperty("RoleResolution").GetProperty("ResolutionFingerprint").GetString());

        TechnicalAccessResource Resource(string code) => new() { Code = code, BusinessApplicationId = application.Id,
            TechnicalConnectionId = connection.Id, ResourceType = TechnicalAccessResourceTypes.PlatformRole, ExternalReference = code, ExternalReferenceType = "SqlDatabaseRole" };
        TechnicalRole Role(string code, long connectorId, long resourceId) => new() { Code = code, Name = code,
            BusinessApplicationId = application.Id, ConnectorId = connectorId, TechnicalAccessResourceId = resourceId,
            MaterializationMode = "PlatformEntitlement", DefaultTargetScope = "RoleOnly", Action = "SqlDatabaseRole" };
        EffectiveTechnicalAccess Access(TechnicalRole role) => new("Role", role.Id, role.PublicId, role.Code, role.Name,
            platform.Id, platform.Name, application.Id, application.Name, true, false, "Missing",
            [new EffectiveAccessOrigin("FormalAdditionalLaborRole", 1, "Rol Laboral", "Prueba de dos Conectores")], []);
        async Task<JsonElement> Resolve(long connectorId)
        {
            var method = typeof(ApplicationConnectorAccountRecipientAccessService).GetMethod(
                "ResolveExpectedPhysicalAccessForConnectorAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var task = (Task)method.Invoke(service, [calculation, application.Id, platform.Id, connectorId, null, "Grant", CancellationToken.None])!;
            await task;
            var result = task.GetType().GetProperty("Result")!.GetValue(task)!;
            return JsonSerializer.SerializeToElement(result, result.GetType());
        }
    }

    private static void AssertRoots(JsonElement target, long expectedRoleId)
    {
        Assert.Equal(expectedRoleId, Assert.Single(target.GetProperty("RoleResolution").GetProperty("RequestedRoleIds").EnumerateArray()).GetInt64());
        Assert.All(target.GetProperty("AssignmentSources").EnumerateArray(), source =>
            Assert.Equal(expectedRoleId, source.GetProperty("RequestedTechnicalRoleId").GetInt64()));
    }
}
