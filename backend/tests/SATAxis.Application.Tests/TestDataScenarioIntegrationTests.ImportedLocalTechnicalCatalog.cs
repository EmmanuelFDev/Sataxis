using SATAxis.Application.TestData.Sets.Default;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [Fact]
    public async Task ImportedLocalCatalogPreservesPublicIdsContentsAndExpectedAccessWithoutObservations()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Incorporar el catálogo local aprobado");
        await AssertImportedLocalCatalogAsync(fixture);
        var firstIds = await fixture.Db.TechnicalPermissions.OrderBy(x => x.Code).Select(x => x.PublicId).ToArrayAsync();
        var repeated = await fixture.TestData.LoadAsync("Repetir la carga sin duplicar el catálogo");
        Assert.Equal(1, repeated.ScenarioRevision);
        Assert.Equal(firstIds, await fixture.Db.TechnicalPermissions.OrderBy(x => x.Code).Select(x => x.PublicId).ToArrayAsync());
        await AssertImportedLocalCatalogAsync(fixture);
    }

    [LiveSqlServerFact]
    public async Task ImportedLocalCatalogLoadsRemovesAndReloadsInIsolatedSqlWithoutTouchingExistingData()
    {
        var databaseName = "SATAxisDemoOriginTest_" + Guid.NewGuid().ToString("N");
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer($"Server=localhost;Database={databaseName};Integrated Security=True;Encrypt=False",
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        await using var fixture = await TestFixture.CreateAsync(databaseOptions: options);
        var retained = new Position { Code = "POS_AJENA_AL_SET", Name = "Posición ajena al set" };
        fixture.Db.Add(retained);
        await fixture.Db.SaveChangesAsync();
        await fixture.TestData.LoadAsync("Cargar únicamente en la base SQL temporal");
        await AssertImportedLocalCatalogAsync(fixture, additionalPositions: 1);
        await fixture.TestData.RemoveAsync("Retirar únicamente el set de la base temporal");
        Assert.Equal(retained.PublicId, (await fixture.Db.Positions.SingleAsync()).PublicId);
        Assert.Empty(await fixture.Db.TechnicalRolePermissions.ToArrayAsync());
        Assert.Empty(await fixture.Db.LaborRoleTechnicalRoleRequirements.ToArrayAsync());
        Assert.Empty(await fixture.Db.TechnicalAccessResources.ToArrayAsync());
        await fixture.TestData.LoadAsync("Recargar el set en la misma base temporal");
        await AssertImportedLocalCatalogAsync(fixture, additionalPositions: 1);
    }

    private static async Task AssertImportedLocalCatalogAsync(TestFixture fixture, int additionalPositions = 0)
    {
        var db = fixture.Db;
        Assert.Equal(27, await db.BusinessApplications.CountAsync());
        Assert.Equal(145, await db.TechnicalPermissions.CountAsync());
        Assert.Equal(145, await db.TechnicalAccessResources.CountAsync());
        Assert.Equal(721, await db.TechnicalPermissionOperations.CountAsync());
        Assert.Equal(10, await db.TechnicalRoles.CountAsync());
        Assert.Equal(44, await db.LaborRoles.CountAsync());
        Assert.Equal(33 + additionalPositions, await db.Positions.CountAsync());
        Assert.Equal(517, await db.Accounts.CountAsync());
        await AssertCriticalGroupCatalogAsync(db, isDemo: false);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.Connectors.Where(x => x.Code.StartsWith("EXTERR")).ToArrayAsync());
        Assert.Empty(await db.TechnicalRoles.Where(x => x.Code.StartsWith("QA_") || x.Code == "ROL_AD_TODOS_SUCURSALES").ToArrayAsync());
        Assert.Empty(await db.LaborRoles.Where(x => x.Code.StartsWith("QA_") || x.Code == "RLAB_GENERICO_SUCURSALES").ToArrayAsync());
        var ad = await db.Connectors.SingleAsync(x => x.Code == "AD_NOVA");
        var sql = await db.Connectors.SingleAsync(x => x.Code == "SQL_SW_SECURITY");
        var consolidated = await db.BusinessApplications.SingleAsync(x => x.Code == "715-PosicionConsolidada");
        var employee = await db.BusinessApplications.SingleAsync(x => x.Code == "802-Empleado Digital Bancor");
        Assert.Equal(new Guid("89355f8b-fd0d-49e4-aae2-b4ff4a673850"), consolidated.PublicId);
        Assert.Equal(new Guid("f5e7c95f-c6ab-41e8-a095-9092e44f2810"), employee.PublicId);
        Assert.Equal("", (await db.BusinessApplicationConnectors.SingleAsync(x => x.BusinessApplicationId == consolidated.Id && x.ConnectorId == ad.Id)).ExternalApplicationIdentifier);
        Assert.Equal("802", (await db.BusinessApplicationConnectors.SingleAsync(x => x.BusinessApplicationId == employee.Id && x.ConnectorId == sql.Id)).ExternalApplicationIdentifier);
        var expected = new[]
        {
            ("AD - 715_PosicionConsolidada", "23d3b22d-7bb6-450a-9e3a-9348b585d16a", "715_PosicionConsolidada_PR1", "5fc93291-9d67-4e66-acc9-8477ae204b1c"),
            ("AD - GPR_UsuariosSucursales", "ab9925d8-b673-42d1-9ea1-36cb3aeac7ee", "GPR_UsuariosSucursales_PR1", "d2c151f9-97b8-4b77-ac27-a459dea4e27c"),
            ("SS - Empleado Digital Bancor - Usuario General", "fef46398-68ce-4249-a248-ae5ae8763027", "1", "2d0978b9-1ccd-49db-8419-c09410a10ab3"),
            ("SS - Empleado Digital Bancor - Recursos Humanos", "bcc197b6-6522-4b89-9878-20b15818b7c9", "2", "73104777-f7e2-40ed-b613-4aa784d5695d"),
            ("SS - Empleado Digital Bancor - RSE", "bd938945-a340-41a2-a062-94369e4a1f3f", "3", "0ea7a790-debd-4cc3-a2a0-902300c1c216"),
            ("SS - Empleado Digital Bancor - Servicios al Personal", "6e2559c7-cf98-465b-b066-b10128919b4d", "4", "5f132bb3-5c90-4cd0-ba88-bc014534eec1"),
            ("SS - Empleado Digital Bancor - Plan de Carrera y Desarrollo", "e2813a0e-bf49-44f6-b2bd-b14a4712c0b1", "5", "18916bdc-3d4a-4246-beb7-d1900a24af58"),
            ("SS - Empleado Digital Bancor - Admin Datos Oficina Sueldos", "ad2dc81e-d559-46f5-b816-a13d10423b27", "6", "9da5616f-5f6e-4e74-88ce-4a6db0c04d6a")
        };
        foreach (var (code, publicId, reference, resourceId) in expected)
        {
            var permission = await db.TechnicalPermissions.Include(x => x.TechnicalAccessResource).SingleAsync(x => x.Code == code);
            var resource = permission.TechnicalAccessResource!;
            var isSql = code.StartsWith("SS - ");
            Assert.Equal(new Guid(publicId), permission.PublicId);
            Assert.Equal(new Guid(resourceId), resource.PublicId);
            Assert.Equal(reference, resource.ExternalReference);
            Assert.Equal(isSql ? sql.Id : ad.Id, permission.ConnectorId);
            Assert.Equal(isSql ? sql.TechnicalConnectionId : ad.TechnicalConnectionId, resource.TechnicalConnectionId);
            Assert.Null(resource.BusinessApplicationId);
            Assert.Empty(resource.ResolvedExternalReference);
            Assert.Empty(resource.ResolvedExternalReferenceType);
            Assert.Null(resource.ResolvedResourcePath);
            if (isSql)
            {
                Assert.Equal(employee.Id, permission.BusinessApplicationId);
                Assert.Equal(new Guid("6402e717-3bd3-46f1-9123-ecbcd9e09d45"), permission.AccessMechanismId);
                Assert.Equal("SQLTABLE:FE46A733AB4BA03D8F6381CEF585372E13AE7F23AB652BABBBE4BF5F315EA115", resource.ExternalScope);
            }
            var operations = await db.TechnicalPermissionOperations.Where(x => x.TechnicalPermissionId == permission.Id).ToArrayAsync();
            Assert.Equal(new[] { "Grant", "Query", "Revoke", "Rollback", "Verify" }, operations.Select(x => x.OperationType).OrderBy(x => x).ToArray());
            Assert.All(operations, x => { Assert.Equal("InheritConnector", x.ExecutionMode); Assert.Null(x.CommandTemplate); });
            Assert.False(await db.AccountTechnicalPermissionAssignmentSources.AnyAsync(x => x.AccountTechnicalPermissionAssignment!.TechnicalPermissionId == permission.Id));
        }
        var generic = await db.LaborRoles.SingleAsync(x => x.Code == "RLAB_GENERICO");
        Assert.Empty(await db.LaborRoleTechnicalPermissionRequirements.Where(x => x.LaborRoleId == generic.Id).ToArrayAsync());
        var containers = await db.LaborRoleTechnicalRoleRequirements.Where(x => x.LaborRoleId == generic.Id).Select(x => x.TechnicalRole!).ToArrayAsync();
        Assert.Equal(new[] { "ROL_AD_TODOS", "ROL_SS_TODOS" }, containers.Select(x => x.Code).OrderBy(x => x).ToArray());
        Assert.All(containers, x => { Assert.Equal("LogicalContainer", x.MaterializationMode); Assert.Null(x.BusinessApplicationId); Assert.Null(x.ConnectorId); Assert.Null(x.TechnicalAccessResourceId); });
        var adContainer = Assert.Single(containers, x => x.Code == "ROL_AD_TODOS");
        var sqlContainer = Assert.Single(containers, x => x.Code == "ROL_SS_TODOS");
        Assert.Equal(new Guid("58519486-358b-47e2-a55c-8c4b932fb9db"), adContainer.PublicId);
        Assert.Equal(new Guid("4795896a-7683-4916-8660-9ee04c4129a8"), sqlContainer.PublicId);
        Assert.Equal(new[] { "AD - 715_PosicionConsolidada", "AD - 811_Workplace_ADSync", "AD - GrupoGenerico1", "AD - GrupoGenerico2" },
            await db.TechnicalRolePermissions.Where(x => x.TechnicalRoleId == adContainer.Id).Select(x => x.TechnicalPermission!.Code).OrderBy(x => x).ToArrayAsync());
        Assert.Equal("SS - Empleado Digital Bancor - Usuario General", Assert.Single(await db.TechnicalRolePermissions
            .Where(x => x.TechnicalRoleId == sqlContainer.Id).Select(x => x.TechnicalPermission!.Code).ToArrayAsync()));
        var person = await db.Persons.SingleAsync(x => x.EmployeeNumber == TestDataScenarioPolicy.EmployeeNumber(1));
        var calculation = (await new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, DateTimeOffset.UtcNow))!;
        var fromGeneric = calculation.Permissions.Where(x => x.ExpectedOrigins.Any(origin => origin.LaborRoleId == generic.Id)).Select(x => x.Code).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "AD - 715_PosicionConsolidada", "AD - 811_Workplace_ADSync", "AD - GrupoGenerico1", "AD - GrupoGenerico2", "SS - Empleado Digital Bancor - Usuario General" }, fromGeneric);
        Assert.All(calculation.Permissions.Where(x => expected.Any(p => p.Item1 == x.Code)), x => Assert.False(x.Observed));
        Assert.Equal(178, await db.AccountTechnicalConnections.CountAsync(x => x.ConnectorId == sql.Id));
        using var manifest = JsonDocument.Parse((await db.SystemParameters.SingleAsync(x => x.Key == "DemoDataManifest")).Value);
        foreach (var name in new[] { nameof(BusinessApplication), nameof(TechnicalPermission), nameof(TechnicalRole), nameof(TechnicalAccessResource) })
        {
            var count = manifest.RootElement.GetProperty("Entities").GetProperty(name).GetArrayLength();
            Assert.Equal(name switch { nameof(BusinessApplication) => 27, nameof(TechnicalRole) => 10, _ => 145 }, count);
        }
        await AssertBranchTechnicalCatalogAsync(fixture);
    }
}
