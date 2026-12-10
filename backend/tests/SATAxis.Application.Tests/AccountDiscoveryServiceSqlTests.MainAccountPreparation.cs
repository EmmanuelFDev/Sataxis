using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PrincipalPreparationIncludesOutsideOwnersBeforeFreezingWithoutCapturingTheirAccess()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedPrincipalPreparationAsync(fixture);
        await ChangeMaintenanceAddressAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var result = await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal("Complete", Assert.Single(result.Coverage).Status);
            Assert.Contains(seed.SelectedAccount, result.AccountIds);
            Assert.DoesNotContain(seed.OutsideAccount, result.AccountIds);
            Assert.Empty((await Service(db).RevalidateAsync(seed.Run, false)).InvalidAccountIds);
        }
        await using var verify = fixture.CreateContext();
        var execution = await verify.AccountDiscoveryExecutions.SingleAsync();
        var inputs = JsonSerializer.Deserialize<AccountDiscoveryPersonInput[]>(execution.PersonInputsJson)!;
        Assert.All(inputs, input => { Assert.Null(input.ErrorCode); Assert.True(input.MainAccount!.CanUse); });
        Assert.Equal(seed.OutsideEpoch, (await verify.Accounts.SingleAsync(x => x.Id == seed.OutsideAccount)).IdentityRevision);
        var outside = await verify.AccountTechnicalConnections.SingleAsync(x => x.AccountId == seed.OutsideAccount);
        Assert.NotEqual(seed.OldScope, outside.ExternalScope);
        Assert.Equal("Verified", outside.ResolutionStatus);
        Assert.Single(JsonNode.Parse(outside.ResolutionEvidenceJson)!["maintenanceHistory"]!.AsArray());
        Assert.Equal("Evidencia anterior", JsonNode.Parse(outside.ResolutionEvidenceJson)!["originalEvidenceMarker"]!.GetValue<string>());
        Assert.NotNull(JsonNode.Parse(outside.ResolutionEvidenceJson)!["mainAccountRevalidation"]);
        Assert.Equal(2, await verify.Accounts.CountAsync());
        Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PrincipalPreparationRetainsARenamedOutsideIdentityAsAnUncertainty()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedPrincipalPreparationAsync(fixture);
        await ChangeMaintenanceAddressAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE dbo.DiscoveryUsers SET Username=N'renombrada' WHERE Id=2;");
            var result = await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal("Incomplete", Assert.Single(result.Coverage).Status);
        }
        await using var verify = fixture.CreateContext();
        var outside = await verify.AccountTechnicalConnections.SingleAsync(x => x.AccountId == seed.OutsideAccount);
        Assert.Equal(seed.OldScope, outside.ExternalScope);
        Assert.Equal(seed.OutsideEpoch, (await verify.Accounts.SingleAsync(x => x.Id == seed.OutsideAccount)).IdentityRevision);
        Assert.Equal("Incomplete", (await verify.AccountDiscoveryObservations.SingleAsync()).Status);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PrincipalPreparationRejectsAnIdenticalSqlKeyFromAnotherPhysicalSource()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedPrincipalPreparationAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("SELECT * INTO dbo.OtherUsers FROM dbo.DiscoveryUsers;");
            var connector = await db.Connectors.SingleAsync();
            var config = JsonNode.Parse(connector.OperationalConfigurationJson)!; config["accountTable"] = "OtherUsers";
            connector.OperationalConfigurationJson = config.ToJsonString(); await db.SaveChangesAsync();
            Assert.Equal(0, await PrincipalRevalidator(db).RevalidateAsync(default));
        }
        await using var verify = fixture.CreateContext();
        Assert.All(await verify.AccountTechnicalConnections.ToArrayAsync(), link => Assert.Equal(seed.OldScope, link.ExternalScope));
        Assert.Equal(seed.OutsideEpoch, (await verify.Accounts.SingleAsync(x => x.Id == seed.OutsideAccount)).IdentityRevision);
        Assert.Empty(await verify.AccountDiscoveryExecutions.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PrincipalPreparationKeepsPendingSelectionBlockedAndPreservesOutsideCandidates()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedPrincipalPreparationAsync(fixture);
        await ChangeMaintenanceAddressAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var outside = await db.Accounts.SingleAsync(x => x.Id == seed.OutsideAccount);
            db.Add(new ExecutionQueueItem { EntityType = nameof(Account), EntityId = outside.Id,
                JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.UpdateAttributes,
                Status = ExecutionQueueStatuses.Queued,
                PayloadJson = JsonSerializer.Serialize(new { operationVariant = MainAccountService.OperationVariant }) });
            await db.SaveChangesAsync();
            var result = await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal("Incomplete", Assert.Single(result.Coverage).Status);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(seed.OldScope, (await verify.AccountTechnicalConnections.SingleAsync(x => x.AccountId == seed.OutsideAccount)).ExternalScope);
        var inputs = JsonSerializer.Deserialize<AccountDiscoveryPersonInput[]>((await verify.AccountDiscoveryExecutions.SingleAsync()).PersonInputsJson)!;
        Assert.Contains(inputs, input => input.ErrorCode == "PendingMainAccountChange");
        Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PrincipalPreparationDoesNotEraseAmbiguityInAnUnboundDiscoveryConnector()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedPrincipalPreparationAsync(fixture);
        long targetConnectorId;
        await using (var db = fixture.CreateContext())
        {
            var mainConnector = await db.Connectors.SingleAsync();
            var configuration = JsonNode.Parse(mainConnector.OperationalConfigurationJson)!;
            configuration["accountNamePolicyExpression"] = "{{Regex(\".*\")}}{{MainAccountName}}";
            var target = new Connector { Code = "OTHER-DISCOVERY", Name = "Otro destino",
                TechnicalConnectionId = mainConnector.TechnicalConnectionId, OperationalConfigurationJson = configuration.ToJsonString() };
            db.Add(target); await db.SaveChangesAsync(); targetConnectorId = target.Id;
            db.Add(new BusinessApplicationConnector { ConnectorId = target.Id, BusinessApplicationId = seed.Application });
            await db.SaveChangesAsync();
            // Dos principales distintas terminan en el mismo fragmento, sin vínculo en el destino.
            var selected = await db.Accounts.SingleAsync(x => x.Id == seed.SelectedAccount);
            var outside = await db.Accounts.SingleAsync(x => x.Id == seed.OutsideAccount);
            selected.Username = "persona"; outside.Username = "otra-persona";
            await db.Database.ExecuteSqlRawAsync("UPDATE dbo.DiscoveryUsers SET Username=CASE Id WHEN 1 THEN N'persona' WHEN 2 THEN N'otra-persona' ELSE Username END;");
            var selectedLink = await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == selected.Id);
            var outsideLink = await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == outside.Id);
            selectedLink.ObservedAccountName = selected.Username; outsideLink.ObservedAccountName = outside.Username;
            await db.SaveChangesAsync();
        }
        await ChangeMaintenanceAddressAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var result = await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [targetConnectorId] = [seed.Application] });
            Assert.Equal("Ambiguous", Assert.Single(result.Coverage).Status);
            Assert.Empty(result.AccountIds);
        }
        await using var verify = fixture.CreateContext();
        Assert.Contains(await verify.AccountDiscoveryObservations.ToArrayAsync(), observation =>
            observation.Status == "Ambiguous" && JsonSerializer.Deserialize<Guid[]>(observation.CandidatePersonIdsJson)!.Length == 2);
        Assert.False(await verify.AccountTechnicalConnections.AnyAsync(x => x.ConnectorId == targetConnectorId));
        Assert.Empty(await verify.AccountOwnershipResolutions.ToArrayAsync());
    }

    private static MainAccountIdentityRevalidationService PrincipalRevalidator(SataxisDbContext db) =>
        new(db, new AccountDiscoverySourceReader(db, new TestProtector()), PartialUpdateSqlFixture.Audit(db));

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PrincipalPreparationRejectsAnotherLocalOwnerEvenWhenItsIdentifierHasAnOlderScope()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedPrincipalPreparationAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var selected = await db.Accounts.SingleAsync(x => x.Id == seed.SelectedAccount);
            var outside = await db.Accounts.SingleAsync(x => x.Id == seed.OutsideAccount);
            var duplicate = new Account { PersonId = outside.PersonId, TechnicalPlatformId = selected.TechnicalPlatformId,
                Username = "duplicada" };
            db.Add(duplicate); await db.SaveChangesAsync();
            var link = await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == selected.Id);
            db.Add(new AccountTechnicalConnection { AccountId = duplicate.Id, ConnectorId = link.ConnectorId,
                TechnicalConnectionId = link.TechnicalConnectionId, ExternalAccountId = link.ExternalAccountId,
                ExternalAccountIdType = link.ExternalAccountIdType, ExternalScope = "otro-ambito-historico",
                ObservedAccountName = selected.Username, ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified,
                ResolutionEvidenceJson = link.ResolutionEvidenceJson });
            await db.SaveChangesAsync();
        }
        await ChangeMaintenanceAddressAsync(fixture);
        await using (var db = fixture.CreateContext())
            Assert.Equal(1, await PrincipalRevalidator(db).RevalidateAsync(default));
        await using var verify = fixture.CreateContext();
        Assert.Equal(seed.OldScope, (await verify.AccountTechnicalConnections.SingleAsync(x => x.AccountId == seed.SelectedAccount)).ExternalScope);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PrincipalPreparationDoesNotUseAProofAfterConcurrentSelectionChangesAndReturns()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedPrincipalPreparationAsync(fixture);
        await ChangeMaintenanceAddressAsync(fixture);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var gate = new IdentityMaintenanceGate();
        await using var pending = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(gate).Options);
        var resolving = PrincipalRevalidator(pending).RevalidateAsync(deadline.Token);
        try
        {
            await gate.Entered.Task.WaitAsync(deadline.Token);
            await using var other = fixture.CreateContext();
            var account = await other.Accounts.SingleAsync(x => x.Id == seed.SelectedAccount);
            account.IsMainAccount = false; await other.SaveChangesAsync();
            account.IsMainAccount = true; await other.SaveChangesAsync();
        }
        finally { gate.Release.TrySetResult(); }
        Assert.Equal(1, await resolving);
        await using var verify = fixture.CreateContext();
        var link = await verify.AccountTechnicalConnections.SingleAsync(x => x.AccountId == seed.SelectedAccount);
        Assert.Equal(seed.OldScope, link.ExternalScope);
        Assert.Null(JsonNode.Parse(link.ResolutionEvidenceJson)!["maintenanceHistory"]);
        Assert.True((await verify.Accounts.SingleAsync(x => x.Id == seed.SelectedAccount)).IsMainAccount);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PrincipalPreparationRejectsAProofWhenTheConfiguredSourceChangesConcurrently()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedPrincipalPreparationAsync(fixture);
        await ChangeMaintenanceAddressAsync(fixture);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var gate = new IdentityMaintenanceGate();
        await using var pending = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(gate).Options);
        var resolving = PrincipalRevalidator(pending).RevalidateAsync(deadline.Token);
        try
        {
            await gate.Entered.Task.WaitAsync(deadline.Token);
            await using var other = fixture.CreateContext();
            var connection = await other.TechnicalConnections.SingleAsync();
            connection.ConfigurationJson = JsonSerializer.Serialize(new { connectionString = other.Database.GetConnectionString() });
            await other.SaveChangesAsync();
        }
        finally { gate.Release.TrySetResult(); }
        Assert.Equal(0, await resolving);
        await using var verify = fixture.CreateContext();
        Assert.All(await verify.AccountTechnicalConnections.ToArrayAsync(), link => Assert.Equal(seed.OldScope, link.ExternalScope));
        Assert.Equal(seed.OutsideEpoch, (await verify.Accounts.SingleAsync(x => x.Id == seed.OutsideAccount)).IdentityRevision);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PrincipalPreparationDoesNotRewriteAnExistingDiscoveryOrItsRetryDependencies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedPrincipalPreparationAsync(fixture);
        await ChangeMaintenanceAddressAsync(fixture);
        string frozen; string scope;
        await using (var db = fixture.CreateContext())
        {
            await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            frozen = (await db.AccountDiscoveryExecutions.SingleAsync()).PersonInputsJson;
            scope = (await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == seed.SelectedAccount)).ExternalScope!;
            var connection = await db.TechnicalConnections.SingleAsync();
            connection.ConfigurationJson = JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString() });
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal(frozen, (await db.AccountDiscoveryExecutions.SingleAsync()).PersonInputsJson);
            Assert.Equal(scope, (await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == seed.SelectedAccount)).ExternalScope);
            var retry = new CertificationCampaignRun { CertificationCampaignId = (await db.CertificationCampaigns.SingleAsync()).Id,
                RunNumber = "REINTENTO-PRINCIPALES-" + Guid.NewGuid().ToString("N") };
            db.Add(retry); await db.SaveChangesAsync();
            await Assert.ThrowsAsync<AccountNamePolicyException>(() => Service(db).PrepareAsync(retry.Id, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] }, retryOfRunId: seed.Run));
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(frozen, (await verify.AccountDiscoveryExecutions.SingleAsync()).PersonInputsJson);
        Assert.Equal(scope, (await verify.AccountTechnicalConnections.SingleAsync(x => x.AccountId == seed.SelectedAccount)).ExternalScope);
    }

    private static async Task<(long Person, long Connector, long Application, long Run, long SelectedAccount,
        long OutsideAccount, Guid OutsideEpoch, string OldScope)> SeedPrincipalPreparationAsync(PartialUpdateSqlFixture fixture)
    {
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var config = JsonNode.Parse(connector.OperationalConfigurationJson)!;
        config["accountNamePolicyExpression"] = "{{MainAccountName}}";
        connector.OperationalConfigurationJson = config.ToJsonString();
        var outsidePerson = new Person { EmployeeNumber = "PRINCIPAL-FUERA", FirstName = "Ana", LastName = "Gómez" };
        db.Add(outsidePerson); await db.SaveChangesAsync();
        var username = await db.Database.SqlQueryRaw<string>("SELECT Username AS [Value] FROM dbo.DiscoveryUsers WHERE Id=1").SingleAsync();
        var selected = new Account { PersonId = seed.Person, Username = username, IsMainAccount = true,
            TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
        var outside = new Account { PersonId = outsidePerson.Id, Username = "otra", IsMainAccount = true,
            TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
        db.AddRange(selected, outside); await db.SaveChangesAsync();
        var configuration = JsonSerializer.Deserialize<JsonElement>(connector.OperationalConfigurationJson).EnumerateObject()
            .ToDictionary(x => x.Name, x => x.Value.ToString());
        await using var connection = new SqlConnection(db.Database.GetConnectionString()); await connection.OpenAsync();
        var proof = await AccountIdentityContinuity.ReadSqlProofAsync(connection, configuration, default);
        Assert.NotEqual("{}", proof);
        var originalEvidence = JsonNode.Parse(proof)!.AsObject();
        originalEvidence["originalEvidenceMarker"] = "Evidencia anterior";
        var scope = ConnectorAccountIdentification.From(connector, seed.Application).ExternalAccountScope;
        foreach (var (account, externalId) in new[] { (selected, "1"), (outside, "2") })
            db.Add(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId, ExternalAccountId = externalId,
                ExternalAccountIdType = "SqlTableKey", ExternalScope = scope, ObservedAccountName = account.Username,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified, ResolutionEvidenceJson = originalEvidence.ToJsonString() });
        await db.SaveChangesAsync();
        return (seed.Person, seed.Connector, seed.Application, seed.Run, selected.Id, outside.Id, outside.IdentityRevision, scope);
    }
}
