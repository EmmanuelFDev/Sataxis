using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SqlAccountPolicyCaptureTests
{
    [Fact]
    public async Task SqlOwnersComeFromTheConnectorNamePolicyAndAmbiguityIsNotAttributed()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"sql-account-policy-{Guid.NewGuid():N}").Options;
        await using var db = new SataxisDbContext(options);
        var people = new[]
        {
            new Person { EmployeeNumber = "001", FirstName = "Ana", LastName = "Lopez", Email = "first@example.test" },
            new Person { EmployeeNumber = "002", FirstName = "Alicia", LastName = "Lopez", Email = "second@example.test" },
            new Person { EmployeeNumber = "003", FirstName = "Bruno", LastName = "Gomez", Email = "other@example.test" }
        };
        db.Persons.AddRange(people);
        await db.SaveChangesAsync();
        var connector = new Connector { PublicId = Guid.NewGuid() };
        var service = CreateService(db, "{{Left(FirstName, 1)}}{{LastName}}sql");
        var observations = new[]
        {
            Observation("alopezsql"), Observation("bgomezsql"), Observation("sincoincidencia")
        };

        var owners = await service.ResolveSqlAccountOwnersAsync(connector, observations, people, default);

        Assert.Single(owners);
        Assert.Same(people[2], owners["bgomezsql"]);
        Assert.False(owners.ContainsKey("alopezsql"));
        Assert.False(owners.ContainsKey("sincoincidencia"));
    }

    [Fact]
    public async Task SqlPolicyCannotUseEmployeeNumber()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"sql-account-policy-{Guid.NewGuid():N}").Options;
        await using var db = new SataxisDbContext(options);
        var service = CreateService(db, "{{EmployeeNumber}}");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ResolveSqlAccountOwnersAsync(
            new Connector { PublicId = Guid.NewGuid() }, [Observation("001")], [], default));
        Assert.Contains("EmployeeNumber", error.Message);
    }

    private static ExternalSqlAccessObservation Observation(string name)
        => new(name, "COMERCIAL", "LEER", "observado") { ExternalAccountId = name };

    private static ConnectorCaptureService CreateService(SataxisDbContext db, string expression)
        => new(db, null!, null!, null!, NullLogger<ConnectorCaptureService>.Instance,
            accountPolicies: new PolicyService(expression),
            accountComparison: new AccountDiscoveryComparisonService(typeof(SATAxis.Worker.ExecutionQueueWorker).Assembly.Location));

    private sealed class PolicyService(string expression) : IAccountPolicyService
    {
        public Task<AccountPolicyView> ReadAsync(Guid? connectorId, CancellationToken cancellationToken = default)
        {
            var policy = new AccountNamePolicy(expression);
            var variables = AccountNamePolicyTemplate.Parse(policy).RequiredVariables;
            return Task.FromResult(new AccountPolicyView(connectorId, "Custom", "Custom", policy, "test", variables, ""));
        }

        public Task<AccountPolicyPreview> PreviewAsync(AccountPolicyPreviewRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
