using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [Theory]
    [InlineData("default")]
    [InlineData("Demo")]
    public async Task CashierTestAccountsMustHaveARecipientOrAnExpectedAccessReason(string setIdentifier)
    {
        await using var fixture = await TestFixture.CreateAsync(includeDemo: true);
        await fixture.TestData.LoadAsync("Verificar las Cuentas necesarias de Cajeros", setIdentifier: setIdentifier);
        fixture.Db.ChangeTracker.Clear();
        Assert.Equal(517, await fixture.Db.Accounts.CountAsync());
        var removedNames = new[] { "afernandezsql_pr1", "amartinezsql_pr1", "avegasql_pr1", "cfernandezsql_pr1", "cmartinez02sql_pr1", "cromerosql_pr1", "cvegasql_pr1", "dcastrosql_pr1", "dmartinezsql_pr1", "dvegasql_pr1", "fromerosql_pr1", "gfernandezsql_pr1", "gromerosql_pr1", "iacostasql_pr1", "ialvarezsql_pr1", "irojassql_pr1", "jfernandez02sql_pr1", "jfernandezsql_pr1", "jmartinezsql_pr1", "lalvarez02sql_pr1", "lcastrosql_pr1", "lmendezsql_pr1", "lrojas02sql_pr1", "lvegasql_pr1", "malvarez02sql_pr1", "malvarezsql_pr1", "mrojas02sql_pr1", "mrojassql_pr1", "msuarez02sql_pr1", "nsuarezsql_pr1", "ntorressql_pr1", "pfernandezsql_pr1", "pmartinezsql_pr1", "promerosql_pr1", "sacostasql_pr1", "salvarezsql_pr1", "sgarciasql_pr1", "sherrerasql_pr1", "ssuarezsql_pr1", "tacostasql_pr1", "trojassql_pr1", "vacostasql_pr1", "valvarezsql_pr1", "vherrerasql_pr1", "vrojas2sql_pr1", "vsuarezsql_pr1" };
        if (setIdentifier == "Demo") removedNames = removedNames.Select(name => name[..^4]).ToArray();
        Assert.False(await fixture.Db.Accounts.AnyAsync(account => removedNames.Contains(account.Username)));
        var when = DateTimeOffset.UtcNow;
        var cashiers = await fixture.Db.PersonOrganizationalAssignments
            .Where(assignment => assignment.IsPrimary && assignment.OrganizationUnitPosition!.Position!.Code == "POS_CAJERO"
                && assignment.ValidFrom <= when && (assignment.ValidTo == null || assignment.ValidTo > when))
            .Select(assignment => new { assignment.PersonId, Identity = assignment.Person!.FullName,
                Position = assignment.OrganizationUnitPosition!.Position!.Name }).ToArrayAsync();
        Assert.NotEmpty(cashiers);
        var orphaned = new List<object>();
        var calculations = new EffectiveAccessCalculationService(fixture.Db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(fixture.Db, calculations,
            new AccessGovernancePolicyService(fixture.Db), new NullAuditWriter());
        foreach (var person in cashiers)
        {
            var expected = (await calculations.CalculateAsync(person.PersonId, when))!;
            var accounts = await fixture.Db.Accounts.Where(account => account.PersonId == person.PersonId && !account.IsMainAccount
                && !fixture.Db.ApplicationConnectorAccountRecipients.Any(link => link.AccountTechnicalConnection.AccountId == account.Id))
                .ToArrayAsync();
            foreach (var account in accounts)
            {
                var identities = await fixture.Db.AccountTechnicalConnections.Where(identity => identity.AccountId == account.Id).ToArrayAsync();
                var hasExpected = false;
                foreach (var identity in identities)
                {
                    var applications = await fixture.Db.BusinessApplicationConnectors.Where(target => target.ConnectorId == identity.ConnectorId)
                        .Select(target => target.BusinessApplicationId).ToArrayAsync();
                    foreach (var application in applications)
                        hasExpected |= await recipients.HasExpectedRecipientAccessAsync(expected, application, account.TechnicalPlatformId,
                            identity.ConnectorId, account.Id, default);
                }
                if (!hasExpected) orphaned.Add(new { Set = setIdentifier, person.Identity, person.Position, Account = account.Username });
            }
        }
        Assert.True(orphaned.Count == 0, "Cuentas sin necesidad esperada: " + JsonSerializer.Serialize(orphaned));
    }
}
