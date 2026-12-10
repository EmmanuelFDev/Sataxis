using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationTechnicalBoundaryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConnectorSelectionDoesNotIncludeOtherConnectorsOfTheSameApplication(bool exclude)
    {
        await using var db = CreateDb();
        var model = await SeedHybridApplicationAsync(db);
        var resolver = new CertificationScopeResolver(db, new EnterpriseLookupService(db));
        var definition = Definition(CertificationTechnicalDimensionTypes.Connector, model.SqlConnector.PublicId);
        if (exclude)
        {
            definition = definition with
            {
                TechnicalSelection = new CertificationTechnicalSelection(false,
                [
                    new(CertificationTechnicalDimensionTypes.Application, [model.Application.PublicId]),
                    new(CertificationTechnicalDimensionTypes.Connector, [], [model.ActiveDirectoryConnector.PublicId])
                ])
            };
        }

        var resolved = await resolver.ResolveDefinitionAsync(definition);

        Assert.Equal([model.Application.Id], resolved.BusinessApplicationIds);
        Assert.Equal([model.SqlConnector.Id], resolved.ConnectorIds);
        Assert.Equal([model.SqlRole.Id], resolved.RoleIds);
        Assert.Equal([model.SqlPermission.Id], resolved.PermissionIds);
        var summary = await CertificationScopeSelectionSummaryBuilder.BuildAsync(
            definition, resolver, namesCapturedAtExecution: true, CancellationToken.None);
        Assert.Contains(summary.SystemBoundary, line => line.Contains("conectores", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ConnectorCatalogAndFollowingDimensionsUseTechnicalBoundaryWithoutRequiringAccounts()
    {
        await using var db = CreateDb();
        var model = await SeedHybridApplicationAsync(db);
        var resolver = new CertificationScopeResolver(db, new EnterpriseLookupService(db));

        var connectors = await resolver.SearchOptionsAsync(new("Connector", null, 1, 30,
            [new("Application", [model.Application.PublicId])]));
        Assert.Equal(2, connectors.Total);
        var roles = await resolver.SearchOptionsAsync(new("TechnicalRole", null, 1, 30,
            [new("Connector", [model.SqlConnector.PublicId])]));
        Assert.Equal([model.SqlRole.PublicId], roles.Items.Select(item => item.Id));
        var permissions = await resolver.SearchOptionsAsync(new("TechnicalPermission", null, 1, 30,
            [new("Connector", [model.SqlConnector.PublicId])]));
        Assert.Equal([model.SqlPermission.PublicId], permissions.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task ExcludingEveryConnectorLeavesNoTechnicalAccessesOrEvidenceConnectors()
    {
        await using var db = CreateDb();
        var model = await SeedHybridApplicationAsync(db);
        var resolver = new CertificationScopeResolver(db, new EnterpriseLookupService(db));
        var definition = new CertificationScopeDefinition(
            CertificationScopeOrientations.OrganizationalToTechnical,
            new CertificationOrganizationalSelection(true),
            new CertificationTechnicalSelection(true,
                [new("Connector", [], [model.SqlConnector.PublicId, model.ActiveDirectoryConnector.PublicId])]));

        var resolved = await resolver.ResolveDefinitionAsync(definition);

        Assert.Empty(resolved.ConnectorIds);
        Assert.Empty(resolved.RoleIds);
        Assert.Empty(resolved.PermissionIds);
    }

    [Fact]
    public async Task LogicalRoleTargetsRemainInsideTheSelectedConnector()
    {
        await using var db = CreateDb();
        var model = await SeedHybridApplicationAsync(db);
        var logicalRole = new TechnicalRole { Code = "ROLE-LOGICAL", Name = "Rol lógico" };
        db.Add(logicalRole);
        await db.SaveChangesAsync();
        db.AddRange(
            new TechnicalRolePermission { TechnicalRoleId = logicalRole.Id, TechnicalPermissionId = model.SqlPermission.Id },
            new TechnicalRolePermission { TechnicalRoleId = logicalRole.Id, TechnicalPermissionId = model.ActiveDirectoryPermission.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = logicalRole.Id, ContributingTechnicalRoleId = model.SqlRole.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = logicalRole.Id, ContributingTechnicalRoleId = model.ActiveDirectoryRole.Id });
        await db.SaveChangesAsync();
        var resolver = new CertificationScopeResolver(db, new EnterpriseLookupService(db));
        var definition = new CertificationScopeDefinition(
            CertificationScopeOrientations.OrganizationalToTechnical,
            new CertificationOrganizationalSelection(true),
            new CertificationTechnicalSelection(false,
            [
                new("TechnicalRole", [logicalRole.PublicId]),
                new("Connector", [model.SqlConnector.PublicId])
            ]));

        var resolved = await resolver.ResolveDefinitionAsync(definition);

        Assert.Equal([model.SqlConnector.Id], resolved.ConnectorIds);
        Assert.Equal([model.SqlRole.Id], resolved.RoleIds);
        Assert.Equal([model.SqlPermission.Id], resolved.PermissionIds);
    }

    [Fact]
    public async Task TechnicalPlatformKeepsOnlyRolesPermissionsAndConnectorsOwnedByThatPlatform()
    {
        await using var db = CreateDb();
        var model = await SeedHybridApplicationAsync(db);
        var resolver = new CertificationScopeResolver(db, new EnterpriseLookupService(db));

        var resolved = await resolver.ResolveDefinitionAsync(Definition(
            CertificationTechnicalDimensionTypes.TechnicalPlatform,
            model.ActiveDirectoryPlatform.PublicId));

        Assert.Equal(new[] { model.ActiveDirectoryPlatform.Id }, resolved.TechnicalPlatformIds);
        Assert.Equal(new[] { model.Application.Id }, resolved.BusinessApplicationIds);
        Assert.Equal(new[] { model.ActiveDirectoryRole.Id }, resolved.RoleIds);
        Assert.Equal(new[] { model.ActiveDirectoryPermission.Id }, resolved.PermissionIds);
        Assert.Equal(new[] { model.ActiveDirectoryConnector.Id }, resolved.ConnectorIds);
        Assert.DoesNotContain(model.SqlRole.Id, resolved.RoleIds);
        Assert.DoesNotContain(model.SqlPermission.Id, resolved.PermissionIds);
        Assert.DoesNotContain(model.SqlConnector.Id, resolved.ConnectorIds);
    }

    [Fact]
    public async Task TechnicalPermissionKeepsOnlyThePlatformOfItsConnector()
    {
        await using var db = CreateDb();
        var model = await SeedHybridApplicationAsync(db);
        var resolver = new CertificationScopeResolver(db, new EnterpriseLookupService(db));

        var resolved = await resolver.ResolveDefinitionAsync(Definition(
            CertificationTechnicalDimensionTypes.TechnicalPermission,
            model.SqlPermission.PublicId));

        Assert.Equal(new[] { model.SqlPlatform.Id }, resolved.TechnicalPlatformIds);
        Assert.Equal(new[] { model.Application.Id }, resolved.BusinessApplicationIds);
        Assert.Equal(new[] { model.SqlPermission.Id }, resolved.PermissionIds);
        Assert.Equal(new[] { model.SqlConnector.Id }, resolved.ConnectorIds);
        Assert.DoesNotContain(model.ActiveDirectoryPlatform.Id, resolved.TechnicalPlatformIds);
    }

    [Fact]
    public async Task AllTechnicalCatalogExcludesInactiveRoleAndPermission()
    {
        await using var db = CreateDb();
        var model = await SeedHybridApplicationAsync(db);
        model.ActiveDirectoryRole.Status = "Inactive";
        model.ActiveDirectoryPermission.Status = "Inactive";
        await db.SaveChangesAsync();
        var resolver = new CertificationScopeResolver(db, new EnterpriseLookupService(db));

        var resolved = await resolver.ResolveDefinitionAsync(new CertificationScopeDefinition(
            CertificationScopeOrientations.OrganizationalToTechnical,
            new CertificationOrganizationalSelection(true),
            new CertificationTechnicalSelection(true)));

        Assert.DoesNotContain(model.ActiveDirectoryRole.Id, resolved.RoleIds);
        Assert.DoesNotContain(model.ActiveDirectoryPermission.Id, resolved.PermissionIds);
        Assert.Contains(model.SqlPermission.Id, resolved.PermissionIds);
    }

    [Theory]
    [InlineData(CertificationTechnicalDimensionTypes.TechnicalRole)]
    [InlineData(CertificationTechnicalDimensionTypes.TechnicalPermission)]
    public async Task ExplicitInactiveTechnicalSelectionIsRejected(string type)
    {
        await using var db = CreateDb();
        var model = await SeedHybridApplicationAsync(db);
        model.ActiveDirectoryRole.Status = "Inactive";
        model.ActiveDirectoryPermission.Status = "Inactive";
        await db.SaveChangesAsync();
        var resolver = new CertificationScopeResolver(db, new EnterpriseLookupService(db));
        var id = type == CertificationTechnicalDimensionTypes.TechnicalRole
            ? model.ActiveDirectoryRole.PublicId
            : model.ActiveDirectoryPermission.PublicId;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            resolver.ResolveDefinitionAsync(Definition(type, id)));

        Assert.Contains("no están activos", error.Message);
        var options = await resolver.SearchOptionsAsync(new CertificationScopeOptionsRequest(type, null, 1, 30, null));
        Assert.DoesNotContain(options.Items, item => item.Id == id);
    }

    [Theory]
    [InlineData("OrganizationUnit")]
    [InlineData("Position")]
    [InlineData("LaborRole")]
    public async Task InactiveFormalCatalogCannotBeSelected(string type)
    {
        await using var db = CreateDb();
        var unitType = new OrganizationUnitType { Code = "TYPE", Name = "Tipo" };
        db.OrganizationUnitTypes.Add(unitType);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "UNIT", Name = "Unidad", OrganizationUnitTypeId = unitType.Id, Status = "Inactive" };
        var position = new Position { Code = "POSITION", Name = "Posición", Status = "Inactive" };
        var laborRole = new LaborRole { Code = "LABOR", Name = "Rol laboral", Status = "Inactive" };
        db.AddRange(unit, position, laborRole);
        await db.SaveChangesAsync();
        var id = type switch
        {
            "OrganizationUnit" => unit.PublicId,
            "Position" => position.PublicId,
            _ => laborRole.PublicId
        };
        var resolver = new CertificationScopeResolver(db, new EnterpriseLookupService(db));
        var definition = new CertificationScopeDefinition(
            CertificationScopeOrientations.OrganizationalToTechnical,
            new CertificationOrganizationalSelection(false,
                [new CertificationOrganizationalDimension(type, [id])]),
            new CertificationTechnicalSelection(true));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveDefinitionAsync(definition));

        Assert.Contains("no están activos", error.Message);
        var options = await resolver.SearchOptionsAsync(new CertificationScopeOptionsRequest(type, null, 1, 30, null));
        Assert.DoesNotContain(options.Items, item => item.Id == id);
    }

    private static CertificationScopeDefinition Definition(
        string technicalType,
        Guid selectedId
    )
    {
        return new(
            CertificationScopeOrientations.OrganizationalToTechnical,
            new CertificationOrganizationalSelection(true),
            new CertificationTechnicalSelection(
                false,
                new[] { new CertificationTechnicalDimension(technicalType, new[] { selectedId }) }));
    }

    private static async Task<HybridApplicationModel> SeedHybridApplicationAsync(SataxisDbContext db)
    {
        var activeDirectoryPlatform = new TechnicalPlatform { Code = "PLAT-AD", Name = "Windows AD", Status = "Active" };
        var sqlPlatform = new TechnicalPlatform { Code = "PLAT-SQL", Name = "SQL Server", Status = "Active" };
        var application = new BusinessApplication { Code = "APP-HYBRID", Name = "Aplicación híbrida", Status = "Active" };
        db.AddRange(activeDirectoryPlatform, sqlPlatform, application);
        await db.SaveChangesAsync();

        var activeDirectoryConnection = new TechnicalConnection
        {
            Code = "TECH-AD",
            Name = "Acceso AD",
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap,
            TechnicalPlatformId = activeDirectoryPlatform.Id,
            Status = "Active"
        };
        var sqlConnection = new TechnicalConnection
        {
            Code = "TECH-SQL",
            Name = "Acceso SQL",
            Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = sqlPlatform.Id,
            Status = "Active"
        };
        db.TechnicalConnections.AddRange(activeDirectoryConnection, sqlConnection);
        await db.SaveChangesAsync();
        var activeDirectoryConnector = new Connector
        {
            Code = "CON-AD",
            Name = "Conector AD",
            TechnicalConnectionId = activeDirectoryConnection.Id,
            Status = "Active"
        };
        var sqlConnector = new Connector
        {
            Code = "CON-SQL",
            Name = "Conector SQL",
            TechnicalConnectionId = sqlConnection.Id,
            Status = "Active"
        };
        db.AddRange(
            activeDirectoryConnector,
            sqlConnector);
        await db.SaveChangesAsync();

        db.AddRange(
            new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = activeDirectoryConnector.Id },
            new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = sqlConnector.Id });
        await db.SaveChangesAsync();

        var activeDirectoryRole = new TechnicalRole
        {
            Code = "ROLE-AD",
            Name = "Rol AD",
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly,
            BusinessApplicationId = application.Id,
            ConnectorId = activeDirectoryConnector.Id,
            Status = "Active"
        };
        var sqlRole = new TechnicalRole
        {
            Code = "ROLE-SQL",
            Name = "Rol SQL",
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly,
            BusinessApplicationId = application.Id,
            ConnectorId = sqlConnector.Id,
            Status = "Active"
        };
        var activeDirectoryPermission = new TechnicalPermission
        {
            Code = "PERM-AD",
            Name = "Permiso AD",
            BusinessApplicationId = application.Id,
            ConnectorId = activeDirectoryConnector.Id,
            TechnicalAccessResourceId = 1,
            Status = "Active"
        };
        var sqlPermission = new TechnicalPermission
        {
            Code = "PERM-SQL",
            Name = "Permiso SQL",
            BusinessApplicationId = application.Id,
            ConnectorId = sqlConnector.Id,
            TechnicalAccessResourceId = 2,
            Status = "Active"
        };
        db.AddRange(activeDirectoryRole, sqlRole, activeDirectoryPermission, sqlPermission);
        await db.SaveChangesAsync();

        return new HybridApplicationModel(
            activeDirectoryPlatform,
            sqlPlatform,
            application,
            activeDirectoryConnector,
            sqlConnector,
            activeDirectoryRole,
            sqlRole,
            activeDirectoryPermission,
            sqlPermission);
    }

    private static SataxisDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("certification-technical-boundary-" + Guid.NewGuid().ToString("N"))
            .Options;
        return new SataxisDbContext(options);
    }

    private sealed record HybridApplicationModel(
        TechnicalPlatform ActiveDirectoryPlatform,
        TechnicalPlatform SqlPlatform,
        BusinessApplication Application,
        Connector ActiveDirectoryConnector,
        Connector SqlConnector,
        TechnicalRole ActiveDirectoryRole,
        TechnicalRole SqlRole,
        TechnicalPermission ActiveDirectoryPermission,
        TechnicalPermission SqlPermission
    );
}
