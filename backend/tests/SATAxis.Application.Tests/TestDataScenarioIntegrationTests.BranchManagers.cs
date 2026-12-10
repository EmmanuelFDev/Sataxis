using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [Fact]
    public async Task BranchManagersReceiveTheirDocumentedAdAndSoftwareSecurityPermissionsThroughTheLaborRole()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Validar los permisos AD de Gerente de Sucursal");
        var db = fixture.Db;
        var laborRole = await db.LaborRoles.SingleAsync(x => x.Code == "RLAB_GERENTE_SUCURSAL");
        var expected = new[]
        {
            ("452_Intranet", "452-Intranet"),
            ("TRNN_PCGERE", "570-TM"),
            ("TRNL_PCGERE", "570-TM"),
            ("629_TarjetasWeb", "629-Tarjetas Web"),
            ("723_TableroDeControl", "723-Tablero de Control Cliente Unico"),
            ("Factoring_Asistoper", "523-Factoring"),
            ("Navegacion_Estandar", "Internet"),
            ("754SUC_reportes", "754-MERCAP-Unitrade Web Sucursales"),
            ("754SUC_trading", "754-MERCAP-Unitrade Web Sucursales"),
            ("754SUC_autorizador", "754-MERCAP-Unitrade Web Sucursales"),
            ("639_MundoBancor", "639-Mundo Bancor"),
            ("811_Workplace_ADSync", "811-Workplace")
        };
        var extraCodes = new[]
        {
            "AD - 707_CaratulasLegajosWeb",
            "AD - 715_PosicionConsolidada",
            "SS - Bancor - On Line Web - Comercial Sucursal",
            "SS - Carátulas de Legajos Web - Usuario Supervisor Operativo",
            "SS - Cliente Unico - Consulta Sucursales",
            "SS - Comercios Web - Consulta",
            "SS - Débito Directo - Operador Sucursal",
            "SS - Edms - Supervisor Matriz/Sucursal",
            "SS - I-Sol - Ejecutivo de Atención",
            "SS - Mercado de Cambio Web - Gerente",
            "SS - Mundo Bancor - Centralizadora",
            "SS - Préstamos Web 40 - Consulta Full",
            "SS - Sistema Integral de Valores - Sucursal Comercial",
            "SS - Sistema de Transporte - Consulta",
            "SS - Tarjetas Web - Ejecutivo Cliente"
        };
        var expectedCodes = expected.Select(x => "AD - " + x.Item1).Concat(extraCodes)
            .OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var requirements = await db.LaborRoleTechnicalPermissionRequirements.AsNoTracking()
            .Where(x => x.LaborRoleId == laborRole.Id)
            .Select(x => new
            {
                x.TechnicalPermission!.Code,
                ApplicationCode = x.TechnicalPermission.BusinessApplication!.Code,
                ConnectorCode = x.TechnicalPermission.Connector!.Code,
                x.TechnicalPermission.TechnicalAccessResource!.ExternalReference
            }).ToArrayAsync();
        Assert.Equal(expectedCodes, requirements.Select(x => x.Code)
            .OrderBy(x => x, StringComparer.Ordinal).ToArray());
        foreach (var (permissionCode, applicationCode) in expected)
        {
            var requirement = Assert.Single(requirements, x => x.Code == "AD - " + permissionCode);
            Assert.Equal(applicationCode, requirement.ApplicationCode);
            Assert.Equal("AD_NOVA", requirement.ConnectorCode);
            Assert.Equal(permissionCode + "_PR1", requirement.ExternalReference);
        }
        Assert.False(await db.LaborRoleTechnicalRoleRequirements.AnyAsync(x => x.LaborRoleId == laborRole.Id));

        var previousRole = await db.TechnicalRoles.SingleAsync(x => x.Code == "SATAXIS-TEST-CORE-ROLE-SUPERVISOR");
        var previousPermission = await db.TechnicalPermissions.SingleAsync(x => x.Code == "AD - SATAXIS-TEST-CORE-PERM-AUTHORIZE");
        Assert.True(await db.LaborRoleTechnicalRoleRequirements.AnyAsync(x => x.TechnicalRoleId == previousRole.Id));
        Assert.True(await db.TechnicalRolePermissions.AnyAsync(x => x.TechnicalPermissionId == previousPermission.Id));

        var managers = await (
            from assignment in db.PersonOrganizationalAssignments.AsNoTracking()
            join combination in db.OrganizationUnitPositions.AsNoTracking()
                on assignment.OrganizationUnitPositionId equals combination.Id
            join position in db.Positions.AsNoTracking() on combination.PositionId equals position.Id
            join account in db.Accounts.AsNoTracking() on assignment.PersonId equals account.PersonId
            where position.Code == "POS_GERENTE_SUCURSAL"
                && account.TechnicalPlatform!.Code == "PLAT_WINDOWS_AD"
            select new { assignment.PersonId, AccountId = account.Id }
        ).ToArrayAsync();
        Assert.Equal(11, managers.Length);
        Assert.Equal(11, managers.Select(x => x.PersonId).Distinct().Count());
        var calculationService = new EffectiveAccessCalculationService(db);
        var applicationCodes = expected.Select(x => x.Item2)
            .Concat(new[] { "707-Caratulas Legajos Web", "715-PosicionConsolidada" })
            .Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray();
        foreach (var manager in managers)
        {
            var calculation = await calculationService.CalculateAsync(manager.PersonId, DateTimeOffset.UtcNow);
            Assert.NotNull(calculation);
            var rolePermissions = calculation.Permissions
                .Where(x => x.ExpectedOrigins.Any(origin => origin.LaborRoleId == laborRole.Id)).ToArray();
            Assert.Equal(expectedCodes, rolePermissions.Select(x => x.Code)
                .OrderBy(x => x, StringComparer.Ordinal).ToArray());
            Assert.All(rolePermissions, permission =>
            {
                Assert.True(permission.Expected);
                Assert.False(permission.Observed);
            });
            Assert.DoesNotContain(calculation.Roles,
                x => x.ExpectedOrigins.Any(origin => origin.LaborRoleId == laborRole.Id));
            var recipientApplicationCodes = await db.ApplicationConnectorAccountRecipients.AsNoTracking()
                .Where(x => x.PersonId == manager.PersonId
                    && x.AccountTechnicalConnection!.AccountId == manager.AccountId
                    && x.BusinessApplicationConnector!.Connector!.Code == "AD_NOVA"
                    && applicationCodes.Contains(x.BusinessApplicationConnector.BusinessApplication!.Code))
                .Select(x => x.BusinessApplicationConnector!.BusinessApplication!.Code)
                .OrderBy(x => x).ToArrayAsync();
            Assert.Equal(applicationCodes, recipientApplicationCodes);
        }
    }
}
