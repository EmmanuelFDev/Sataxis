using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FirstCertificationIdentifiesInitialPrincipalsBeforeFreezingAndKeepsTheirRevisionsDuringCapture()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedInitialPrincipalsAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture,
            (seed.Person, seed.PersonPublicId, seed.Connector, seed.Application, seed.Run));
        await using (var db = fixture.CreateContext())
            await ExecuteCertificationAsync(db, campaignId);

        await using (var verify = fixture.CreateContext())
        {
            var execution = await verify.AccountDiscoveryExecutions.SingleAsync();
            Assert.Equal("Complete", execution.Status);
            Assert.All(JsonSerializer.Deserialize<AccountDiscoveryCoverage[]>(execution.PersonCoverageJson)!,
                item => Assert.Equal("Complete", item.Status));
            var inputs = JsonSerializer.Deserialize<AccountDiscoveryPersonInput[]>(execution.PersonInputsJson)!;
            var accounts = await verify.Accounts.ToDictionaryAsync(account => account.PublicId);
            Assert.All(inputs, input =>
            {
                Assert.Null(input.ErrorCode);
                Assert.Equal(accounts[input.MainAccount!.AccountId!.Value].IdentityRevision, input.MainAccount.IdentityRevision);
            });
            Assert.NotEqual(seed.SelectedEpoch, accounts.Values.Single(account => account.Id == seed.SelectedAccount).IdentityRevision);
            Assert.NotEqual(seed.OutsideEpoch, accounts.Values.Single(account => account.Id == seed.OutsideAccount).IdentityRevision);
            Assert.Equal(2, await verify.AuditLogs.CountAsync(log => log.Action == "ResolveInitialMainAccountIdentity"));
            Assert.DoesNotContain(await verify.CertificationItems.ToArrayAsync(), item => item.AccessKind == "AccountDiscovery");
            Assert.DoesNotContain(await verify.CertificationItems.ToArrayAsync(), item => item.AccountId == seed.OutsideAccount);
            Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
            Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        }
        // Una segunda ejecución conserva las identidades ya comprobadas.
        await using (var db = fixture.CreateContext())
            await ExecuteCertificationAsync(db, campaignId);
        await using var final = fixture.CreateContext();
        Assert.All(await final.AccountDiscoveryExecutions.ToArrayAsync(), execution => Assert.Equal("Complete", execution.Status));
        Assert.Equal(2, await final.AuditLogs.CountAsync(log => log.Action == "ResolveInitialMainAccountIdentity"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialPrincipalsBoundToSeveralConnectorsAreAllResolvedBeforeAnyDependencyIsFrozen()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedInitialPrincipalsAsync(fixture);
        long secondId;
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.SingleAsync();
            var second = new Connector { Code = "SECOND", Name = "Segundo Conector",
                TechnicalConnectionId = connector.TechnicalConnectionId, OperationalConfigurationJson = connector.OperationalConfigurationJson };
            db.Add(second); await db.SaveChangesAsync(); secondId = second.Id;
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = seed.Application, ConnectorId = second.Id });
            foreach (var accountId in new[] { seed.SelectedAccount, seed.OutsideAccount })
                db.Add(new AccountTechnicalConnection { AccountId = accountId, ConnectorId = second.Id,
                    TechnicalConnectionId = second.TechnicalConnectionId });
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var result = await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application], [secondId] = [seed.Application] });
            Assert.Equal(2, result.Coverage.Count);
            Assert.All(result.Coverage, coverage => Assert.Equal("Complete", coverage.Status));
            Assert.Empty((await Service(db).RevalidateAsync(seed.Run, false)).InvalidAccountIds);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(4, await verify.AccountTechnicalConnections.CountAsync(link => link.ResolutionStatus == "Verified"));
        Assert.Equal(4, await verify.AuditLogs.CountAsync(log => log.Action == "ResolveInitialMainAccountIdentity"));
        Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
        // La excepción es sólo de orden: un renombre posterior sigue invalidando.
        var selected = await verify.Accounts.SingleAsync(account => account.Id == seed.SelectedAccount);
        selected.Username = "otro-nombre"; await verify.SaveChangesAsync();
        Assert.All((await Service(verify).RevalidateAsync(seed.Run, false)).Coverage,
            coverage => Assert.Equal("DependencyChanged", coverage.Status));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialPrincipalPreparationAlsoHandlesAnExistingLinkThatNeedsScopeMaintenance()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedPrincipalPreparationAsync(fixture);
        await ChangeMaintenanceAddressAsync(fixture);
        long initialConnector;
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.SingleAsync();
            var second = new Connector { Code = "INITIAL-SECOND", Name = "Vínculo inicial",
                TechnicalConnectionId = connector.TechnicalConnectionId, OperationalConfigurationJson = connector.OperationalConfigurationJson };
            db.Add(second); await db.SaveChangesAsync(); initialConnector = second.Id;
            db.Add(new AccountTechnicalConnection { AccountId = seed.SelectedAccount, ConnectorId = second.Id,
                TechnicalConnectionId = second.TechnicalConnectionId });
            await db.SaveChangesAsync();
            Assert.Equal(3, await PrincipalRevalidator(db).RevalidateAsync(default));
        }
        await using var verify = fixture.CreateContext();
        Assert.All(await verify.AccountTechnicalConnections.ToArrayAsync(), link => Assert.Equal("Verified", link.ResolutionStatus));
        Assert.Equal("1", (await verify.AccountTechnicalConnections.SingleAsync(link => link.ConnectorId == initialConnector)).ExternalAccountId);
        Assert.NotEqual(seed.OldScope, (await verify.AccountTechnicalConnections.SingleAsync(link => link.AccountId == seed.OutsideAccount)).ExternalScope);
        Assert.Equal(seed.OutsideEpoch, (await verify.Accounts.SingleAsync(account => account.Id == seed.OutsideAccount)).IdentityRevision);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialPrincipalPreparationDoesNotReplaceExistingOrRetrySnapshots()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedInitialPrincipalsAsync(fixture);
        long additionalAccount;
        string frozen;
        await using (var db = fixture.CreateContext())
        {
            var service = Service(db);
            var destinations = new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] };
            await service.PrepareAsync(seed.Run, [seed.Person], destinations);
            frozen = (await db.AccountDiscoveryExecutions.SingleAsync()).PersonInputsJson;
            var person = new Person { EmployeeNumber = "ADDED-AFTER-FREEZE", FirstName = "Nueva", LastName = "Identidad" };
            db.Add(person); await db.SaveChangesAsync();
            var connector = await db.Connectors.Include(connector => connector.TechnicalConnection).SingleAsync();
            var account = new Account { PersonId = person.Id, Username = "servicio", IsMainAccount = true,
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
            db.Add(account); await db.SaveChangesAsync(); additionalAccount = account.Id;
            db.Add(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId });
            var retry = new CertificationCampaignRun { CertificationCampaignId = (await db.CertificationCampaigns.SingleAsync()).Id,
                RunNumber = "RETRY-INITIAL-" + Guid.NewGuid().ToString("N") };
            db.Add(retry); await db.SaveChangesAsync();
            await service.PrepareAsync(seed.Run, [seed.Person], destinations);
            Assert.Equal(frozen, (await db.AccountDiscoveryExecutions.SingleAsync()).PersonInputsJson);
            await Assert.ThrowsAsync<AccountNamePolicyException>(() => service.PrepareAsync(retry.Id, [seed.Person], destinations,
                retryOfRunId: seed.Run));
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(frozen, (await verify.AccountDiscoveryExecutions.SingleAsync()).PersonInputsJson);
        Assert.Null((await verify.AccountTechnicalConnections.SingleAsync(link => link.AccountId == additionalAccount)).ExternalAccountId);
        Assert.Equal(2, await verify.AuditLogs.CountAsync(log => log.Action == "ResolveInitialMainAccountIdentity"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialPrincipalWithTwoExternalNamesakesIsNotBoundLaterByDiscovery()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedInitialPrincipalsAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("INSERT dbo.DiscoveryUsers VALUES(4,N'nova\\jperez');");
            var result = await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal("IdentityConflict", Assert.Single(result.Coverage).Status);
        }
        await using var verify = fixture.CreateContext();
        var link = await verify.AccountTechnicalConnections.SingleAsync(link => link.AccountId == seed.SelectedAccount);
        Assert.Null(link.ExternalAccountId);
        Assert.Equal("PendingResolution", link.ResolutionStatus);
        Assert.Equal(seed.SelectedEpoch, (await verify.Accounts.SingleAsync(account => account.Id == seed.SelectedAccount)).IdentityRevision);
        Assert.Equal(2, await verify.AccountDiscoveryObservations.CountAsync());
        Assert.All(await verify.AccountDiscoveryObservations.ToArrayAsync(), observation => Assert.Equal("IdentityConflict", observation.Status));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialPrincipalPreparationPreservesAmbiguousOutsideOwnersInAnotherConnector()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedInitialPrincipalsAsync(fixture);
        long targetId;
        await using (var db = fixture.CreateContext())
        {
            var outside = await db.Accounts.SingleAsync(account => account.Id == seed.OutsideAccount);
            outside.Username = "jperez";
            await db.Database.ExecuteSqlRawAsync("UPDATE dbo.DiscoveryUsers SET Username=N'jperez' WHERE Id=2;");
            var source = await db.Connectors.SingleAsync();
            var config = JsonNode.Parse(source.OperationalConfigurationJson)!;
            config["accountNamePolicyExpression"] = "{{Regex(\".*\")}}{{MainAccountName}}";
            var target = new Connector { Code = "AMBIGUOUS", Name = "Destino ambiguo",
                TechnicalConnectionId = source.TechnicalConnectionId, OperationalConfigurationJson = config.ToJsonString() };
            db.Add(target); await db.SaveChangesAsync(); targetId = target.Id;
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = seed.Application, ConnectorId = target.Id });
            await db.SaveChangesAsync();
            var result = await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [targetId] = [seed.Application] });
            Assert.Equal("Ambiguous", Assert.Single(result.Coverage).Status);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(2, await verify.AccountTechnicalConnections.CountAsync(link => link.ResolutionStatus == "Verified"));
        var observation = await verify.AccountDiscoveryObservations.SingleAsync();
        Assert.Equal("Ambiguous", observation.Status);
        Assert.Equal(2, JsonSerializer.Deserialize<Guid[]>(observation.CandidatePersonIdsJson)!.Length);
        Assert.False(await verify.AccountTechnicalConnections.AnyAsync(link => link.ConnectorId == targetId));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialPrincipalPreparationRejectsAnExternalIdAlreadyOwnedInAnotherScope()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedInitialPrincipalsAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var occupied = await db.AccountTechnicalConnections.SingleAsync(link => link.AccountId == seed.OutsideAccount);
            occupied.ExternalAccountId = "1"; occupied.ExternalAccountIdType = "SqlTableKey";
            occupied.ExternalScope = "ambito-anterior"; occupied.ObservedAccountName = "otra";
            occupied.ResolutionStatus = "Verified";
            await db.SaveChangesAsync();
            Assert.Equal(0, await PrincipalRevalidator(db).RevalidateAsync(default));
        }
        await using var verify = fixture.CreateContext();
        Assert.Null((await verify.AccountTechnicalConnections.SingleAsync(link => link.AccountId == seed.SelectedAccount)).ExternalAccountId);
        Assert.Equal(seed.SelectedEpoch, (await verify.Accounts.SingleAsync(account => account.Id == seed.SelectedAccount)).IdentityRevision);
        Assert.Equal("ambito-anterior", (await verify.AccountTechnicalConnections.SingleAsync(link => link.AccountId == seed.OutsideAccount)).ExternalScope);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialPrincipalPreparationDoesNotUsePartialEnumeration()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedInitialPrincipalsAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE dbo.DiscoveryUsers SET Username=NULL WHERE Id=3;");
            Assert.Equal(0, await PrincipalRevalidator(db).RevalidateAsync(default));
        }
        await using var verify = fixture.CreateContext();
        Assert.All(await verify.AccountTechnicalConnections.ToArrayAsync(), link => Assert.Null(link.ExternalAccountId));
        Assert.Equal(seed.SelectedEpoch, (await verify.Accounts.SingleAsync(account => account.Id == seed.SelectedAccount)).IdentityRevision);
        Assert.Empty(await verify.AuditLogs.Where(log => log.Action == "ResolveInitialMainAccountIdentity").ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialPrincipalPreparationKeepsPendingSelectionAsAnIncompleteDependency()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedInitialPrincipalsAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            db.Add(new ExecutionQueueItem { EntityType = nameof(Account), EntityId = seed.OutsideAccount,
                JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.UpdateAttributes,
                Status = ExecutionQueueStatuses.Queued,
                PayloadJson = JsonSerializer.Serialize(new { operationVariant = MainAccountService.OperationVariant }) });
            await db.SaveChangesAsync();
            var result = await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal("Incomplete", Assert.Single(result.Coverage).Status);
        }
        await using var verify = fixture.CreateContext();
        Assert.Null((await verify.AccountTechnicalConnections.SingleAsync(link => link.AccountId == seed.OutsideAccount)).ExternalAccountId);
        var inputs = JsonSerializer.Deserialize<AccountDiscoveryPersonInput[]>((await verify.AccountDiscoveryExecutions.SingleAsync()).PersonInputsJson)!;
        Assert.Contains(inputs, input => input.ErrorCode == "PendingMainAccountChange");
        Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialPrincipalPreparationRejectsConcurrentSelectionChangeAndReturn()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedInitialPrincipalsAsync(fixture);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var gate = new IdentityMaintenanceGate();
        await using var pending = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(gate).Options);
        var resolving = PrincipalRevalidator(pending).RevalidateAsync(deadline.Token);
        try
        {
            await gate.Entered.Task.WaitAsync(deadline.Token);
            await using var other = fixture.CreateContext();
            var account = await other.Accounts.SingleAsync(account => account.Id == seed.SelectedAccount);
            account.IsMainAccount = false; await other.SaveChangesAsync();
            account.IsMainAccount = true; await other.SaveChangesAsync();
        }
        finally { gate.Release.TrySetResult(); }
        Assert.Equal(1, await resolving);
        await using var verify = fixture.CreateContext();
        Assert.Null((await verify.AccountTechnicalConnections.SingleAsync(link => link.AccountId == seed.SelectedAccount)).ExternalAccountId);
        Assert.True((await verify.Accounts.SingleAsync(account => account.Id == seed.SelectedAccount)).IsMainAccount);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InitialPrincipalPreparationRejectsAConcurrentChangeOfPhysicalSource()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedInitialPrincipalsAsync(fixture);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var gate = new IdentityMaintenanceGate();
        await using var pending = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(gate).Options);
        var resolving = PrincipalRevalidator(pending).RevalidateAsync(deadline.Token);
        try
        {
            await gate.Entered.Task.WaitAsync(deadline.Token);
            await using var other = fixture.CreateContext();
            await other.Database.ExecuteSqlRawAsync("SELECT * INTO dbo.OtherUsers FROM dbo.DiscoveryUsers;");
            var connector = await other.Connectors.SingleAsync();
            var config = JsonNode.Parse(connector.OperationalConfigurationJson)!; config["accountTable"] = "OtherUsers";
            connector.OperationalConfigurationJson = config.ToJsonString(); await other.SaveChangesAsync();
        }
        finally { gate.Release.TrySetResult(); }
        Assert.Equal(0, await resolving);
        await using var verify = fixture.CreateContext();
        Assert.All(await verify.AccountTechnicalConnections.ToArrayAsync(), link => Assert.Null(link.ExternalAccountId));
        Assert.Equal(seed.SelectedEpoch, (await verify.Accounts.SingleAsync(account => account.Id == seed.SelectedAccount)).IdentityRevision);
    }

    private static async Task<(long Person, Guid PersonPublicId, long Connector, long Application, long Run,
        long SelectedAccount, long OutsideAccount, Guid SelectedEpoch, Guid OutsideEpoch)> SeedInitialPrincipalsAsync(PartialUpdateSqlFixture fixture)
    {
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.Include(connector => connector.TechnicalConnection).SingleAsync();
        var config = JsonNode.Parse(connector.OperationalConfigurationJson)!;
        config["accountNamePolicyExpression"] = "{{MainAccountName}}"; connector.OperationalConfigurationJson = config.ToJsonString();
        var outside = new Person { EmployeeNumber = "INITIAL-OUTSIDE", FirstName = "Ana", LastName = "Gómez" };
        db.Add(outside); await db.SaveChangesAsync();
        var selectedAccount = new Account { PersonId = seed.Person, Username = "nova\\jperez", IsMainAccount = true,
            TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
        var outsideAccount = new Account { PersonId = outside.Id, Username = "otra", IsMainAccount = true,
            TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
        db.AddRange(selectedAccount, outsideAccount); await db.SaveChangesAsync();
        foreach (var account in new[] { selectedAccount, outsideAccount })
            db.Add(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId, Source = "TestData" });
        await db.SaveChangesAsync();
        return (seed.Person, seed.PersonPublicId, seed.Connector, seed.Application, seed.Run,
            selectedAccount.Id, outsideAccount.Id, selectedAccount.IdentityRevision, outsideAccount.IdentityRevision);
    }
}
