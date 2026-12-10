using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationActiveScopeSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ApplicationAndRoleKeepExactConnectorsEvenWhenAnotherConnectorSharesTheirPlatform()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "SQL", Name = "SQL" };
        var application = new BusinessApplication { Code = "NATIVE", Name = "Aplicación nativa" };
        var emptyApplication = new BusinessApplication { Code = "EMPTY", Name = "Aplicación sin accesos" };
        db.AddRange(platform, application, emptyApplication);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "SQL", Name = "Conexión SQL", Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id
        };
        db.Add(connection);
        await db.SaveChangesAsync();
        var native = new Connector { Code = "NATIVE", Name = "Nativo", TechnicalConnectionId = connection.Id };
        var unrelated = new Connector { Code = "UNRELATED", Name = "Ajeno", TechnicalConnectionId = connection.Id };
        var retiredLink = new Connector { Code = "INACTIVE", Name = "Vínculo retirado", TechnicalConnectionId = connection.Id };
        db.AddRange(native, unrelated, retiredLink);
        await db.SaveChangesAsync();
        var physicalRole = new TechnicalRole
        {
            Code = "PHYSICAL", Name = "Rol de base", BusinessApplicationId = application.Id, ConnectorId = native.Id,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly
        };
        db.Add(physicalRole);
        foreach (var app in new[] { application, emptyApplication })
        {

            db.Add(new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = native.Id });
            db.Add(new BusinessApplicationConnector
            {
                BusinessApplicationId = app.Id, ConnectorId = retiredLink.Id, IsDeleted = true, DeletedAt = DateTimeOffset.UtcNow
            });
        }
        await db.SaveChangesAsync();

        // Un contexto nuevo obliga a resolver los vínculos persistidos y sus filtros en SQL real.
        await using var read = fixture.CreateContext();
        var resolver = new CertificationScopeResolver(read, new EnterpriseLookupService(read));
        foreach (var (type, id) in new[]
        {
            (CertificationTechnicalDimensionTypes.Application, application.PublicId),
            (CertificationTechnicalDimensionTypes.Application, emptyApplication.PublicId),
            (CertificationTechnicalDimensionTypes.TechnicalRole, physicalRole.PublicId)
        })
        {
            var resolved = await resolver.ResolveDefinitionAsync(Definition(type, id));
            Assert.Equal(native.Id, Assert.Single(resolved.ConnectorIds));
        }

        var wholePlatform = await resolver.ResolveDefinitionAsync(Definition(
            CertificationTechnicalDimensionTypes.TechnicalPlatform, platform.PublicId));
        Assert.Equal(3, wholePlatform.ConnectorIds.Count);
        Assert.Contains(unrelated.Id, wholePlatform.ConnectorIds);
    }

    private static CertificationScopeDefinition Definition(string type, Guid id) => new(
        CertificationScopeOrientations.OrganizationalToTechnical,
        new CertificationOrganizationalSelection(true),
        new CertificationTechnicalSelection(false, [new CertificationTechnicalDimension(type, [id])]));

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InactiveFormalAndTechnicalCatalogIsNeitherOfferedNorAcceptedOnSqlServer()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var unitType = new OrganizationUnitType { Code = "CERT-TYPE", Name = "Tipo de certificación" };
        db.OrganizationUnitTypes.Add(unitType);
        await db.SaveChangesAsync();

        var activeUnit = new OrganizationUnit { Code = "CERT-U-A", Name = "Unidad activa", OrganizationUnitTypeId = unitType.Id };
        var inactiveUnit = new OrganizationUnit { Code = "CERT-U-I", Name = "Unidad inactiva", OrganizationUnitTypeId = unitType.Id, Status = "Inactive" };
        var activePosition = new Position { Code = "CERT-P-A", Name = "Posición activa" };
        var inactivePosition = new Position { Code = "CERT-P-I", Name = "Posición inactiva", Status = "Inactive" };
        var activeRole = new LaborRole { Code = "CERT-R-A", Name = "Rol activo" };
        var inactiveRole = new LaborRole { Code = "CERT-R-I", Name = "Rol inactivo", Status = "Inactive" };
        db.AddRange(activeUnit, inactiveUnit, activePosition, inactivePosition, activeRole, inactiveRole);
        await db.SaveChangesAsync();

        var resolver = new CertificationScopeResolver(db, new EnterpriseLookupService(db));
        foreach (var (type, activeId, inactiveId) in new[]
        {
            ("OrganizationUnit", activeUnit.PublicId, inactiveUnit.PublicId),
            ("Position", activePosition.PublicId, inactivePosition.PublicId),
            ("LaborRole", activeRole.PublicId, inactiveRole.PublicId)
        })
        {
            var options = await resolver.SearchOptionsAsync(new CertificationScopeOptionsRequest(type, null, 1, 30, null));
            Assert.Contains(options.Items, item => item.Id == activeId);
            Assert.DoesNotContain(options.Items, item => item.Id == inactiveId);
            Assert.Empty(await resolver.GetOptionsByIdsAsync(type, [inactiveId]));

            var definition = new CertificationScopeDefinition(
                CertificationScopeOrientations.OrganizationalToTechnical,
                new CertificationOrganizationalSelection(false,
                    [new CertificationOrganizationalDimension(type, [inactiveId])]),
                new CertificationTechnicalSelection(true));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveDefinitionAsync(definition));
            Assert.Contains("no están activos", error.Message);
        }

        inactiveUnit.ParentOrganizationUnitId = activeUnit.Id;
        var activePair = new OrganizationUnitPosition { OrganizationUnitId = activeUnit.Id, PositionId = activePosition.Id };
        var inactiveChildPair = new OrganizationUnitPosition { OrganizationUnitId = inactiveUnit.Id, PositionId = activePosition.Id };
        var activePerson = new Person { EmployeeNumber = "CERT-A", FirstName = "Activa", LastName = "Persona" };
        var childPerson = new Person { EmployeeNumber = "CERT-I", FirstName = "Hija", LastName = "Persona" };
        db.AddRange(activePair, inactiveChildPair, activePerson, childPerson);
        await db.SaveChangesAsync();
        db.PersonOrganizationalAssignments.AddRange(
            new PersonOrganizationalAssignment
            {
                PersonId = activePerson.Id, OrganizationUnitPositionId = activePair.Id,
                IsPrimary = true, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
            },
            new PersonOrganizationalAssignment
            {
                PersonId = childPerson.Id, OrganizationUnitPositionId = inactiveChildPair.Id,
                IsPrimary = true, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
            });
        await db.SaveChangesAsync();
        foreach (var (type, id, includeDescendants) in new[]
        {
            ("OrganizationUnit", activeUnit.PublicId, true),
            ("Position", activePosition.PublicId, false)
        })
        {
            var definition = new CertificationScopeDefinition(
                CertificationScopeOrientations.OrganizationalToTechnical,
                new CertificationOrganizationalSelection(false,
                    [new CertificationOrganizationalDimension(type, [id], IncludeDescendants: includeDescendants)]),
                new CertificationTechnicalSelection(true));
            var resolved = await resolver.ResolveDefinitionAsync(definition);
            Assert.Contains(activePerson.Id, resolved.PersonIds);
            Assert.DoesNotContain(childPerson.Id, resolved.PersonIds);
        }

        var activeAgileRole = new AgileRole { Code = "CERT-AGILE-A", Name = "Rol Agile activo" };
        var inactiveAgileRole = new AgileRole { Code = "CERT-AGILE-I", Name = "Rol Agile inactivo", Status = "Inactivo" };
        var expiredAgileRole = new AgileRole
        {
            Code = "CERT-AGILE-V", Name = "Rol Agile vencido", ValidTo = DateTime.UtcNow.AddDays(-1)
        };
        db.AddRange(activeAgileRole, inactiveAgileRole, expiredAgileRole);
        await db.SaveChangesAsync();
        var agileOptions = await resolver.SearchOptionsAsync(new CertificationScopeOptionsRequest("AgileRole", null, 1, 30, null));
        Assert.Contains(agileOptions.Items, item => item.Id == activeAgileRole.PublicId);
        Assert.DoesNotContain(agileOptions.Items, item => item.Id == inactiveAgileRole.PublicId || item.Id == expiredAgileRole.PublicId);
        foreach (var id in new[] { inactiveAgileRole.PublicId, expiredAgileRole.PublicId })
        {
            Assert.Empty(await resolver.GetOptionsByIdsAsync("AgileRole", [id]));
            var definition = new CertificationScopeDefinition(
                CertificationScopeOrientations.OrganizationalToTechnical,
                new CertificationOrganizationalSelection(false,
                    [new CertificationOrganizationalDimension("AgileRole", [id])]),
                new CertificationTechnicalSelection(true));
            await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveDefinitionAsync(definition));
        }

        var activeChapter = new AgileChapter { Code = "CERT-CH-A", Name = "Chapter vigente" };
        var futureChapter = new AgileChapter { Code = "CERT-CH-F", Name = "Chapter con configuración futura" };
        db.AddRange(activeChapter, futureChapter);
        await db.SaveChangesAsync();
        var now = DateTimeOffset.UtcNow;
        db.AddRange(
            new AgileStructureRoleConfiguration { AgileRoleId = activeAgileRole.Id, StructureType = "Chapter", ChapterId = activeChapter.Id },
            new AgileStructureRoleConfiguration { AgileRoleId = activeAgileRole.Id, StructureType = "Chapter", ChapterId = futureChapter.Id,
                ValidFrom = now.AddHours(1) },
            new PersonAgileRoleAssignment { PersonId = activePerson.Id, AgileRoleId = activeAgileRole.Id,
                StructureType = "Chapter", ChapterId = activeChapter.Id, StartDate = now.AddHours(-1) },
            new PersonAgileRoleAssignment { PersonId = childPerson.Id, AgileRoleId = activeAgileRole.Id,
                StructureType = "Chapter", ChapterId = futureChapter.Id, StartDate = now.AddHours(-1) });
        await db.SaveChangesAsync();
        var roleDimension = new CertificationOrganizationalDimension("AgileRole", [activeAgileRole.PublicId]);
        var agileScope = await resolver.ResolveDefinitionAsync(new CertificationScopeDefinition(
            CertificationScopeOrientations.OrganizationalToTechnical, new CertificationOrganizationalSelection(false, [roleDimension]),
            new CertificationTechnicalSelection(true)));
        Assert.Equal(activePerson.Id, Assert.Single(agileScope.PersonIds));
        var frozenAgileContext = await AgileEffectiveAssignmentQuery.At(db, now)
            .Where(x => x.AgileRoleId == activeAgileRole.Id).ToArrayAsync();
        Assert.Equal(activePerson.Id, Assert.Single(frozenAgileContext).PersonId);
        var chapterOptions = await resolver.SearchOptionsAsync(new CertificationScopeOptionsRequest("Chapter", null, 1, 30,
            [new CertificationScopeDimension("AgileRole", [activeAgileRole.PublicId])]));
        Assert.Equal(activeChapter.PublicId, Assert.Single(chapterOptions.Items).Id);

        var platform = new TechnicalPlatform { Code = "CERT-PLAT", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "CERT-APP", Name = "Aplicación" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "CERT-CONNECTION", Name = "Conexión", TechnicalPlatformId = platform.Id
        };
        var resource = new TechnicalAccessResource
        {
            Code = "CERT-RESOURCE", TechnicalConnectionId = connection.Id,
            BusinessApplicationId = application.Id, ExternalReference = "CERT-RESOURCE"
        };
        db.TechnicalConnections.Add(connection);
        await db.SaveChangesAsync();
        resource.TechnicalConnectionId = connection.Id;
        db.TechnicalAccessResources.Add(resource);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "CERT-CONNECTOR", Name = "Conector", TechnicalConnectionId = connection.Id };
        db.Connectors.Add(connector);
        await db.SaveChangesAsync();
        var role = new TechnicalRole
        {
            Code = "CERT-ROLE", Name = "Rol técnico", BusinessApplicationId = application.Id,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            ConnectorId = connector.Id, Status = "Inactive"
        };
        var permission = new TechnicalPermission
        {
            Code = "CERT-PERM", Name = "Permiso técnico", BusinessApplicationId = application.Id,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Status = "Inactive"
        };
        db.AddRange(role, permission);
        await db.SaveChangesAsync();
        var all = await resolver.ResolveDefinitionAsync(new CertificationScopeDefinition(
            CertificationScopeOrientations.OrganizationalToTechnical,
            new CertificationOrganizationalSelection(true),
            new CertificationTechnicalSelection(true)));
        Assert.DoesNotContain(role.Id, all.RoleIds);
        Assert.DoesNotContain(permission.Id, all.PermissionIds);
        foreach (var (type, inactiveId) in new[]
        {
            (CertificationTechnicalDimensionTypes.TechnicalRole, role.PublicId),
            (CertificationTechnicalDimensionTypes.TechnicalPermission, permission.PublicId)
        })
        {
            var options = await resolver.SearchOptionsAsync(new CertificationScopeOptionsRequest(type, null, 1, 30, null));
            Assert.DoesNotContain(options.Items, item => item.Id == inactiveId);
            Assert.Empty(await resolver.GetOptionsByIdsAsync(type, [inactiveId]));

            var definition = new CertificationScopeDefinition(
                CertificationScopeOrientations.OrganizationalToTechnical,
                new CertificationOrganizationalSelection(true),
                new CertificationTechnicalSelection(false,
                    [new CertificationTechnicalDimension(type, [inactiveId])]));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => resolver.ResolveDefinitionAsync(definition));
            Assert.Contains("no están activos", error.Message);
        }
    }
}
