using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;

namespace SATAxis.Application.Tests;

public sealed class AccountDiscoveryScopeTests
{
    [Fact]
    public async Task SapConfigurationFailureKeepsItsDiagnosticBeforeAnyRfcIsSent()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options;
        await using var db = new SataxisDbContext(options);
        var connection = new TechnicalConnection { Type = "SapRoles", ConfigurationJson = JsonSerializer.Serialize(new
        {
            host = "servidor-ficticio", systemNumber = "00", client = "", language = "ES",
            username = "usuario-tecnico-ficticio", password = "secreto-ficticio"
        }) };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { TechnicalConnectionId = connection.Id };
        db.Add(connector); await db.SaveChangesAsync();
        var services = new ServiceCollection(); services.AddScoped(_ => new SataxisDbContext(options));
        using var provider = services.BuildServiceProvider();
        var directory = Path.Combine(Path.GetTempPath(), "SATAxisDiscoveryConfigurationDiagnostic_" + Guid.NewGuid().ToString("N"));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["SATAxis:Logging:ExternalErrorsDirectory"] = directory }).Build();
        var errors = new ExternalOperationErrorDiagnostics(provider.GetRequiredService<IServiceScopeFactory>(),
            PartialUpdateSqlFixture.CurrentUser(), config, NullLogger<ExternalOperationErrorDiagnostics>.Instance);
        try
        {
            var reader = new AccountDiscoverySourceReader(db, null!, errors);
            var source = await reader.LoadAsync(connector.Id, default);
            var person = Guid.NewGuid();
            var pattern = AccountNamePolicyTemplate.Parse(new("{{FirstName}}"))
                .Bind(new Dictionary<string, string?> { ["FirstName"] = "prueba" });
            var result = await new AccountDiscoveryComparisonService(typeof(SATAxis.Worker.ExecutionQueueWorker).Assembly.Location)
                .CompareAsync(reader.EnumerateAsync(source, default), [new(person, pattern, "1")], new HashSet<Guid> { person });
            Assert.False(result.EnumerationComplete);
            Assert.Empty(result.Matches);
            Assert.NotNull(result.Diagnostic);
            Assert.Equal("SapRoles", result.Diagnostic.Context.Provider);
            Assert.Equal(connector.PublicId, result.Diagnostic.Context.ConnectorId);
            Assert.Empty(result.Diagnostic.Context.RfcName);
            Assert.Contains(result.Diagnostic.Causes, cause => cause.Type == typeof(ArgumentException).FullName);
            var json = JsonSerializer.Serialize(result.Diagnostic);
            Assert.DoesNotContain("secreto-ficticio", json);
            Assert.DoesNotContain("usuario-tecnico-ficticio", json);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData("PowerShell")]
    [InlineData("CommandLine")]
    [InlineData("AS400Adapter")]
    [InlineData("BantotalAdapter")]
    public async Task UnsupportedEnumerationRemainsExplicitlyIncompleteAndDoesNotInventAccounts(string type)
    {
        // InMemory sólo prepara el grafo del lector; no se comprueban restricciones ni transacciones.
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
        var connection = new TechnicalConnection { Type = type };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { TechnicalConnectionId = connection.Id };
        db.Add(connector); await db.SaveChangesAsync();
        var reader = new AccountDiscoverySourceReader(db, null!);
        var source = await reader.LoadAsync(connector.Id, default);
        var person = Guid.NewGuid();
        var pattern = AccountNamePolicyTemplate.Parse(new("{{FirstName}}"))
            .Bind(new Dictionary<string, string?> { ["FirstName"] = "prueba" });
        var result = await new AccountDiscoveryComparisonService(typeof(SATAxis.Worker.ExecutionQueueWorker).Assembly.Location)
            .CompareAsync(reader.EnumerateAsync(source, default), [new(person, pattern, "1")], new HashSet<Guid> { person });
        Assert.False(result.EnumerationComplete);
        Assert.Equal(0, result.EnumeratedCount);
        Assert.Empty(result.Matches);
        Assert.Contains("no admite enumeración completa", result.Error);
    }

    [Theory]
    [InlineData("{\"accountIds\":[\"12345678-1111-2222-3333-123456789012\"]}", true)]
    [InlineData("{\"accounts\":[123]}", true)]
    [InlineData("{\"accountIds\":[]}", false)]
    [InlineData("{\"dimensions\":[{\"type\":\"Account\"}]}", true)]
    [InlineData("{\"sourceDimensions\":[{\"type\":\"Person\"}],\"accountIds\":[123]}", false)]
    [InlineData("{\"scopeDefinition\":{},\"accountIds\":[123]}", false)]
    [InlineData("{\"accountDiscoveryEnabled\":true,\"accountIds\":[123]}", false)]
    [InlineData("{\"personContexts\":[],\"accountSelectionExplicit\":false,\"accountIds\":[123]}", false)]
    [InlineData("{\"personContexts\":[],\"accountSelectionExplicit\":true,\"accountIds\":[123]}", true)]
    [InlineData("{\"accountSelectionExplicit\":false,\"accountIds\":[123]}", true)]
    public void OnlyAnExplicitAccountSelectionPreventsExpandingDiscovery(string scope, bool expected)
        => Assert.Equal(expected, CertificationCampaignApplicationService.ExplicitAccountScope(scope));
}
