using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class DevelopmentDatabaseResetServiceTests
{
    [Fact]
    public void CompositeForeignKeyWithNullableMemberIsOptionalForResetOrdering()
    {
        using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options);

        var matrix = db.Model.FindEntityType(typeof(SecurityMatrix))!;
        var versionForeignKeys = matrix.GetForeignKeys()
            .Where(foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(SecurityMatrixVersion))
            .ToArray();

        Assert.NotEmpty(versionForeignKeys);
        Assert.All(versionForeignKeys, foreignKey =>
        {
            Assert.Contains(foreignKey.Properties, property => property.IsNullable);
            Assert.True(DevelopmentDatabaseResetService.IsOptionalForeignKey(foreignKey));
        });
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task ResetRemovesMainAccountWithoutViolatingItsCheckConstraint()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();

        await using (var db = fixture.CreateContext())
        {
            var person = new Person
            {
                EmployeeNumber = "RESET-1",
                FirstName = "Prueba",
                LastName = "Reset",
                Email = "reset@example.invalid",
            };
            var platform = new TechnicalPlatform { Code = "RESET", Name = "Plataforma reset" };
            db.AddRange(person, platform);
            await db.SaveChangesAsync();
            db.Accounts.Add(new Account
            {
                PersonId = person.Id,
                TechnicalPlatformId = platform.Id,
                Username = "reset-account",
                NormalizedUsername = "RESET-ACCOUNT",
                AccountType = "Named",
                IsMainAccount = true,
            });
            await db.SaveChangesAsync();
        }

        await using (var fixtureContext = fixture.CreateContext())
        {
            var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(fixtureContext.Database.GetConnectionString(), sql =>
                    sql.CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
                .Options);
            await using var resetContext = db;
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SATAxis:SeedPassword"] = "Reset-Prueba-Temporal-2026!",
            }).Build();
            var demo = DispatchProxy.Create<IDemoDataService, DemoDataProxy>();
            var service = new DevelopmentDatabaseResetService(
                db,
                demo,
                new Pbkdf2PasswordHasher(),
                configuration,
                NullLogger<DevelopmentDatabaseResetService>.Instance);

            await service.ResetDatabaseAsync(null);
        }

        await using (var verify = fixture.CreateContext())
        {
            Assert.Empty(await verify.Accounts.IgnoreQueryFilters().ToListAsync());
            var constraintState = await verify.Database.SqlQueryRaw<ConstraintState>("""
                SELECT CAST(is_disabled AS bit) AS IsDisabled, CAST(is_not_trusted AS bit) AS IsNotTrusted
                FROM sys.check_constraints
                WHERE name = 'CK_Account_MainPerson'
                """).SingleAsync();
            Assert.False(constraintState.IsDisabled);
            Assert.False(constraintState.IsNotTrusted);
        }
    }

    private class DemoDataProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == nameof(IDemoDataService.GetStatusAsync)
                ? Task.FromResult(new DemoDataStatusDto(false, false, "NotLoaded", 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0))
                : throw new InvalidOperationException($"Operación de demo inesperada: {targetMethod?.Name}.");
    }

    private sealed class ConstraintState
    {
        public bool IsDisabled { get; init; }
        public bool IsNotTrusted { get; init; }
    }
}
