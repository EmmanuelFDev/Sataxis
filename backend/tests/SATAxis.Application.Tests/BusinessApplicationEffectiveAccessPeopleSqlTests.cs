using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class BusinessApplicationEffectiveAccessPeopleSqlTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task EffectiveAccessReturnsOnlyPeopleReferencedByAccountsOnApplicationPlatforms()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        Guid applicationPublicId;
        Guid includedPublicId;
        await using (var db = fixture.CreateContext())
        {
            var included = new Person { EmployeeNumber = "APP-IN", FirstName = "María", LastName = "López", Email = "incluida@example.invalid" };
            var unrelated = new Person { EmployeeNumber = "APP-OUT", FirstName = "Otra", LastName = "Persona", Email = "ajena@example.invalid" };
            var platform = new TechnicalPlatform { Code = "APP-PLATFORM", Name = "Plataforma", Status = "Active" };
            var otherPlatform = new TechnicalPlatform { Code = "OTHER-PLATFORM", Name = "Otra plataforma", Status = "Active" };
            var application = new BusinessApplication { Code = "APP-PEOPLE", Name = "Aplicación", Status = "Active" };
            db.AddRange(included, unrelated, platform, otherPlatform, application);
            await db.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "CON", Name = "Conexión", TechnicalPlatformId = platform.Id };
            db.Add(connection);
            await db.SaveChangesAsync();
            var connector = new Connector { Code = "C", Name = "Conector", TechnicalConnectionId = connection.Id };
            db.Add(connector);
            await db.SaveChangesAsync();
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
            db.AddRange(
                new Account { PersonId = included.Id, TechnicalPlatformId = platform.Id, Username = "incluida", NormalizedUsername = "INCLUIDA" },
                new Account { PersonId = unrelated.Id, TechnicalPlatformId = otherPlatform.Id, Username = "ajena", NormalizedUsername = "AJENA" });
            await db.SaveChangesAsync();
            applicationPublicId = application.PublicId;
            includedPublicId = included.PublicId;
        }

        await using (var db = fixture.CreateContext())
        {
            var response = await new BusinessApplicationManagementService(db, PartialUpdateSqlFixture.Audit(db))
                .GetEffectiveAccessAsync(applicationPublicId);
            Assert.NotNull(response);
            var person = Assert.Single(response.Persons);
            Assert.Equal(includedPublicId, person.Id);
            Assert.Equal("María López", person.FullName);
            Assert.Equal(includedPublicId, Assert.Single(response.Accounts).PersonId);
        }
    }
}
