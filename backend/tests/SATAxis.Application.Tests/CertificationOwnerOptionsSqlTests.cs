using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationOwnerOptionsSqlTests
{
    private const string Prefix = "SATAxisCertOwnerTest_";

    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task EligibleOwnersHaveOneActiveSysUserAndAnActivePerson()
    {
        var databaseName = Prefix + Guid.NewGuid().ToString("N");
        var created = false;
        try
        {
            await ExecuteMasterAsync(databaseName, $"CREATE DATABASE [{databaseName}]");
            created = true;
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(ConnectionString(databaseName), sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;

            Guid eligibleId;
            Guid eligibleSpanishId;
            Guid actorId;
            await using (var setup = new SataxisDbContext(options))
            {
                var lifecycle = new DatabaseLifecycleService(setup, null!, new ConfigurationBuilder().Build(),
                    NullLogger<DatabaseLifecycleService>.Instance);
                await lifecycle.EnsureSchemaAsync();

                var eligible = Person("CERT-OWNER-1", "Ana", "Activa", "Active");
                var eligibleSpanish = Person("CERT-OWNER-2", "Beatriz", "Vigente", "Activo");
                var withoutUser = Person("CERT-OWNER-3", "Carlos", "SinUsuario", "Active");
                var withInactiveUser = Person("CERT-OWNER-4", "Diego", "UsuarioInactivo", "Active");
                var inactivePerson = Person("CERT-OWNER-5", "Elena", "Inactiva", "Inactive");
                var company = new Company { Code = "CERT-OWNER", Name = "Empresa de prueba" };
                setup.Companies.Add(company);
                await setup.SaveChangesAsync();
                var people = new[] { eligible, eligibleSpanish, withoutUser, withInactiveUser, inactivePerson };
                foreach (var person in people) person.CompanyId = company.Id;
                setup.Persons.AddRange(people);
                await setup.SaveChangesAsync();

                eligibleId = eligible.PublicId;
                eligibleSpanishId = eligibleSpanish.PublicId;
                var account = User("cert-owner-1", eligible.Id, true);
                setup.SysUsers.AddRange(
                    account,
                    User("cert-owner-2", eligibleSpanish.Id, true),
                    User("cert-owner-4", withInactiveUser.Id, false),
                    User("cert-owner-5", inactivePerson.Id, true));
                await setup.AssignInitialRoleAsync(account, SysRoleCodes.IamAdministrator);
                actorId = account.PublicId;
            }

            await using var verification = new SataxisDbContext(options);
            var service = new CertificationCampaignApplicationService(
                verification, null!, null!, null!, null!, new Actor(actorId, [SysRoleCodes.IamAdministrator]));
            var owners = await service.ListEligibleOwnersAsync();

            Assert.Equal(new[] { eligibleId, eligibleSpanishId }, owners.Select(owner => owner.Id));
            Assert.Equal("Ana Activa", owners[0].Name);
            Assert.Equal("ana.activa@example.invalid", owners[0].SecondaryText);
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(ConnectionString(databaseName));
                SqlConnection.ClearPool(pool);
                await ExecuteMasterAsync(databaseName,
                    $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
            }
        }
    }

    [Theory]
    [InlineData("R1", 2, UseCaseHttpStatus.Forbidden)]
    [InlineData(SysRoleCodes.AreaManager, 2, null)]
    [InlineData(SysRoleCodes.IamAdministrator, 3, null)]
    public async Task CampaignOwnerSelectionAndAssignmentAllowAnotherPersonInTheSameCompany(
        string role, int expected, UseCaseHttpStatus? expectedManageError)
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new SataxisDbContext(options);
        var firstCompany = new Company { Code = "PRIMERA", Name = "Primera" };
        var otherCompany = new Company { Code = "OTRA", Name = "Otra" };
        db.AddRange(firstCompany, otherCompany);
        await db.SaveChangesAsync();

        var requester = Person("CERT-A", "Juan", "Ejemplo", "Active");
        var peer = Person("CERT-B", "Ana", "Ejemplo", "Active");
        var outsider = Person("CERT-C", "Elena", "Externa", "Active");
        var withoutCompany = Person("CERT-D", "Otra", "Identidad", "Active");
        requester.CompanyId = peer.CompanyId = firstCompany.Id;
        outsider.CompanyId = otherCompany.Id;
        db.AddRange(requester, peer, outsider, withoutCompany);
        await db.SaveChangesAsync();
        var account = User("cert-a", requester.Id, true);
        db.AddRange(account, User("cert-b", peer.Id, true), User("cert-c", outsider.Id, true),
            User("cert-d", withoutCompany.Id, true));
        await db.SaveChangesAsync();

        await db.AssignInitialRoleAsync(account, role);
        var actor = new Actor(account.PublicId, [role]);
        var permissions = new ResourcePermissionEvaluator(db, actor);
        var service = new CertificationCampaignApplicationService(db, null!, null!, null!, null!, actor);
        var owners = await service.ListEligibleOwnersAsync();

        Assert.Equal(expected, owners.Count);
        Assert.Contains(owners, owner => owner.Id == requester.PublicId);
        Assert.Contains(owners, owner => owner.Id == peer.PublicId);
        Assert.Equal(expected == 3, owners.Any(owner => owner.Id == outsider.PublicId));
        Assert.DoesNotContain(owners, owner => owner.Id == withoutCompany.PublicId);

        var session = new EfApplicationDataSession(db);
        var actorResolver = new CertificationWorkbenchCurrentActorResolver(session, actor);
        var ownerService = new CertificationWorkbenchCampaignOwnerService(session, actor, actorResolver, permissions: permissions);
        var sameCompanyScope = new ScopeResult("Alcance de prueba", [peer.Id], [], [], [], [], [], [], [], [], [], []);
        var peerOwnership = await ownerService.ResolveCampaignOwnershipAsync(
            JsonSerializer.SerializeToElement(new { ownerPersonId = peer.PublicId }), sameCompanyScope, default);
        Assert.Null(peerOwnership.Error);
        Assert.Equal(peer.Id, peerOwnership.OwnerPersonId);

        var otherCompanyScope = sameCompanyScope with { PersonIds = [outsider.Id] };
        var outsideOwnership = await ownerService.ResolveCampaignOwnershipAsync(
            JsonSerializer.SerializeToElement(new { ownerPersonId = outsider.PublicId }), otherCompanyScope, default);
        Assert.Equal(expected == 3 ? null : (UseCaseHttpStatus?)UseCaseHttpStatus.Forbidden, outsideOwnership.Error?.Status);

        var accessService = new CertificationWorkbenchCampaignAccessService(session, actor, actorResolver, permissions: permissions);
        var access = await accessService.ValidateManageAccessAsync(new CertificationCampaign
        {
            Id = 1,
            OwnerPersonId = peer.Id,
            CompanyId = firstCompany.Id
        }, default);
        Assert.Equal(expectedManageError, access?.Status);
    }

    private sealed record Actor(Guid? SysUserPublicId, IReadOnlyList<string> Roles) : ICurrentSysUserService
    {
        public long? SysUserId => null;
        public string Username => "cert-a";
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba";
        public string CorrelationId => "Prueba";
        public string RequestPath => "/prueba";
        public string HttpMethod => "GET";
    }

    private static Person Person(string number, string firstName, string lastName, string status) => new()
    {
        EmployeeNumber = number,
        FirstName = firstName,
        LastName = lastName,
        Email = $"{firstName.ToLowerInvariant()}.{lastName.ToLowerInvariant()}@example.invalid",
        EmploymentStatus = status
    };

    private static SysUser User(string username, long personId, bool active) => new()
    {
        Username = username,
        DisplayName = username,
        Email = $"{username}@example.invalid",
        PersonId = personId,
        IsActive = active
    };

    private static string ConnectionString(string databaseName) => new SqlConnectionStringBuilder
    {
        DataSource = "localhost", InitialCatalog = databaseName, IntegratedSecurity = true,
        Encrypt = false, ConnectTimeout = 10
    }.ConnectionString;

    private static async Task ExecuteMasterAsync(string databaseName, string sql)
    {
        if (!databaseName.StartsWith(Prefix, StringComparison.Ordinal)
            || !Guid.TryParseExact(databaseName[Prefix.Length..], "N", out _))
        {
            throw new InvalidOperationException("La prueba sólo puede operar sobre su base temporal identificada.");
        }
        await using var connection = new SqlConnection(ConnectionString("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }
}
