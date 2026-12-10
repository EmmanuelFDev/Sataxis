using SATAxis.Application.TestData.Sets.Default;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TestData;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [Fact]
    public async Task FormalOrganizationAndPamPositionsPreserveExpectedAccessWithoutInventingObservations()
    {
        // Sólo composición del escenario; la integridad relacional y el retiro
        // se verifican con estas mismas aserciones en el ciclo SQL de SATCS.
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Validar organización formal y cuentas receptoras PAM");
        fixture.Db.ChangeTracker.Clear();
        await AssertFormalOrganizationAsync(fixture.Db);
        await AssertSatControlStageCatalogAsync(fixture.Db);
    }

    private static async Task AssertFormalOrganizationAsync(SataxisDbContext db)
    {
        const string prefix = TestDataScenarioPolicy.Prefix;
        Assert.Equal(49, await db.OrganizationUnits.CountAsync());
        Assert.Equal(33, await db.Positions.CountAsync());
        Assert.Equal(44, await db.LaborRoles.CountAsync());
        Assert.Equal(TestDataScenarioPolicy.PersonCount, await db.Persons.CountAsync());
        Assert.Equal(TestDataScenarioPolicy.TotalAccountCount, await db.Accounts.CountAsync());
        Assert.False(await db.Accounts.IgnoreQueryFilters().AnyAsync(account => account.PersonId == null));
        Assert.False(await db.Accounts.IgnoreQueryFilters()
            .AnyAsync(account => account.Username == "orphan.comm.297" || account.Username == "orphan.core.297"));
        Assert.Equal(103, await db.OrganizationUnitPositions.CountAsync());
        var assignments = await db.PersonOrganizationalAssignments.AsNoTracking()
            .Include(x => x.Person).Include(x => x.OrganizationUnitPosition).ThenInclude(x => x!.Position)
            .Where(x => x.ValidTo == null && x.IsPrimary).ToListAsync();
        Assert.Equal(189, assignments.Count);
        var singleHolderNames = new[] { "Director", "Gerente", "Líder", "Responsable", "Supervisor" };
        Assert.All(assignments.Where(x => singleHolderNames.Any(name =>
                x.OrganizationUnitPosition!.Position!.Name.StartsWith(name, StringComparison.Ordinal)))
            .GroupBy(x => x.OrganizationUnitPositionId), group => Assert.Single(group));
        Assert.False(await db.OrganizationUnits.AnyAsync(x => x.Code == prefix + "AREA-IAM"
            || x.Code == prefix + "AREA-AUD" || x.Code == prefix + "DEPT-COMP"));
        Assert.False(await db.Positions.AnyAsync(x => x.Code == prefix + "POS-CISO"
            || x.Code == prefix + "POS-IAM-MGR" || x.Code == prefix + "POS-IAM-ANL"));
        foreach (var name in new[] { "Director", "Responsable", "Analista", "Gerente", "Líder" })
            Assert.True(await db.Positions.AnyAsync(x => x.Name == name));
        // El contexto se asigna a cada par Unidad–Posición de sucursales y zonas;
        // una misma Unidad puede tener varias Posiciones con ese contexto.
        Assert.Equal(70, await db.OrganizationUnitPositionLaborRoles.CountAsync());

        var units = await db.OrganizationUnits.AsNoTracking().ToDictionaryAsync(x => x.Id);
        var byCode = units.Values.ToDictionary(x => x.Code);
        Assert.Equal(byCode[prefix + "OU-RISK"].Id, byCode[prefix + "GER-SEC"].ParentOrganizationUnitId);
        Assert.Equal(byCode[prefix + "GER-SEC"].Id, byCode[prefix + "DEPT-SEC"].ParentOrganizationUnitId);
        Assert.Equal(byCode[prefix + "DEPT-SEC"].Id, byCode[prefix + "DEPT-IAM"].ParentOrganizationUnitId);
        Assert.Equal(byCode[prefix + "DEPT-AUD"].Id, byCode[prefix + "SECT-AUD-SYS"].ParentOrganizationUnitId);
        Assert.Equal(byCode[prefix + "OU-TECH"].Id, byCode[prefix + "DEPT-DEV"].ParentOrganizationUnitId);
        foreach (var unit in units.Values)
        {
            var visited = new HashSet<long> { unit.Id };
            var parent = unit.ParentOrganizationUnitId;
            while (parent.HasValue)
            {
                Assert.True(visited.Add(parent.Value), "La jerarquía de unidades contiene un ciclo.");
                var ancestor = units[parent.Value];
                if (unit.ResponsiblePersonId.HasValue)
                    Assert.NotEqual(unit.ResponsiblePersonId, ancestor.ResponsiblePersonId);
                parent = ancestor.ParentOrganizationUnitId;
            }
        }
        var people = await db.Persons.AsNoTracking().ToDictionaryAsync(x => x.Id);
        var byEmployeeNumber = people.Values.ToDictionary(x => x.EmployeeNumber);
        var expectedAdUsernames = new Dictionary<string, string>
        {
            [TestDataScenarioPolicy.EmployeeNumber(19)] = "jvega2",
            [TestDataScenarioPolicy.EmployeeNumber(32)] = "jvega",
            [TestDataScenarioPolicy.EmployeeNumber(57)] = "vrojas2",
            [TestDataScenarioPolicy.EmployeeNumber(188)] = "vrojas"
        };
        var adPlatformId = await db.TechnicalPlatforms.Where(x => x.Code == "PLAT_WINDOWS_AD")
            .Select(x => x.Id).SingleAsync();
        var adAccounts = await db.Accounts.AsNoTracking().Include(x => x.Person)
            .Where(x => x.TechnicalPlatformId == adPlatformId && x.PersonId.HasValue
                && expectedAdUsernames.Keys.Contains(x.Person!.EmployeeNumber)).ToListAsync();
        Assert.Equal(expectedAdUsernames.Count, adAccounts.Count);
        foreach (var account in adAccounts)
        {
            var expectedUsername = expectedAdUsernames[account.Person!.EmployeeNumber];
            Assert.Equal(expectedUsername + TestDataScenarioPolicy.AccountUsernameSuffix, account.Username);
            Assert.Equal($"{expectedUsername}@bancofederal.local", account.Person.Email);
        }
        var cyberLeader = byEmployeeNumber[TestDataScenarioPolicy.EmployeeNumber(193)];
        Assert.Equal(cyberLeader.Id, byCode[prefix + "DEPT-SEC"].ResponsiblePersonId);
        var auditUnitId = byCode[prefix + "SECT-AUD-SYS"].Id;
        Assert.Equal(0, await db.SecurityMatrixRows.CountAsync(x => x.OrganizationUnitId == auditUnitId));
        Assert.True(await db.SysUsers.AnyAsync(x => x.PersonId == byEmployeeNumber[TestDataScenarioPolicy.EmployeeNumber(25)].Id));
    }

    private static async Task AssertSatControlStageAccountsAsync(SataxisDbContext db,
        TechnicalPlatform platform, TechnicalConnection connection, Connector connector,
        BusinessApplicationConnector route, TechnicalPermission[] permissions)
    {
        const string prefix = TestDataScenarioPolicy.Prefix;
        (int Sequence, string Username, string Profile, string Unit, string Position, string Name)[] expected =
        [
            (37, "vsilva", "3", "GER-SEC", "MGR-SEC", "Gerente Seguridad y Compliance"),
            (193, "cpereyra", "3", "DEPT-SEC", "LEAD-CYBER", "Líder Ciberseguridad"),
            (27, "ngarcia", "3", "DEPT-IAM", "SPEC-IAM", "Especialista Identidades y Accesos Privilegiados"),
            (15, "mdiaz", "4", "DEPT-IAM", "ANL-IAM", "Analista Identidades y Accesos Privilegiados"),
            (40, "glopez", "4", "GER-ADMIN-COST", "MGR-ADMIN-COST", "Gerente Administración y Costos"),
            (188, "vrojas", "4", "AREA-FRAUD", "LEAD-FRAUD", "Líder Prevención de Fraudes"),
            (32, "jvega", "4", "AREA-FRAUD", "SPEC-FRAUD", "Especialista Prevención de Fraudes"),
            (23, "lalvarez", "1", "SECT-NET", "TECH-ANL-NET", "Analista Técnico Redes"),
            (186, "psuarez", "1", "DEPT-DEV", "MGR-APP", "Gerente Aplicaciones"),
            (35, "mromero", "1", "AREA-APP-GENERAL", "LEAD-APP-GENERAL", "Líder Aplicaciones Generales"),
            (24, "drojas", "2", "SECT-AUD-SYS", "SPEC-AUD-SYS", "Especialista Auditoría de Sistemas")
        ];
        var accounts = await db.Accounts.AsNoTracking().Include(x => x.Person)
            .Where(account => db.AccountTechnicalConnections.Any(link =>
                link.AccountId == account.Id && link.ConnectorId == connector.Id)).ToListAsync();
        var relations = await db.AccountTechnicalConnections.AsNoTracking()
            .Where(x => x.TechnicalConnectionId == connection.Id).ToListAsync();
        var recipients = await db.ApplicationConnectorAccountRecipients.AsNoTracking()
            .Where(x => x.BusinessApplicationConnectorId == route.Id).ToListAsync();
        Assert.Equal(11, accounts.Count);
        Assert.Equal(11, relations.Count);
        Assert.Equal(11, recipients.Count);
        foreach (var (sequence, username, profile, unitCode, positionCode, name) in expected)
        {
            var account = Assert.Single(accounts, x => x.Person!.EmployeeNumber == TestDataScenarioPolicy.EmployeeNumber(sequence));
            Assert.Equal(@"nova\" + username + TestDataScenarioPolicy.AccountUsernameSuffix, account.Username);
            Assert.Equal(platform.Id, account.TechnicalPlatformId);
            Assert.Equal("nova", account.Domain);
            Assert.Equal(TestDataPublicIds.For<Account>(platform.Code, @"nova\" + username), account.PublicId);
            Assert.Equal(profile is "3" or "4", account.IsPrivileged);
            Assert.Equal("TestData", account.Source);
            Assert.Null(account.CreatedOnPlatformAt);
            Assert.Null(account.LastLoginAt);
            var relation = Assert.Single(relations, x => x.AccountId == account.Id);
            Assert.Equal(connector.Id, relation.ConnectorId);
            Assert.Equal("PendingResolution", relation.ResolutionStatus);
            Assert.Null(relation.ExternalAccountId);
            Assert.Null(relation.ObservedAccountName);
            Assert.Null(relation.ObservedStatus);
            Assert.Null(relation.LastReconciledAt);
            Assert.Single(recipients, x => x.PersonId == account.PersonId && x.AccountTechnicalConnectionId == relation.Id);
            var assignment = await db.PersonOrganizationalAssignments
                .Include(x => x.OrganizationUnitPosition).ThenInclude(x => x!.Position)
                .Include(x => x.OrganizationUnitPosition).ThenInclude(x => x!.OrganizationUnit)
                .SingleAsync(x => x.PersonId == account.PersonId && x.ValidTo == null);
            var pair = assignment.OrganizationUnitPosition!;
            Assert.Equal(prefix + unitCode, pair.OrganizationUnit!.Code);
            Assert.Equal(prefix + "POS-" + positionCode, pair.Position!.Code);
            Assert.Equal(name, pair.Position.Name);
            Assert.Equal(TestDataPublicIds.For<Position>(pair.Position.Code), pair.Position.PublicId);
            var role = await db.PositionLaborRoles.Where(x => x.PositionId == pair.PositionId)
                .Select(x => x.LaborRole!).SingleAsync();
            Assert.Equal(prefix + "LR-" + positionCode, role.Code);
            Assert.Equal(name, role.Name);
            Assert.Equal(TestDataPublicIds.For<LaborRole>(role.Code), role.PublicId);
            Assert.False(await db.OrganizationUnitPositionLaborRoles.AnyAsync(x => x.OrganizationUnitPositionId == pair.Id));
            var rolePermissions = await db.LaborRoleTechnicalPermissionRequirements.Where(x => x.LaborRoleId == role.Id)
                .Select(x => x.TechnicalPermission!).ToArrayAsync();
            var pamPermission = Assert.Single(rolePermissions, x => x.BusinessApplicationId == route.BusinessApplicationId);
            Assert.Equal(Assert.Single(permissions, x => x.TechnicalAccessResource!.ExternalReference == profile).Id, pamPermission.Id);
            Assert.Contains(rolePermissions, x => x.Code == "AD - GrupoGenerico1");
            Assert.Contains(rolePermissions, x => x.Code == "AD - GrupoGenerico2");
            Assert.Equal(profile == "2" ? 4 : 3, rolePermissions.Length);
            var technicalRoleIds = await db.LaborRoleTechnicalRoleRequirements.Where(x => x.LaborRoleId == role.Id)
                .Select(x => x.TechnicalRoleId).OrderBy(x => x).ToArrayAsync();
            if (profile == "2")
            {
                Assert.Contains(rolePermissions, x => x.Code == "AD - " + prefix + "CORE-PERM-READ");
                var retainedAuditRoleIds = await db.LaborRoleTechnicalRoleRequirements
                    .Where(x => x.LaborRole!.Code == prefix + "LR-AUDITOR")
                    .Select(x => x.TechnicalRoleId).OrderBy(x => x).ToArrayAsync();
                Assert.Equal(2, technicalRoleIds.Length);
                Assert.Equal(retainedAuditRoleIds, technicalRoleIds);
            }
            else Assert.Empty(technicalRoleIds);
        }
        var pamPermissionIds = permissions.Select(x => x.Id).ToArray();
        var pamRoleIds = await db.LaborRoleTechnicalPermissionRequirements.Where(x => pamPermissionIds.Contains(x.TechnicalPermissionId))
            .Select(x => x.LaborRoleId).ToArrayAsync();
        Assert.Equal(11, pamRoleIds.Distinct().Count());
        Assert.Equal(11, await db.PositionLaborRoles.CountAsync(x => pamRoleIds.Contains(x.LaborRoleId)));
        Assert.False(await db.OrganizationUnitPositionLaborRoles.AnyAsync(x => pamRoleIds.Contains(x.LaborRoleId)));
        var normalId = permissions.Single(x => x.Code == "SATCS_USUARIO_NORMAL").Id;
        Assert.False(await db.LaborRoleTechnicalPermissionRequirements.AnyAsync(x => x.TechnicalPermissionId == normalId));
    }
}
