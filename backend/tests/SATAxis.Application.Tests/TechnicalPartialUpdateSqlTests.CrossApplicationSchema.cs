using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TechnicalRoleSqlSchemaEnforcesModeScopeAndReservesDeletedCodes()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        Assert.Null(db.Model.FindEntityType(typeof(TechnicalRoleComposition))!.FindProperty("RelationKind"));
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>(
            "SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id = OBJECT_ID(N'sataxis.TechnicalRoleComposition') AND name = N'RelationKind'").SingleAsync());
        var logical = await db.TechnicalRoles.SingleAsync();
        var permission = await db.TechnicalPermissions.SingleAsync();
        var application = new BusinessApplication { Code = "OTHER", Name = "Otra Aplicación" };
        db.Add(application);
        await db.SaveChangesAsync();
        var physical = new TechnicalRole { Code = logical.Code, Name = "Rol físico", MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            BusinessApplicationId = permission.BusinessApplicationId, ConnectorId = permission.ConnectorId };
        db.AddRange(physical, new TechnicalRole { Code = logical.Code, Name = "Rol de otra Aplicación",
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, BusinessApplicationId = application.Id, ConnectorId = permission.ConnectorId });
        await db.SaveChangesAsync();
        Assert.Equal(3, await db.TechnicalRoles.CountAsync());
        logical.IsDeleted = true;
        physical.IsDeleted = true;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        async Task Reject(TechnicalRole invalid, bool duplicate)
        {
            db.Add(invalid);
            var failure = await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
            var sql = Assert.IsType<SqlException>(failure.GetBaseException());
            if (duplicate) Assert.Contains(sql.Number, new[] { 2601, 2627 });
            else
            {
                Assert.Equal(547, sql.Number);
                Assert.Contains("CK_TechnicalRole_PhysicalDestination", sql.Message, StringComparison.Ordinal);
            }
            db.ChangeTracker.Clear();
        }
        await Reject(new TechnicalRole { Code = logical.Code, Name = "Código global reservado" }, true);
        await Reject(new TechnicalRole { Code = physical.Code, Name = "Código físico reservado", MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            BusinessApplicationId = physical.BusinessApplicationId, ConnectorId = physical.ConnectorId }, true);
        await Reject(new TechnicalRole { Code = "INVALID_LOGICAL", Name = "Lógico con propietario",
            BusinessApplicationId = permission.BusinessApplicationId, ConnectorId = permission.ConnectorId }, false);
        await Reject(new TechnicalRole { Code = "INVALID_PHYSICAL", Name = "Físico sin destino", MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement }, false);
        await Reject(new TechnicalRole { Code = "PARTIAL_DESTINATION", Name = "Destino incompleto", MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            BusinessApplicationId = permission.BusinessApplicationId }, false);
        Assert.Equal(3, await db.TechnicalRoles.IgnoreQueryFilters().CountAsync());
    }
}
