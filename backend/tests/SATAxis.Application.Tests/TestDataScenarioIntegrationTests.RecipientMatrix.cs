using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    private static async Task AssertAccountsHaveOnlyExpectedRecipientsAsync(TestFixture fixture)
    {
        var accounts = await fixture.Db.Accounts.AsNoTracking()
            .Where(account => !account.IsDeleted && account.PersonId.HasValue)
            .Select(account => new { account.Id, PersonId = account.PersonId!.Value, account.TechnicalPlatformId })
            .ToArrayAsync();
        var accountIds = accounts.Select(account => account.Id).ToArray();
        var links = await fixture.Db.AccountTechnicalConnections.AsNoTracking()
            .Where(link => !link.IsDeleted && accountIds.Contains(link.AccountId))
            .Select(link => new { link.Id, link.AccountId, link.ConnectorId, link.TechnicalConnectionId })
            .ToArrayAsync();
        var bindings = await fixture.Db.BusinessApplicationConnectors.AsNoTracking()
            .Where(binding => !binding.IsDeleted && !binding.BusinessApplication.IsDeleted
                && binding.BusinessApplication.Status == "Active" && !binding.Connector.IsDeleted
                && (binding.Connector.Status == "Active" || binding.Connector.Status == "Activo"))
            .Select(binding => new { binding.Id, binding.ConnectorId, binding.BusinessApplicationId,
                binding.Connector.TechnicalConnectionId })
            .ToArrayAsync();
        var recipients = await fixture.Db.ApplicationConnectorAccountRecipients.AsNoTracking()
            .Where(recipient => !recipient.IsDeleted && recipient.Status == "Active")
            .Select(recipient => new { recipient.PersonId, recipient.AccountTechnicalConnectionId,
                recipient.BusinessApplicationConnectorId })
            .ToArrayAsync();

        var expected = new HashSet<(long PersonId, long ConnectionId, long BindingId)>();
        var calculationService = new EffectiveAccessCalculationService(fixture.Db);
        var recipientService = new ApplicationConnectorAccountRecipientAccessService(fixture.Db,
            calculationService, new AccessGovernancePolicyService(fixture.Db), new NullAuditWriter());
        foreach (var personAccounts in accounts.GroupBy(x => x.PersonId))
        {
            var calculation = await calculationService.CalculateAsync(personAccounts.Key, DateTimeOffset.UtcNow);
            Assert.NotNull(calculation);
            var expectedApplications = calculation.Roles.Concat(calculation.Permissions)
                .Where(x => x.BusinessApplicationId.HasValue && x.ExpectedOrigins.Count > 0)
                .Select(x => x.BusinessApplicationId!.Value).ToHashSet();
            foreach (var account in personAccounts)
            foreach (var link in links.Where(x => x.AccountId == account.Id))
            foreach (var binding in bindings.Where(x => x.ConnectorId == link.ConnectorId
                && x.TechnicalConnectionId == link.TechnicalConnectionId
                && expectedApplications.Contains(x.BusinessApplicationId)))
            {
                if (await recipientService.HasExpectedRecipientAccessAsync(calculation,
                    binding.BusinessApplicationId, account.TechnicalPlatformId, link.ConnectorId, account.Id))
                    expected.Add((account.PersonId, link.Id, binding.Id));
            }
        }
        var manualRoutes = await (from assignment in fixture.Db.AccountTechnicalPermissionAssignments.AsNoTracking()
            join source in fixture.Db.AccountTechnicalPermissionAssignmentSources.AsNoTracking()
                on assignment.Id equals source.AccountTechnicalPermissionAssignmentId
            join permission in fixture.Db.TechnicalPermissions.AsNoTracking()
                on assignment.TechnicalPermissionId equals permission.Id
            where !assignment.IsDeleted && !source.IsDeleted && !permission.IsDeleted
                && assignment.DesiredState == TechnicalAccessAssignmentStates.Present
                && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                && source.SourceType == TechnicalAccessAssignmentSourceTypes.Manual
                && source.Status == TechnicalAccessAssignmentSourceStatuses.Active
            select new { assignment.AccountId, permission.BusinessApplicationId, permission.ConnectorId })
            .Distinct().ToArrayAsync();
        foreach (var manual in manualRoutes)
        foreach (var account in accounts.Where(x => x.Id == manual.AccountId))
        foreach (var link in links.Where(x => x.AccountId == account.Id && x.ConnectorId == manual.ConnectorId))
        foreach (var binding in bindings.Where(x => x.BusinessApplicationId == manual.BusinessApplicationId
            && x.ConnectorId == link.ConnectorId && x.TechnicalConnectionId == link.TechnicalConnectionId))
            expected.Add((account.PersonId, link.Id, binding.Id));

        var actual = recipients.Select(recipient => (recipient.PersonId,
            recipient.AccountTechnicalConnectionId, recipient.BusinessApplicationConnectorId)).ToArray();
        Assert.Equal(expected.Count, actual.Length);
        Assert.True(expected.SetEquals(actual), "Cada Cuenta debe tener exactamente los receptores justificados por su acceso físico esperado.");
    }

    [Fact]
    public async Task InitialRecipientsFollowExpectedAccessForEveryPersonAndAccount()
    {
        await using var fixture = await TestFixture.CreateAsync();
        await fixture.TestData.LoadAsync("Validar receptores iniciales según el modelo de todas las Personas");
        await AssertAccountsHaveOnlyExpectedRecipientsAsync(fixture);
        var db = fixture.Db;
        var account = await db.Accounts.SingleAsync(x => x.Username == "jacosta_pr1"
            && x.TechnicalPlatform!.Code == "PLAT_WINDOWS_AD");
        var service = new ApplicationConnectorAccountRecipientAccessService(db,
            new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), new NullAuditWriter());
        var response = await service.GetByInternalIdAsync(account.PersonId!.Value);
        var workspace = Assert.IsType<ApplicationConnectorAccountRecipientAccessWorkspace>(response.Value);
        var items = workspace.Items.Where(x => x.AccountId == account.PublicId).ToArray();
        Assert.Equal(10, items.Length);
        Assert.Equal(new[] { "452-Intranet", "570-TM", "629-Tarjetas Web", "707-Caratulas Legajos Web", "715-PosicionConsolidada", "754-MERCAP-Unitrade Web Sucursales",
            "760-Débito Directo", "811-Workplace", "AD Empresarial", "Internet" },
            items.Select(x => x.ApplicationName).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        var permissions = items.SelectMany(x => x.Access).ToArray();
        Assert.Equal(13, permissions.Length);
        Assert.All(permissions, x => { Assert.True(x.Expected); Assert.False(x.Observed); });
        Assert.Equal(new[] { "AD - 452_Intranet", "AD - 629_TarjetasWeb", "AD - 707_CaratulasLegajosWeb", "AD - 715_PosicionConsolidada", "AD - 754SUC_reportes", "AD - 760_Debito_Directo",
            "AD - 811_Workplace_ADSync", "AD - GrupoGenerico1", "AD - GrupoGenerico2", "AD - Navegacion_Estandar",
            "AD - SUCURSAL_4", "AD - TRNL_PTCAJE", "AD - TRNN_PTCAJE" },
            permissions.Select(x => x.Code).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.True(await db.ApplicationConnectorAccountRecipients.Select(x => x.PersonId).Distinct().CountAsync() > 13,
            "El escenario debe conservar receptores fuera de las trece Personas AD documentadas.");
    }
}
