using SATAxis.Application.AccountDiscovery;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Services;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using System.Text.Json;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapAccountInventoryTests
{
    private static SapRoleClient Client() => new(SapRoleClientTests.AdapterPath, Path.GetTempPath());

    [Fact]
    public async Task CompleteInventoryIncludesAccountsWithoutRolesAndKeepsTheClientInItsNaturalKey()
    {
        var configuration = SapRoleClientTests.Configuration();
        var identities = new List<EnumeratedAccountIdentity>();
        var reader = new SapAccountIdentityReader(Client());
        await foreach (var identity in reader.EnumerateAsync(configuration, default)) identities.Add(identity);
        Assert.Equal(["001:JPEREZ", "001:SIN_ROLES", "001:SERVICIO"], identities.Select(x => x.ExternalId));
        Assert.All(identities, identity =>
        {
            Assert.Contains("\"identityKind\":\"NaturalKey\"", identity.ContinuityEvidenceJson);
            Assert.Contains("\"accountRecreationDetected\":false", identity.ContinuityEvidenceJson);
            Assert.DoesNotContain(configuration["password"], identity.ContinuityEvidenceJson);
        });
        Assert.True(await reader.VerifyAsync(configuration, identities[0], default));
        Assert.False(await reader.VerifyAsync(configuration, identities[0] with { ExternalId = "000:JPEREZ" }, default));
        Assert.False(await reader.VerifyAsync(configuration, identities[0] with { Name = "jperez" }, default));
    }

    [Theory]
    [InlineData("inventorypartial")]
    [InlineData("inventoryduplicate")]
    [InlineData("inventorycase")]
    [InlineData("inventoryspace")]
    [InlineData("inventorynull")]
    [InlineData("inventorylong")]
    [InlineData("inventorycontrol")]
    [InlineData("inventoryoverflow")]
    [InlineData("inventorymixed")]
    [InlineData("inventoryfailure")]
    [InlineData("warning")]
    public async Task InvalidInventoryPublishesNoIdentity(string mode)
    {
        var reader = new SapAccountIdentityReader(Client());
        var count = 0;
        await Assert.ThrowsAnyAsync<InvalidOperationException>(async () =>
        {
            await foreach (var identity in reader.EnumerateAsync(SapRoleClientTests.Configuration(mode), default)) count++;
        });
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task EmptyCompleteInventoryIsDifferentFromAnExceededLimit()
    {
        var empty = await Client().ReadAccountInventoryAsync(SapRoleClientTests.Configuration("inventoryempty"));
        Assert.True(empty.Success); Assert.True(empty.AccountInventoryComplete); Assert.Empty(empty.AccountNames!);
        var exceeded = await Client().ReadAccountInventoryAsync(SapRoleClientTests.Configuration("inventorylimit"));
        Assert.False(exceeded.Success); Assert.False(exceeded.AccountInventoryComplete);
        Assert.Null(exceeded.AccountNames); Assert.Equal("InventoryLimitExceeded", exceeded.ErrorCode);
    }

    [Theory]
    [InlineData("diagnosticfailure", "NOT_AUTHORIZED")]
    [InlineData("reject", "AuthenticationRejected")]
    [InlineData("wait", "Timeout")]
    public async Task FailedDiscoveryKeepsTheSanitizedSapDiagnosticThroughFrozenItems(string mode, string code)
    {
        var configuration = SapRoleClientTests.Configuration(mode);
        var client = mode == "wait" ? new SapRoleClient(SapRoleClientTests.AdapterPath, Path.GetTempPath(), TimeSpan.FromMilliseconds(500)) : Client();
        var reader = new SapAccountIdentityReader(client);
        var person = Guid.NewGuid();
        var pattern = AccountNamePolicyTemplate.Parse(new("{{FirstName}}"))
            .Bind(new Dictionary<string, string?> { ["FirstName"] = "JPEREZ" });
        var comparison = await new AccountDiscoveryComparisonService(typeof(SATAxis.Worker.ExecutionQueueWorker).Assembly.Location)
            .CompareAsync(reader.EnumerateAsync(configuration, default), [new(person, pattern, "1")], new HashSet<Guid> { person });
        Assert.False(comparison.EnumerationComplete);
        Assert.Equal(0, comparison.EnumeratedCount);
        Assert.Empty(comparison.Matches);
        Assert.NotNull(comparison.Diagnostic);
        Assert.Equal(code, Assert.Single(comparison.Diagnostic.Causes).NativeCode);
        Assert.Equal(comparison.Diagnostic.Causes[0].Message, comparison.Error);
        if (mode == "diagnosticfailure")
        {
            Assert.Equal("RFC_READ_TABLE", comparison.Diagnostic.Context.RfcName);
            Assert.Equal("USR02", comparison.Diagnostic.Context.TableName);
            Assert.Equal("Ejecutar RFC", comparison.Diagnostic.Context.Phase);
        }
        var coverage = new AccountDiscoveryCoverage(person, Guid.NewGuid(), [], "Incomplete", comparison.Error!, "Custom", 0, 0)
        { Diagnostic = comparison.Diagnostic };
        var frozenCoverage = JsonSerializer.Deserialize<AccountDiscoveryCoverage>(JsonSerializer.Serialize(coverage))!;
        var evaluation = new CertificationEvaluation("discovery", 1, null, 1, null, "AccountDiscovery", null,
            $"DISCOVERY_{coverage.ConnectorId:N}", "Descubrimiento", "NotEvaluable", false, false, "Medium", "",
            frozenCoverage.Message, [], [], EvaluationReasonCode: "AccountDiscoveryIncomplete")
        { Diagnostic = frozenCoverage.Diagnostic };
        var item = Assert.Single(CertificationItemBuilder.Build(1, new CertificationCampaignRun { Id = 1 }, [evaluation], DateTimeOffset.UtcNow));
        var restored = CertificationEvaluationProjector.Project(item);
        var incident = Assert.Single(CertificationPersonIncidentProjector.Project([restored]));
        Assert.Equal(code, Assert.Single(incident.Diagnostic!.Causes).NativeCode);
        Assert.Equal(comparison.Diagnostic.Id, incident.Diagnostic.Id);
        var json = JsonSerializer.Serialize(incident);
        Assert.DoesNotContain(configuration["password"], json);
        Assert.DoesNotContain(configuration["username"], json);
    }

    [Fact]
    public async Task EnumerationDoesNotSubstituteTheVerificationBeforeAttributingAnAccount()
    {
        var reader = new SapAccountIdentityReader(Client());
        var configuration = SapRoleClientTests.Configuration("inventoryverifyfailure");
        var identities = new List<EnumeratedAccountIdentity>();
        await foreach (var identity in reader.EnumerateAsync(configuration, default)) identities.Add(identity);
        Assert.NotEmpty(identities);
        Assert.False(await reader.VerifyAsync(configuration, identities[0], default));
    }

    [Fact]
    public async Task OtherOperationsCannotClaimInventoryCoverage()
    {
        var response = await Client().ReadUserRolesAsync(SapRoleClientTests.Configuration("inventoryleak"), "JPEREZ");
        Assert.False(response.Success); Assert.Equal("InvalidResponse", response.ErrorCode);
        Assert.Null(response.AccountNames); Assert.False(response.AccountInventoryComplete);
    }

    [Fact]
    public async Task InventoryHonorsCancellationBeforePublishingNames()
    {
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        var reader = new SapAccountIdentityReader(Client());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var identity in reader.EnumerateAsync(SapRoleClientTests.Configuration(), cancellation.Token))
                Assert.Fail("No debe publicar identidades después de cancelar.");
        });
    }
}
