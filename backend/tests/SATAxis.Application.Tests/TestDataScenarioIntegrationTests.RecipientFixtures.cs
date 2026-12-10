using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    private static async Task ConfigureAutomaticExistingAccountLinkingAsync(SataxisDbContext db)
    {
        var parameter = await db.SystemParameters.SingleOrDefaultAsync(x => x.Key == LogicalAccountRecipientPolicy.ExistingLinkKey);
        if (parameter is null)
            db.Add(Parameter(LogicalAccountRecipientPolicy.ExistingLinkKey, LogicalAccountRecipientPolicy.AutomaticLink));
        else
            parameter.Value = LogicalAccountRecipientPolicy.AutomaticLink;
        await db.SaveChangesAsync();
    }

    // Sólo prepara el receptor lógico. No inventa una identidad ni observación externa.
    private static async Task<ApplicationConnectorAccountRecipient> EnsureScenarioRecipientAsync(
        SataxisDbContext db, long accountId, long permissionId)
    {
        var permission = await db.TechnicalPermissions.AsNoTracking().SingleAsync(x => x.Id == permissionId);
        var relationshipId = await db.BusinessApplicationConnectors.Where(x =>
            x.ConnectorId == permission.ConnectorId && x.BusinessApplicationId == permission.BusinessApplicationId)
            .Select(x => x.Id).SingleAsync();
        var connectionId = await db.AccountTechnicalConnections.Where(x => x.AccountId == accountId && x.ConnectorId == permission.ConnectorId)
            .Select(x => x.Id).SingleAsync();
        var existing = await db.ApplicationConnectorAccountRecipients.SingleOrDefaultAsync(x =>
            x.AccountTechnicalConnectionId == connectionId && x.BusinessApplicationConnectorId == relationshipId);
        if (existing is not null) return existing;
        var personId = await db.Accounts.Where(x => x.Id == accountId).Select(x => x.PersonId).SingleAsync()
            ?? throw new InvalidOperationException("La Cuenta del fixture debe tener Persona.");
        var recipient = new ApplicationConnectorAccountRecipient
        {
            PersonId = personId, AccountTechnicalConnectionId = connectionId,
            BusinessApplicationConnectorId = relationshipId, Status = "Active"
        };
        db.Add(recipient);
        await db.SaveChangesAsync();
        return recipient;
    }

    // Copiar sólo la preparación lógica a una Persona y Cuenta propias del test.
    // Las trece Cuentas AD documentadas conservan sus observaciones e identidades.
    private static async Task<Account> CreateIsolatedDirectoryAccountAsync(SataxisDbContext db, string suffix)
    {
        var template = await db.Accounts.AsNoTracking().SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
        var owner = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == template.PersonId);
        var assignment = await db.PersonOrganizationalAssignments.AsNoTracking()
            .OperationallyEffectiveAt(db, DateTimeOffset.UtcNow).FirstAsync(x => x.PersonId == owner.Id);
        var person = new Person
        {
            EmployeeNumber = "QA-" + suffix, FirstName = "Persona", LastName = "Prueba " + suffix,
            EmploymentStatus = "Active", CompanyId = owner.CompanyId, CostCenterId = owner.CostCenterId
        };
        db.Add(person);
        await db.SaveChangesAsync();
        var account = new Account
        {
            PersonId = person.Id, TechnicalPlatformId = template.TechnicalPlatformId,
            Username = "qa-" + suffix, Domain = template.Domain, Source = "Fixture aislado", Status = "Active", AccountType = "Named"
        };
        db.Add(account);
        await db.SaveChangesAsync();
        var connections = await db.AccountTechnicalConnections.AsNoTracking().Where(x => x.AccountId == template.Id).ToArrayAsync();
        db.AddRange(connections.Select(x => new AccountTechnicalConnection
        {
            AccountId = account.Id, ConnectorId = x.ConnectorId, TechnicalConnectionId = x.TechnicalConnectionId,
            ExternalScope = x.ExternalScope
        }));
        db.Add(new PersonOrganizationalAssignment
        {
            PersonId = person.Id, OrganizationUnitPositionId = assignment.OrganizationUnitPositionId,
            IsPrimary = true, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await db.SaveChangesAsync();
        return account;
    }
}
