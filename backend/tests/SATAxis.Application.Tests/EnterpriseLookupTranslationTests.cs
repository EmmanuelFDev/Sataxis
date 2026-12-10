using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Lookups;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class EnterpriseLookupTranslationTests
{
    [Theory]
    [InlineData("Ana María López", "López Ana María")]
    [InlineData("Ana María López", "Ana María López")]
    [InlineData("Ana María López", "López")]
    [InlineData("Ana María López", "Maria")]
    public void InMemoryPersonNameSearchFindsBothOrdersAndIgnoresAccents(string name, string search)
    {
        Assert.True(PersonNameSearch.ContainsEitherOrder(name, search));
    }

    [Theory]
    [InlineData("Ana López")]
    [InlineData("López Ana")]
    [InlineData("Ana")]
    [InlineData("López")]
    public async Task PersonAndAccountLookupsFindBothNameOrders(string search)
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"person-account-lookup-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SataxisDbContext(options);
        var person = new Person { FirstName = "Ana", LastName = "López", EmployeeNumber = "1001" };
        db.Persons.Add(person);
        await db.SaveChangesAsync();
        db.Accounts.Add(new Account { PersonId = person.Id, TechnicalPlatformId = 1, Username = "alopez" });
        await db.SaveChangesAsync();

        var service = new EnterpriseLookupService(db);
        Assert.Single((await service.SearchByInternalIdsAsync("persons", search, 1, 20)).Items);
        Assert.Single((await service.SearchByInternalIdsAsync("accounts", search, 1, 20)).Items);
        Assert.Single((await new CrudService<Account>(db, null!).ListAsync(
            new SATAxis.Application.Common.PagedRequest(1, 20, search, null, null, null))).Items);
    }

    [Fact]
    public async Task CompanyCatalogCanBeSearchedByCertificationScope()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"company-lookup-{Guid.NewGuid():N}")
            .Options;
        await using var db = new SataxisDbContext(options);
        db.Companies.Add(new Company
        {
            Code = "COMP-NOVA",
            Name = "Nova",
            LegalName = "Nova SA",
            Description = "Empresa de prueba"
        });
        await db.SaveChangesAsync();

        var result = await new EnterpriseLookupService(db).SearchByInternalIdsAsync("companies", "Nova", 1, 30);

        var company = Assert.Single(result.Items);
        Assert.Equal("COMP-NOVA", company.Code);
        Assert.Equal("Company", company.Kind);
    }

    [Fact]
    public void PersonSearchWithFormalAssignmentFieldsTranslatesToSqlServer()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisEnterpriseLookupTranslation;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;

        using var db = new SataxisDbContext(options);
        var service = new EnterpriseLookupService(db);
        var method = typeof(EnterpriseLookupService).GetMethod(
            "PersonQuery",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        Assert.NotNull(method);
        var query = Assert.IsAssignableFrom<IQueryable<EnterpriseLookupItem>>(
            method!.Invoke(service, new object[] { "responsable", Array.Empty<long>(), true }));

        var sql = query.ToQueryString();

        Assert.Contains("LEFT JOIN", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("PersonOrganizationalAssignment", sql, StringComparison.Ordinal);
        Assert.Contains("COLLATE Modern_Spanish_100_CI_AI", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OrganizationUnitPosition", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void AccountListPersonNameSearchTranslatesToSqlServer()
    {
        using var db = CreateDbContext();
        var method = typeof(CrudService<Account>).GetMethod(
            "BuildSearchPredicate",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(method);
        var predicate = Assert.IsAssignableFrom<System.Linq.Expressions.Expression<Func<Account, bool>>>(
            method!.Invoke(null, new object[] { "López Ana" }));

        var sql = db.Accounts.Where(predicate).ToQueryString();
        Assert.Contains("JOIN", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("COLLATE Modern_Spanish_100_CI_AI", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FirstName", sql, StringComparison.Ordinal);
        Assert.Contains("LastName", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void PersonListNameSearchUsesAccentInsensitiveSpanishCollation()
    {
        using var db = CreateDbContext();
        var method = typeof(CrudService<Person>).GetMethod(
            "BuildSearchPredicate",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(method);
        var predicate = Assert.IsAssignableFrom<System.Linq.Expressions.Expression<Func<Person, bool>>>(
            method!.Invoke(null, new object[] { "ana benitez" }));

        var sql = db.Persons.Where(predicate).ToQueryString();
        Assert.Contains("COLLATE Modern_Spanish_100_CI_AI", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FirstName", sql, StringComparison.Ordinal);
        Assert.Contains("LastName", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplicationSearchCanBeFilteredByTechnicalPlatform()
    {
        using var db = CreateDbContext();
        var service = new EnterpriseLookupService(db);
        var method = typeof(EnterpriseLookupService).GetMethod(
            "ApplicationQuery",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        Assert.NotNull(method);
        var query = Assert.IsAssignableFrom<IQueryable<EnterpriseLookupItem>>(
            method!.Invoke(service, new object?[] { string.Empty, Array.Empty<long>(), 42L, true }));

        var sql = query.ToQueryString();

        Assert.Contains("BusinessApplicationConnector", sql, StringComparison.Ordinal);
        Assert.Contains("TechnicalPlatformId", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectorSearchCanBeFilteredByTechnicalPlatformAndApplication()
    {
        using var db = CreateDbContext();
        var service = new EnterpriseLookupService(db);
        var method = typeof(EnterpriseLookupService).GetMethod(
            "ConnectorQuery",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        Assert.NotNull(method);
        var query = Assert.IsAssignableFrom<IQueryable<EnterpriseLookupItem>>(
            method!.Invoke(service, new object?[] { string.Empty, Array.Empty<long>(), 42L, 84L, true }));

        var sql = query.ToQueryString();

        Assert.Contains("BusinessApplicationConnector", sql, StringComparison.Ordinal);
        Assert.Contains("TechnicalPlatformId", sql, StringComparison.Ordinal);
        Assert.Contains("BusinessApplicationId", sql, StringComparison.Ordinal);
    }

    private static SataxisDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=SATAxisEnterpriseLookupTranslation;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        return new SataxisDbContext(options);
    }
}
