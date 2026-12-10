using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.DynamicQueries;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using SATAxis.Api.Controllers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using System.Net;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DynamicQueriesProjectDiscoveryRelationsAsPublicIdentifiersWithoutRawSnapshots()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var progress = new List<(int Current, int Total)>();
        Task RecordProgress(int current, int total, CancellationToken _) { progress.Add((current, total)); return Task.CompletedTask; }
        await Service(db).PrepareAsync(seed.Run, [seed.Person],
            new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] }, progressCallback: RecordProgress);
        Assert.Equal(new[] { (0, 1), (1, 1) }, progress);
        progress.Clear();
        await Service(db).PrepareAsync(seed.Run, [seed.Person],
            new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] }, progressCallback: RecordProgress);
        Assert.Equal(new[] { (0, 1), (1, 1) }, progress);
        var execution = await db.AccountDiscoveryExecutions.SingleAsync();
        var observation = await db.AccountDiscoveryObservations.SingleAsync();
        var actor = new SysUser { Username = "consulta-descubrimiento", DisplayName = "Administrador de prueba" };
        db.SysUsers.Add(actor); await db.SaveChangesAsync();
        // La decisión se prepara sólo como dato histórico para probar la proyección SQL.
        var resolution = new AccountOwnershipResolution
        {
            AccountDiscoveryObservationId = observation.Id, PersonId = seed.Person,
            DecidedBySysUserId = actor.Id, Reason = "Evidencia de consulta", DependencyRevision = observation.DependencyRevision
        };
        db.AccountOwnershipResolutions.Add(resolution); await db.SaveChangesAsync();
        observation.AccountOwnershipResolutionId = resolution.Id; await db.SaveChangesAsync();
        var runId = await db.CertificationCampaignRuns.Where(x => x.Id == seed.Run).Select(x => x.PublicId).SingleAsync();
        var connectorId = await db.Connectors.Where(x => x.Id == seed.Connector).Select(x => x.PublicId).SingleAsync();
        db.ChangeTracker.Clear();

        async Task<IReadOnlyDictionary<string, object?>> Read<TEntity, TDto>(Guid id) where TEntity : class
        {
            var query = new DynamicEntityQueryService<TEntity>(db, new(), []);
            var result = await query.GetByIdAsync<TDto>(id.ToString(), new() { Fields = ["*"] });
            Assert.DoesNotContain(result.Keys, key => key.EndsWith("Json", StringComparison.OrdinalIgnoreCase));
            return result;
        }
        static object? Value(IReadOnlyDictionary<string, object?> row, string name) =>
            row.Single(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

        var executionRow = await Read<AccountDiscoveryExecution, AccountDiscoveryExecutionDynamicQueryDto>(execution.PublicId);
        Assert.Equal(runId, Value(executionRow, "CertificationCampaignRunId"));
        Assert.Equal(connectorId, Value(executionRow, "ConnectorId"));
        var observationRow = await Read<AccountDiscoveryObservation, AccountDiscoveryObservationDynamicQueryDto>(observation.PublicId);
        Assert.Equal(execution.PublicId, Value(observationRow, "AccountDiscoveryExecutionId"));
        Assert.Equal(seed.PersonPublicId, Value(observationRow, "PersonId"));
        Assert.Null(Value(observationRow, "AccountId"));
        Assert.Equal(resolution.PublicId, Value(observationRow, "AccountOwnershipResolutionId"));
        var resolutionRow = await Read<AccountOwnershipResolution, AccountOwnershipResolutionDynamicQueryDto>(resolution.PublicId);
        Assert.Equal(observation.PublicId, Value(resolutionRow, "AccountDiscoveryObservationId"));
        Assert.Equal(seed.PersonPublicId, Value(resolutionRow, "PersonId"));
        Assert.Equal(actor.PublicId, Value(resolutionRow, "DecidedBySysUserId"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ANameThatTheLocalCatalogWouldTrimIsKeptAsAnIncidentWithoutCreatingAnAlteredAccount()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE dbo.DiscoveryUsers SET Username=N' nova\\jperez ' WHERE Id=1");
            var connector = await db.Connectors.SingleAsync(x => x.Id == seed.Connector);
            var config = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(connector.OperationalConfigurationJson)!;
            config["accountNamePolicyExpression"] = JsonSerializer.SerializeToElement(" nova\\{{Left(FirstName,1)}}{{LastName}} ");
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(config); await db.SaveChangesAsync();
            await Service(db).PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        }
        await using var verify = fixture.CreateContext();
        var observation = await verify.AccountDiscoveryObservations.SingleAsync();
        Assert.Equal(" nova\\jperez ", observation.AccountName);
        Assert.Equal("Uncatalogued", observation.Status); Assert.Null(observation.AccountId);
        Assert.Empty(await verify.Accounts.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InvalidDiscoveryInOneConnectorDoesNotDiscardKnownAccessInAnotherConnector()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            var first = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == seed.Connector);
            var configuration = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(first.OperationalConfigurationJson)!;
            configuration["accountNamePolicyMode"] = JsonSerializer.SerializeToElement("Disabled");
            var second = new Connector { Code = "KNOWN", Name = "Sólo Cuentas conocidas",
                TechnicalConnectionId = first.TechnicalConnectionId, OperationalConfigurationJson = JsonSerializer.Serialize(configuration) };
            var known = new Account { Username = "nova\\jperez", PersonId = seed.Person, TechnicalPlatformId = first.TechnicalConnection.TechnicalPlatformId };
            db.AddRange(second, known); await db.SaveChangesAsync();
            var original = await db.TechnicalPermissions.SingleAsync();
            db.Add(new TechnicalPermission { Code = "KNOWN_SUPPORT", Name = "Soporte conocido",
                BusinessApplicationId = seed.Application, ConnectorId = second.Id, AccessMechanismId = original.AccessMechanismId,
                Action = original.Action, TechnicalAccessResourceId = original.TechnicalAccessResourceId });
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = seed.Application, ConnectorId = second.Id });
            foreach (var connector in new[] { first, second })
            {
                var identity = ConnectorAccountIdentification.From(connector, seed.Application);
                db.Add(new AccountTechnicalConnection {
                    AccountId = known.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId,
                    ExternalScope = identity.ExternalAccountScope, ExternalAccountIdType = identity.ExternalAccountIdType,
                    ExternalAccountId = "1", ObservedAccountName = known.Username,
                    ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified });
            }
            await db.SaveChangesAsync();
            var audit = PartialUpdateSqlFixture.Audit(db); var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance, accessImpact: new AccessImpactService(db, audit, null!, secrets));
            var intercepted = new BeforeCapture(capture, async ct => {
                var changed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(first.OperationalConfigurationJson)!;
                changed["accountNamePolicyRevision"] = JsonSerializer.SerializeToElement(Guid.NewGuid());
                first.OperationalConfigurationJson = JsonSerializer.Serialize(changed); await db.SaveChangesAsync(ct);
            });
            await new CertificationCampaignApplicationService(db, new(), audit, intercepted, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db)).ExecuteAsync(campaignId, "Manual");
        }
        await using var verify = fixture.CreateContext();
        var items = await verify.CertificationItems.ToArrayAsync();
        Assert.Contains(items, x => x.AccessCode == "KNOWN_SUPPORT" && x.AccessComparisonResult == CertificationAccessComparisonResults.Excess);
        Assert.DoesNotContain(items, x => x.AccessCode == "SUPPORT" && x.AccessComparisonResult == CertificationAccessComparisonResults.Excess);
        Assert.Contains(items, x => x.AccessKind == "AccountDiscovery" && x.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable);
        Assert.Single(await verify.Accounts.ToArrayAsync());
        Assert.Single(await verify.AccessDeviations.ToArrayAsync());
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        var people = Assert.IsType<CertificationPersonResultPage>(
            await CertificationService(verify).GetPersonResultsAsync(run.PublicId, new(PageSize: 100)));
        Assert.Equal(1, people.Counts.CoverageIncomplete);
        Assert.Equal(0, people.Counts.WithFindings);
        var person = Assert.Single(people.Items);
        Assert.Equal(1, person.Metrics.FindingCount);
        Assert.True(person.Metrics.NotEvaluableCount >= 1);
        var hierarchy = Assert.IsType<CertificationHierarchyNodePage>(
            await CertificationService(verify).GetHierarchyAsync(run.PublicId, new(PageSize: 100)));
        Assert.Equal(1, Assert.Single(hierarchy.Items).Statistics.CoverageIncomplete);
        Assert.Equal(1, Assert.Single(hierarchy.Items).Statistics.Findings);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DisabledNameInferenceDoesNotAttributeUnknownExternalAccountToPerson()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.SingleAsync(x => x.Id == seed.Connector);
            var configuration = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(connector.OperationalConfigurationJson)!;
            configuration["accountNamePolicyMode"] = JsonSerializer.SerializeToElement("Disabled");
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(configuration);
            await db.SaveChangesAsync();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), new TestProtector(),
                audit, NullLogger<ConnectorCaptureService>.Instance,
                accessImpact: new AccessImpactService(db, audit, null!, new TestProtector()));
            await new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db)).ExecuteAsync(campaignId, "Manual");
        }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.Accounts.ToArrayAsync());
        Assert.Empty(await verify.AccountDiscoveryObservations.ToArrayAsync());
        Assert.DoesNotContain(await verify.CertificationItems.ToArrayAsync(), item =>
            item.AccessKind == CertificationAccessKinds.PlatformAccount
            && item.AccessComparisonResult == CertificationAccessComparisonResults.Excess);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GeneralSqlConnectorCaptureKeepsUnknownIdentitiesAsObservationsWithoutCreatingAccounts()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
            await db.Database.ExecuteSqlRawAsync("INSERT dbo.DiscoveryAccess VALUES(1,N'EXTRA');");
        await using (var db = fixture.CreateContext())
        {
            var connectorId = await db.Connectors.Where(x => x.Id == seed.Connector)
                .Select(x => x.PublicId).SingleAsync();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), new TestProtector(),
                PartialUpdateSqlFixture.Audit(db), NullLogger<ConnectorCaptureService>.Instance);
            await capture.CaptureAsync(connectorId, new RunConnectorRequest(false, "Prueba de inventario sin altas"));
        }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.Accounts.ToArrayAsync());
        Assert.Empty(await verify.AccountTechnicalConnections.ToArrayAsync());
        Assert.Empty(await verify.AccountTechnicalRoleAssignments.ToArrayAsync());
        Assert.Empty(await verify.AccountTechnicalPermissionAssignments.ToArrayAsync());
        var observed = await verify.DetectedAccounts.ToArrayAsync();
        Assert.NotEmpty(observed);
        Assert.Equal(observed.Length, observed.Select(x => x.ExternalId).Distinct(StringComparer.Ordinal).Count());
        Assert.All(observed, account =>
        {
            Assert.Null(account.AccountId);
            Assert.Null(account.PersonId);
        });
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ModernOrganizationalAndApplicationScopeDiscoversAPersonWithoutExpectedAccess()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            var application = await db.BusinessApplications.SingleAsync(x => x.Id == seed.Application);
            db.Add(new Account { Username = "otra", PersonId = seed.Person,
                TechnicalPlatformId = await db.TechnicalPlatforms.Select(x => x.Id).SingleAsync() });
            var campaign = await db.CertificationCampaigns.SingleAsync(x => x.PublicId == campaignId);
            campaign.ScopeJson = JsonSerializer.Serialize(new { scopeDefinition = new CertificationScopeDefinition(
                CertificationScopeOrientations.OrganizationalToTechnical,
                new(false, [new(CertificationOrganizationalDimensionTypes.Person, [seed.PersonPublicId])]),
                new(false, [new(CertificationTechnicalDimensionTypes.Application, [application.PublicId])])) });
            await db.SaveChangesAsync();
            var audit = PartialUpdateSqlFixture.Audit(db); var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance, accessImpact: new AccessImpactService(db, audit, null!, secrets));
            await new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), scopeResolver: new CertificationScopeResolver(db, new EnterpriseLookupService(db)),
                accountDiscovery: Service(db)).ExecuteAsync(campaignId, "Manual");
        }
        await using var verify = fixture.CreateContext();
        var item = Assert.Single(await verify.CertificationItems.ToArrayAsync());
        Assert.Equal(CertificationAccessComparisonResults.Excess, item.AccessComparisonResult);
        Assert.Equal(seed.Person, item.PersonId); Assert.False(item.IsExpectedAccess);
        Assert.Single(await verify.Accounts.ToArrayAsync());
        Assert.False(await verify.AccountTechnicalConnections.AnyAsync(x => x.Account!.Username == "otra"));
        Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task HttpDiscoveryRejectsAnonymousAndNonAdministratorsBeforeReadingPersonalInputs()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await fixture.StartAsync(provider => new AccountDiscoveriesController(Service(provider.GetRequiredService<SataxisDbContext>())));
        var route = $"/api/accountdiscoveries/runs/{Guid.NewGuid()}";
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Get, route, ""));
        fixture.SetRole("Auditor");
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Get, route, ""));
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post,
            $"/api/accountdiscoveries/observations/{Guid.NewGuid()}/resolutions", "{}"));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Get, route, ""));
        Assert.Equal("[]", fixture.LastResponseBody);
        foreach (var malformedRoute in new[]
        {
            "/api/accountdiscoveries/runs/identificadorinvalido",
            "/api/accountdiscoveries/identificadorinvalido/observations"
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Get, malformedRoute, ""));
            Assert.Contains("errors", fixture.LastResponseBody, StringComparison.OrdinalIgnoreCase);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TechnicalRetryKeepsTheEarlierDiscoveryAndDoesNotIncludeANewExternalAccount()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            Assert.Empty((await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] })).AccountIds);
            await db.Database.ExecuteSqlRawAsync("INSERT dbo.DiscoveryUsers VALUES(4,N'nova\\jperez');");
        }
        await using (var db = fixture.CreateContext())
        {
            var prior = await db.CertificationCampaignRuns.SingleAsync();
            var next = new CertificationCampaignRun { CertificationCampaignId = prior.CertificationCampaignId, RunNumber = "RETRY" };
            db.Add(next); await db.SaveChangesAsync();
            var result = await Service(db).PrepareAsync(next.Id, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] }, retryOfRunId: prior.Id);
            Assert.Empty(result.AccountIds);
        }
        await using var verify = fixture.CreateContext();
        var executions = await verify.AccountDiscoveryExecutions.OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, executions.Length); Assert.Equal(executions[0].PublicId, executions[1].InheritedExecutionId);
        Assert.Equal(executions[0].StartedAt, executions[1].StartedAt);
        Assert.Equal(3, executions[1].EnumeratedCount);
        Assert.Empty(await verify.Accounts.ToArrayAsync());
        Assert.DoesNotContain(await verify.AccountDiscoveryObservations.ToArrayAsync(), x => x.ExternalAccountId == "4");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TechnicalRetryReadsAnIncompleteDiscoveryAgainAfterTheSourceRecovers()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.DiscoveryUsers;");
            var first = await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal("Incomplete", Assert.Single(first.Coverage).Status);
        }

        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.DiscoveryUsers (Id int PRIMARY KEY, Username nvarchar(256)); INSERT dbo.DiscoveryUsers VALUES (1,N'nova\\jperez'),(2,N'otra'),(3,N'servicio');");
            var prior = await db.CertificationCampaignRuns.SingleAsync();
            var next = new CertificationCampaignRun { CertificationCampaignId = prior.CertificationCampaignId, RunNumber = "RETRY" };
            db.Add(next); await db.SaveChangesAsync();
            var retried = await Service(db).PrepareAsync(next.Id, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] }, retryOfRunId: prior.Id);
            Assert.Equal("Complete", Assert.Single(retried.Coverage).Status);
        }

        await using var verify = fixture.CreateContext();
        var executions = await verify.AccountDiscoveryExecutions.OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, executions.Length);
        Assert.False(executions[0].EnumerationComplete);
        Assert.True(executions[1].EnumerationComplete);
        Assert.Null(executions[1].InheritedExecutionId);
        Assert.NotEqual(executions[0].StartedAt, executions[1].StartedAt);
        Assert.Equal(3, executions[1].EnumeratedCount);
        Assert.Empty(await verify.AccountDiscoveryObservations.Where(x => x.AccountDiscoveryExecutionId == executions[0].Id).ToArrayAsync());
        Assert.NotEmpty(await verify.AccountDiscoveryObservations.Where(x => x.AccountDiscoveryExecutionId == executions[1].Id).ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CertificationRetryRepairsIncompleteDiscoveryWithoutRewritingTheFailedRun(bool odbc)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        Guid failedRunId;
        Guid personAddedToCampaignLater;
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == seed.Connector);
            if (odbc)
                await ConfigureCustomCertificationSourceAsync(db, connector, odbc: true);
            var account = new Account { Username = "nova\\jperez", PersonId = seed.Person,
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
            var otherPerson = new Person { EmployeeNumber = "RETRY-OTHER", FirstName = "Otra", LastName = "Persona" };
            db.AddRange(account, otherPerson);
            await db.SaveChangesAsync();
            personAddedToCampaignLater = otherPerson.PublicId;
            var identity = ConnectorAccountIdentification.From(connector, seed.Application);
            db.Add(new AccountTechnicalConnection
            {
                AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId,
                ExternalScope = identity.ExternalAccountScope, ExternalAccountIdType = identity.ExternalAccountIdType,
                ExternalAccountId = odbc ? account.Username : "1", ObservedAccountName = account.Username,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified
            });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("EXEC sp_rename N'dbo.DiscoveryUsers', N'DiscoveryUsersOffline';");
            await ExecuteCertificationAsync(db, campaignId);
            failedRunId = await db.CertificationCampaignRuns.Where(x => x.Id != seed.Run).Select(x => x.PublicId).SingleAsync();
        }

        byte[] failedVersion;
        string failedScope;
        string failedSources;
        string[] failedItems;
        string originalNotices194;
        string originalCopies194;
        await using (var db = fixture.CreateContext())
        {
            var failed = await db.CertificationCampaignRuns.SingleAsync(x => x.PublicId == failedRunId);
            Assert.Equal(1, failed.UnavailableEvidenceSourceCount);
            Assert.False((await db.AccountDiscoveryExecutions.SingleAsync(x => x.CertificationCampaignRunId == failed.Id)).EnumerationComplete);
            failedVersion = failed.RowVersion.ToArray();
            failedScope = failed.ScopeSnapshotJson;
            failedSources = failed.EvidenceSourcesJson;
            failedItems = await db.CertificationItems.Where(x => x.CertificationCampaignRunId == failed.Id)
                .OrderBy(x => x.Id).Select(x => x.AccessEvaluationEvidenceJson).ToArrayAsync();
            Assert.NotEmpty(failedItems);
            var facts194 = await db.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun" && x.ResourceId == failedRunId).OrderBy(x => x.Id).ToArrayAsync();
            Assert.Equal(2, facts194.Length); Assert.Single(facts194, x => x.Kind == "ProcessStarted");
            var failedFinal194 = Assert.Single(facts194, x => x.Kind == "ProcessResult"); Assert.Equal("Warning", failedFinal194.Severity);
            var factIds194 = facts194.Select(x => x.Id).ToArray();
            var copies194 = await db.UserNotifications.Where(x => factIds194.Contains(x.NotificationOccurrenceId)).OrderBy(x => x.Id).ToArrayAsync();
            Assert.Equal(2, copies194.Length);
            var certifierId194 = await db.SysUsers.Where(x => x.Username == "certifier").Select(x => x.Id).SingleAsync();
            Assert.All(copies194, copy => Assert.Equal(certifierId194, copy.RecipientSysUserId));
            var personal194 = Assert.Single(copies194, x => x.NotificationOccurrenceId == failedFinal194.Id);
            personal194.IsRead = true; personal194.IsArchived = true; await db.SaveChangesAsync();
            originalNotices194 = JsonSerializer.Serialize(facts194.Select(x => new { x.Id, x.EventKey, x.Title, x.Summary, x.Severity, x.SourceId, x.ResourceId }));
            originalCopies194 = JsonSerializer.Serialize(copies194.Select(x => new { x.Id, x.NotificationOccurrenceId, x.RecipientSysUserId, x.IsRead, x.IsArchived, x.ReceiptReason }));

            var campaign = await db.CertificationCampaigns.SingleAsync(x => x.PublicId == campaignId);
            var applicationId = await db.BusinessApplications.Where(x => x.Id == seed.Application)
                .Select(x => x.PublicId).SingleAsync();
            campaign.ScopeJson = JsonSerializer.Serialize(new
            {
                personIds = new[] { seed.PersonPublicId, personAddedToCampaignLater },
                businessApplicationIds = new[] { applicationId }
            });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("EXEC sp_rename N'dbo.DiscoveryUsersOffline', N'DiscoveryUsers';");
        }

        Guid retryJobId;
        await using (var db = fixture.CreateContext())
        {
            var service = CertificationService(db);
            var retryQueue194 = new ExecutionQueueService(db);
            var queued194 = await retryQueue194.EnqueueAsync(new(CertificationCampaignQueueJobTypes.RetryFailedSources,
                QueueName: ExecutionQueueNames.Certification, EntityType: nameof(CertificationCampaignRun),
                PayloadJson: JsonSerializer.Serialize(new { runId = failedRunId })));
            var retryJob = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == queued194.PublicId);
            retryJob.RequestedBySysUserId = await db.SysUsers.Where(x => x.Username == "certifier").Select(x => x.Id).SingleAsync();
            await db.SaveChangesAsync();
            retryJobId = retryJob.PublicId;
            Assert.Equal(retryJobId, (await service.GetRunAsync(failedRunId))?.Run.LatestRetryQueueItemId);
            Assert.Equal(retryJobId, (await retryQueue194.ClaimNextAsync("reintento194", TimeSpan.FromMinutes(5)))!.PublicId);
            await service.RetryFailedSourcesAsync(failedRunId, "Manual", executionQueueItemPublicId: retryJob.PublicId);
            Assert.NotNull(await retryQueue194.CompleteOwnedByInternalIdAsync(retryJob.Id, "reintento194", new(true)));
        }

        await using var verify = fixture.CreateContext();
        var failedRun = await verify.CertificationCampaignRuns.SingleAsync(x => x.PublicId == failedRunId);
        var repairedRun = await verify.CertificationCampaignRuns.SingleAsync(x => x.RetryOfCertificationCampaignRunId == failedRun.Id);
        Assert.Equal(failedVersion, failedRun.RowVersion);
        Assert.Equal(failedScope, failedRun.ScopeSnapshotJson);
        Assert.Equal(failedSources, failedRun.EvidenceSourcesJson);
        Assert.Equal(failedItems, await verify.CertificationItems.Where(x => x.CertificationCampaignRunId == failedRun.Id)
            .OrderBy(x => x.Id).Select(x => x.AccessEvaluationEvidenceJson).ToArrayAsync());
        using var originalScope = JsonDocument.Parse(failedScope);
        using var retryScope = JsonDocument.Parse(repairedRun.ScopeSnapshotJson);
        Assert.Equal(originalScope.RootElement.GetProperty("personContexts").GetRawText(),
            retryScope.RootElement.GetProperty("personContexts").GetRawText());
        var people = Assert.IsType<CertificationPersonResultPage>(await CertificationService(verify)
            .GetPersonResultsAsync(repairedRun.PublicId, new(PageSize: 100)));
        Assert.Contains(people.Items, row => row.Person.PersonPublicId == seed.PersonPublicId);
        Assert.DoesNotContain(people.Items, row => row.Person.PersonPublicId == personAddedToCampaignLater);
        Assert.Equal(1, failedRun.UnavailableEvidenceSourceCount);
        Assert.Equal(0, repairedRun.UnavailableEvidenceSourceCount);
        Assert.True(repairedRun.NotEvaluableCount < failedRun.NotEvaluableCount);
        Assert.Equal(failedRun.Id, repairedRun.RetryOfCertificationCampaignRunId);
        var originalDiscovery = await verify.AccountDiscoveryExecutions.SingleAsync(x => x.CertificationCampaignRunId == failedRun.Id);
        var repairedDiscovery = await verify.AccountDiscoveryExecutions.SingleAsync(x => x.CertificationCampaignRunId == repairedRun.Id);
        Assert.False(originalDiscovery.EnumerationComplete);
        Assert.True(repairedDiscovery.EnumerationComplete);
        Assert.Null(repairedDiscovery.InheritedExecutionId);
        var historicalDetail = await new CertificationCampaignApplicationService(verify, new(),
            PartialUpdateSqlFixture.Audit(verify), null!, null!, PartialUpdateSqlFixture.CurrentUser())
            .GetRunAsync(failedRunId);
        Assert.NotNull(historicalDetail);
        Assert.Equal(retryJobId, historicalDetail.Run.LatestRetryQueueItemId);
        Assert.NotEqual(historicalDetail.Run.ExecutionQueueItemId, historicalDetail.Run.LatestRetryQueueItemId);
        var retryFacts194 = await verify.NotificationOccurrences.Where(x => x.SourceType == "Execution" && x.SourceId == retryJobId).ToArrayAsync();
        Assert.True(retryFacts194.Length == 2, JsonSerializer.Serialize(new
        {
            facts = retryFacts194.Select(x => new { x.SourceType, x.Kind, x.Title, x.ResourceId }),
            jobs = await verify.ExecutionQueueItems.Select(x => new { x.Id, x.Status, x.ResultJson, x.EntityId }).ToArrayAsync()
        }));
        Assert.Single(retryFacts194, x => x.Kind == "ProcessStarted");
        Assert.Equal("Success", Assert.Single(retryFacts194, x => x.Kind == "ProcessResult").Severity);
        Assert.Equal(failedRunId, Assert.Single(retryFacts194, x => x.Kind == "ProcessStarted").ResourceId);
        Assert.Equal(repairedRun.PublicId, Assert.Single(retryFacts194, x => x.Kind == "ProcessResult").ResourceId);
        var originalFacts194 = await verify.NotificationOccurrences.Where(x => x.SourceType == "RegisteredRun" && x.ResourceId == failedRunId).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(originalNotices194, JsonSerializer.Serialize(originalFacts194.Select(x => new { x.Id, x.EventKey, x.Title, x.Summary, x.Severity, x.SourceId, x.ResourceId })));
        var originalIds194 = originalFacts194.Select(x => x.Id).ToArray();
        Assert.Equal(originalCopies194, JsonSerializer.Serialize((await verify.UserNotifications.Where(x => originalIds194.Contains(x.NotificationOccurrenceId))
            .OrderBy(x => x.Id).ToArrayAsync()).Select(x => new { x.Id, x.NotificationOccurrenceId, x.RecipientSysUserId, x.IsRead, x.IsArchived, x.ReceiptReason })));
        var retryIds194 = retryFacts194.Select(x => x.Id).ToArray();
        var certifier194 = await verify.SysUsers.SingleAsync(x => x.Username == "certifier");
        var retryCopies194 = await verify.UserNotifications.Where(x => retryIds194.Contains(x.NotificationOccurrenceId)).ToArrayAsync();
        Assert.Equal(2, retryCopies194.Length); Assert.All(retryCopies194, copy => Assert.Equal(certifier194.Id, copy.RecipientSysUserId));
        Assert.Empty(await verify.NotificationOccurrences.Where(x => x.Kind == "ProcessAttention").ToArrayAsync());
        await verify.SaveChangesAsync();
        Assert.Equal(4, await verify.NotificationOccurrences.CountAsync(x => x.SourceType == "RegisteredRun" && x.ResourceId == failedRunId
            || x.SourceType == "Execution" && x.SourceId == retryJobId));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ADiscoveredUncataloguedAccountWithoutPermissionIsStillAnAccountExcess()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture); var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("DELETE dbo.DiscoveryAccess;");
            var audit = PartialUpdateSqlFixture.Audit(db); var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance, accessImpact: new AccessImpactService(db, audit, null!, secrets));
            await new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db)).ExecuteAsync(campaignId, "Manual");
        }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.Accounts.ToArrayAsync());
        var item = Assert.Single(await verify.CertificationItems.ToArrayAsync());
        Assert.Equal(CertificationAccessKinds.PlatformAccount, item.AccessKind);
        Assert.Equal(CertificationAccessComparisonResults.Excess, item.AccessComparisonResult);
        Assert.Null(item.AccountId);
        Assert.Single(await verify.AccessDeviations.ToArrayAsync());
        Assert.Equal("Complete", (await verify.AccountDiscoveryExecutions.SingleAsync()).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExternalPreviewRunsAsAReadOnlyWorkerTaskAndItsResultCanBeRetrieved()
    {
        var requester = Guid.NewGuid();
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services =>
            {
                services.AddScoped<IExecutionQueueService, ExecutionQueueService>();
                services.AddScoped<ICurrentSysUserService>(_ => PartialUpdateSqlFixture.CurrentUser(requester));
                services.AddScoped<ICrudService<Connector>>(provider => new CrudService<Connector>(
                    provider.GetRequiredService<SataxisDbContext>(), PartialUpdateSqlFixture.Audit(provider.GetRequiredService<SataxisDbContext>())));
                services.AddScoped<IAccountPolicyService>(provider => new AccountPolicyService(
                    provider.GetRequiredService<SataxisDbContext>(), null!));
                services.AddScoped<ITechnicalCatalogLifecycleService>(provider => PreviewLifecycle(provider.GetRequiredService<SataxisDbContext>()));
            }
        };
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        await SeedPreviewRequesterAsync(db, requester);
        var discovery = Service(db);
        var main = new MainAccountService(db, null!, PartialUpdateSqlFixture.Audit(db));
        var policies = new AccountPolicyService(db, main);
        var connectorId = await db.Connectors.Select(x => x.PublicId).SingleAsync();
        var queue = new ExecutionQueueService(db);
        await fixture.StartAsync(provider => new AccountDiscoveriesController(Service(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Assert.Equal(HttpStatusCode.Accepted, await fixture.SendAsync(HttpMethod.Post,
            $"/api/accountdiscoveries/connectors/{connectorId}/preview/{seed.PersonPublicId}", ""));
        using var queuedResponse = JsonDocument.Parse(fixture.LastResponseBody);
        var task = (await queue.GetAsync(queuedResponse.RootElement.GetProperty("executionQueueItemId").GetGuid()))!;
        Assert.Equal(nameof(Connector), task.EntityType);
        Assert.Equal(seed.Connector, task.EntityId);
        using var queuedPayload = JsonDocument.Parse(task.PayloadJson);
        Assert.Equal(connectorId, queuedPayload.RootElement.GetProperty("connectorId").GetGuid());
        var handler = new ConnectorReadQueueJobHandler(null!, discovery, policies);
        var result = Assert.IsType<AccountDiscoveryExternalPreview>(await handler.HandleAsync(
            new(task, QueuePayload.Parse(task.PayloadJson), new PreviewRuntime()), default));
        Assert.Equal(3, result.EnumeratedCount); Assert.Single(result.Matches);
        Assert.Empty(await db.Accounts.ToArrayAsync()); Assert.Empty(await db.ConnectorRuns.ToArrayAsync());
        var stored = await db.ExecutionQueueItems.SingleAsync();
        stored.Status = ExecutionQueueStatuses.Completed;
        stored.ResultJson = JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await db.SaveChangesAsync();
        var completedTask = (await queue.GetAsync(task.PublicId))!;
        Assert.Equal("{}", completedTask.PublicResultJson);
        Assert.Equal("{}", completedTask.PublicPayloadJson);
        var response = Assert.IsType<OkObjectResult>(await new AccountDiscoveriesController(discovery).PreviewResult(task.PublicId, queue, default));
        using var responseJson = JsonSerializer.SerializeToDocument(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(3, responseJson.RootElement.GetProperty("result").GetProperty("enumeratedCount").GetInt64());
        var connector = await db.Connectors.SingleAsync();
        var config = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(connector.OperationalConfigurationJson)!;
        config["accountNamePolicyExpression"] = JsonSerializer.SerializeToElement("otra{{EmployeeNumber}}");
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(config); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(new(task,
            QueuePayload.Parse(task.PayloadJson), new PreviewRuntime()), default));
        connector.IsDeleted = true; await db.SaveChangesAsync();
        foreach (var unavailableId in new[] { connectorId, Guid.NewGuid() })
            Assert.Equal(HttpStatusCode.NotFound, await fixture.SendAsync(HttpMethod.Post,
                $"/api/accountdiscoveries/connectors/{unavailableId}/preview/{seed.PersonPublicId}", ""));
        await db.SysRoleResourcePermissions.Where(grant => grant.Role.Code == "PRUEBA_PREVIEW_CUENTAS"
            && grant.PermissionKey == AccountPermissions.PreviewDiscovery).ExecuteDeleteAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => handler.HandleAsync(
            new(task, QueuePayload.Parse(task.PayloadJson), new PreviewRuntime()), default));
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
    }

    private static async Task SeedPreviewRequesterAsync(SataxisDbContext db, Guid requester)
    {
        var user = new SysUser { PublicId = requester, Username = "solicitante-descubrimiento", IsActive = true };
        var role = new SysRole { Code = "PRUEBA_PREVIEW_CUENTAS", Name = "Prueba de descubrimiento", IsActive = true };
        db.AddRange(user, role);
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        db.AddRange(AccountDiscoveryPreviewQueue.RequiredPermissions.Select(key =>
            new SysRoleResourcePermission { SysRoleId = role.Id, PermissionKey = key }));
        await db.SaveChangesAsync();
    }

    private static TechnicalCatalogLifecycleService PreviewLifecycle(SataxisDbContext db) => new(db,
        PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()),
        new AccessImpactPopulationQuery(db));

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExistingAccountBoundToTheConnectorIsReusedWithoutAddingASecondLocalAccount()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long knownId;
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.SingleAsync();
            var known = new Account { PersonId = seed.Person, Username = "nova\\jperez", TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
            db.Add(known); await db.SaveChangesAsync(); knownId = known.Id;
            db.Add(new AccountTechnicalConnection { AccountId = known.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId });
            await db.SaveChangesAsync();
            var result = await Service(db).PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal(known.Id, Assert.Single(result.AccountIds));
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(knownId, (await verify.Accounts.SingleAsync()).Id);
        Assert.Equal("1", (await verify.AccountTechnicalConnections.SingleAsync()).ExternalAccountId);
        Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ANameChangedBeforeCaptureCannotProduceExcessUnderTheEarlierAttribution()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            var audit = PartialUpdateSqlFixture.Audit(db); var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance,
                accessImpact: new AccessImpactService(db, audit, null!, secrets));
            await new CertificationCampaignApplicationService(db, new(), audit, new BeforeCapture(capture,
                ct => db.Database.ExecuteSqlRawAsync("UPDATE dbo.DiscoveryUsers SET Username=N'cuenta-renombrada' WHERE Id=1", ct)), null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db)).ExecuteAsync(campaignId, "Manual");
        }
        await using var verify = fixture.CreateContext();
        var items = await verify.CertificationItems.ToArrayAsync();
        Assert.NotEmpty(items);
        Assert.DoesNotContain(items, x => x.AccessComparisonResult == CertificationAccessComparisonResults.Excess);
        Assert.Contains(items, x => x.AccessKind == "AccountDiscovery" && x.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable);
        Assert.Empty(await verify.AccessDeviations.ToArrayAsync());
        Assert.Contains("ExternalIdentityChanged", (await verify.AccountDiscoveryExecutions.SingleAsync()).PersonCoverageJson);
        var package = await verify.CertificationEvidencePackages.SingleAsync();
        Assert.Equal("Sealed", package.Status);
        var evidence = await verify.CertificationEvidencePackageItems.SingleAsync(x => x.EvidenceType == "AccountDiscoveryEvidence");
        Assert.Contains("ExternalIdentityChanged", evidence.EvidenceJson);
        Assert.Contains("nova", evidence.EvidenceJson);
        Assert.NotEmpty(evidence.ContentHash);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CustomSqlUsesInternalIdentifierTypeFromDiscoveryThroughCapture()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == seed.Connector);
            var mechanism = Assert.Single(ConnectorAccessMechanisms.Read(connector));
            var query = "SELECT u.Username AS UserName, u.Username AS ExternalAccountId, N'SAT' AS ApplicationCode, "
                + "a.PermissionCode AS AccessCode FROM dbo.DiscoveryUsers u "
                + "JOIN dbo.DiscoveryAccess a ON a.AccountId = u.Id";
            var config = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(connector.OperationalConfigurationJson)!;
            config["accountSource"] = JsonSerializer.SerializeToElement("Custom");
            config["accountEnumerationQuery"] = JsonSerializer.SerializeToElement("SELECT Username AS ExternalAccountId, Username AS AccountName FROM dbo.DiscoveryUsers;");
            config["lookupByExternalIdCommandTemplate"] = JsonSerializer.SerializeToElement("SELECT TOP (2) Username AS ExternalAccountId, Username AS ResolvedAccountName FROM dbo.DiscoveryUsers WHERE Username=@ExternalAccountId;");
            config["lookupByNameCommandTemplate"] = JsonSerializer.SerializeToElement("SELECT TOP (2) Username AS ExternalAccountId, Username AS ResolvedAccountName FROM dbo.DiscoveryUsers WHERE Username=@UserName;");
            config["mechanisms"] = JsonSerializer.SerializeToElement(new[] { mechanism with { AccessQuery = query,
                ScopedAccessQuery = query + " WHERE u.Username IN ({{SATAxisExternalAccountIdParameters}})" } }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(config);
            await db.SaveChangesAsync();
            Assert.Equal("ExternalId", ConnectorAccountIdentification.From(connector, seed.Application).ExternalAccountIdType);

            var audit = PartialUpdateSqlFixture.Audit(db); var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance, accessImpact: new AccessImpactService(db, audit, null!, secrets));
            await new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db)).ExecuteAsync(campaignId, "Manual");
        }
        await using var verify = fixture.CreateContext();
        var execution = await verify.AccountDiscoveryExecutions.SingleAsync();
        var observation = await verify.AccountDiscoveryObservations.SingleAsync();
        Assert.Equal("Complete", execution.Status);
        Assert.Equal("ExternalId", execution.ExternalAccountIdType);
        Assert.Equal("Uncatalogued", observation.Status);
        Assert.Null(observation.AccountId);
        Assert.Empty(await verify.Accounts.ToArrayAsync());
        Assert.Empty(await verify.AccountTechnicalConnections.ToArrayAsync());
        Assert.DoesNotContain(await verify.CertificationItems.ToArrayAsync(),
            x => x.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExplicitPublicAccountSelectionNeverAddsOtherAccountsFromItsOwnersPolicy()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            var platformId = await db.TechnicalPlatforms.Select(x => x.Id).SingleAsync();
            var known = new Account { PersonId = seed.Person, Username = "otra", TechnicalPlatformId = platformId };
            db.Add(known); await db.SaveChangesAsync();
            var campaign = await db.CertificationCampaigns.SingleAsync();
            campaign.ScopeJson = JsonSerializer.Serialize(new { accountIds = new[] { known.PublicId } });
            await db.SaveChangesAsync();
            var audit = PartialUpdateSqlFixture.Audit(db); var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance, accessImpact: new AccessImpactService(db, audit, null!, secrets));
            await new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db)).ExecuteAsync(campaignId, "Manual");
        }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.AccountDiscoveryExecutions.ToArrayAsync());
        Assert.Equal("otra", (await verify.Accounts.SingleAsync()).Username);
        Assert.DoesNotContain(await verify.CertificationItems.ToArrayAsync(), x => x.AccessKind == "AccountDiscovery");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RevalidationRejectsChangedAndReturnedOwnershipWithoutRewritingTheFrozenAccount()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long accountId;
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == seed.Connector);
            var account = new Account { PersonId = seed.Person, Username = "nova\\jperez",
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
            db.Add(account); await db.SaveChangesAsync();
            db.Add(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId });
            await db.SaveChangesAsync();
            accountId = Assert.Single((await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] })).AccountIds);
        }
        await using (var db = fixture.CreateContext())
        {
            var account = await db.Accounts.SingleAsync();
            account.PersonId = null; await db.SaveChangesAsync(); account.PersonId = seed.Person; await db.SaveChangesAsync();
        }
        await using var verify = fixture.CreateContext();
        var result = await Service(verify).RevalidateAsync(seed.Run, false);
        Assert.Contains(accountId, result.InvalidAccountIds);
        Assert.Equal("ExternalIdentityChanged", Assert.Single(result.Coverage).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SourceScopeIgnoresDescriptionsButNeverReusesAnIdentityAfterDestinationChangesAndReturns()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var original = ConnectorAccountIdentification.From(connector, seed.Application).ExternalAccountScope;
        connector.Description = "Otro texto"; connector.TechnicalConnection.Description = "Nota sin efecto de identidad";
        await db.SaveChangesAsync();
        Assert.Equal(original, ConnectorAccountIdentification.From(connector, seed.Application).ExternalAccountScope);
        var source = new AccountDiscoverySourceReader(db, new TestProtector());
        var originalRevision = (await source.LoadAsync(seed.Connector, default)).Revision;
        var originalConfiguration = connector.TechnicalConnection.ConfigurationJson;
        connector.TechnicalConnection.ConfigurationJson = JsonSerializer.Serialize(new { server = "otro-servidor.invalid", database = "otra-base" });
        await db.SaveChangesAsync(); connector.TechnicalConnection.ConfigurationJson = originalConfiguration; await db.SaveChangesAsync();
        Assert.NotEqual(original, ConnectorAccountIdentification.From(connector, seed.Application).ExternalAccountScope);
        Assert.NotEqual(originalRevision, (await source.LoadAsync(seed.Connector, default)).Revision);
        var scopeAfterDestination = ConnectorAccountIdentification.From(connector, seed.Application).ExternalAccountScope;
        var originalConnectorConfig = connector.OperationalConfigurationJson;
        var custom = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(originalConnectorConfig)!;
        custom["accountTable"] = JsonSerializer.SerializeToElement("OtroOrigen");
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(custom); await db.SaveChangesAsync();
        connector.OperationalConfigurationJson = originalConnectorConfig; await db.SaveChangesAsync();
        Assert.NotEqual(scopeAfterDestination, ConnectorAccountIdentification.From(connector, seed.Application).ExternalAccountScope);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExternalPreviewReadsEntireIdentitySourceButPersistsNeitherDiscoveryNorAccountNorDecision()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var connectorId = await db.Connectors.Where(x => x.Id == seed.Connector).Select(x => x.PublicId).SingleAsync();
            var result = await Service(db).PreviewExternalAsync(connectorId, seed.PersonPublicId);
            Assert.True(result.EnumerationComplete); Assert.Equal(3, result.EnumeratedCount);
            Assert.Equal("Unique", Assert.Single(result.Matches).Status);
            Assert.Equal(seed.PersonPublicId, result.Matches[0].PersonId);
        }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.Accounts.ToArrayAsync());
        Assert.Empty(await verify.AccountDiscoveryExecutions.ToArrayAsync());
        Assert.Empty(await verify.AccountOwnershipResolutions.ToArrayAsync());
        Assert.Empty(await verify.ConnectorRuns.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task HumanAmbiguityResolutionIsAuditedDoesNotChangeHistoryAndIsReusedOnlyWithUnchangedDependencies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, collision: true);
        Guid actorId; Guid discoveryId; string originalCoverage; ResolveAccountOwnershipRequest request; Guid observationId;
        long[] selectedPersonIds; Guid otherPersonPublicId;
        await using (var db = fixture.CreateContext())
        {
            selectedPersonIds = await db.Persons.Select(x => x.Id).ToArrayAsync();
            otherPersonPublicId = await db.Persons.Where(x => x.Id != seed.Person).Select(x => x.PublicId).SingleAsync();
            var actor = new SysUser { Username = "reviewer", DisplayName = "Revisor", PersonId = seed.Person, IsActive = true };
            db.Add(actor); await db.SaveChangesAsync(); actorId = actor.PublicId;
            var service = Service(db, new TestActor(actorId));
            var prepared = await service.PrepareAsync(seed.Run, selectedPersonIds, new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            discoveryId = Assert.Single(prepared.ExecutionIds);
            var page = await service.ReadObservationsAsync(discoveryId, 1, 25);
            var observation = Assert.Single(page.Items); observationId = observation.Id;
            Assert.Equal(2, observation.Candidates.Count);
            request = new(seed.PersonPublicId, "Se verificó la titularidad entre las Personas homónimas.", observation.RowVersion, null);
            var decision = await service.ResolveAsync(observationId, request);
            Assert.Equal(actorId, decision.DecidedByUserId); Assert.Equal(seed.PersonPublicId, decision.PersonId);
            var resolutionAudit = await db.AuditLogs.SingleAsync(x => x.Action == "ResolveAmbiguousAccountOwnership");
            Assert.Equal(request.Reason, resolutionAudit.Justification);
            Assert.Contains("HumanCaptured", resolutionAudit.OperationReasonContextJson);
            Assert.Equal("Juan Perez", decision.CurrentPersonName);
            Assert.Equal("Juan Perez", Assert.Single(Assert.Single((await service.ReadObservationsAsync(discoveryId, 1, 25)).Items).Resolutions).CurrentPersonName);
            Assert.Empty(await db.Accounts.ToArrayAsync());
            Assert.Equal("Ambiguous", (await db.AccountDiscoveryObservations.SingleAsync()).Status);
            originalCoverage = (await db.AccountDiscoveryExecutions.SingleAsync()).PersonCoverageJson;
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.ResolveAsync(observationId, request));
        }
        async Task<AccountDiscoveryPreparation> NewRun(bool retry = false)
        {
            await using var db = fixture.CreateContext();
            var campaignId = await db.CertificationCampaigns.Select(x => x.Id).SingleAsync();
            var run = new CertificationCampaignRun { CertificationCampaignId = campaignId, RunNumber = Guid.NewGuid().ToString("N") };
            db.Add(run); await db.SaveChangesAsync();
            return await Service(db, new TestActor(actorId)).PrepareAsync(run.Id, selectedPersonIds,
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] }, retryOfRunId: retry ? seed.Run : null);
        }
        var retry = await NewRun(retry: true);
        Assert.Empty(retry.AccountIds); Assert.All(retry.Coverage, row => Assert.Equal("Ambiguous", row.Status));
        var resolved = await NewRun();
        Assert.Empty(resolved.AccountIds);
        Assert.Equal("Complete", Assert.Single(resolved.Coverage, row => row.PersonId == seed.PersonPublicId).Status);
        Assert.Equal("MissingExternalAccount", Assert.Single(resolved.Coverage, row => row.PersonId == otherPersonPublicId).Status);
        Assert.Equal(0, Assert.Single(resolved.Coverage, row => row.PersonId == seed.PersonPublicId).IncludedAccounts);
        Assert.Equal(0, Assert.Single(resolved.Coverage, row => row.PersonId == otherPersonPublicId).IncludedAccounts);
        await using (var db = fixture.CreateContext())
        {
            var persisted = await Service(db).ReadRunAsync(await db.AccountDiscoveryExecutions
                .Where(x => x.PublicId == resolved.ExecutionIds.Single()).Select(x => x.CertificationCampaignRun!.PublicId).SingleAsync());
            Assert.Equal(0, Assert.Single(Assert.Single(persisted).Coverage, row => row.PersonId == otherPersonPublicId).IncludedAccounts);
            Assert.Equal(originalCoverage, (await db.AccountDiscoveryExecutions.SingleAsync(x => x.PublicId == discoveryId)).PersonCoverageJson);
            var person = await db.Persons.SingleAsync(x => x.Id == seed.Person);
            person.FirstName = "José"; await db.SaveChangesAsync(); person.FirstName = "Juan"; await db.SaveChangesAsync();
        }
        var changed = await NewRun();
        Assert.Empty(changed.AccountIds); Assert.All(changed.Coverage, row => Assert.Equal("Ambiguous", row.Status));
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.AccountOwnershipResolutions.ToArrayAsync());
        Assert.Empty(await verify.Accounts.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RevalidationDetectsPrincipalChangeAndReturnWithoutSubstitutingFrozenInput()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long mainId;
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
            var main = new Account { PersonId = seed.Person, Username = "nova\\jperez", IsMainAccount = true,
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
            db.Add(main);
            await db.SaveChangesAsync();
            db.Add(new AccountTechnicalConnection { AccountId = main.Id, ConnectorId = connector.Id,
                TechnicalConnectionId = connector.TechnicalConnectionId });
            var config = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(connector.OperationalConfigurationJson)!;
            config["accountNamePolicyExpression"] = JsonSerializer.SerializeToElement("{{mAINaCCOUNTnAME}}");
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(config);
            await db.SaveChangesAsync(); mainId = main.Id;
            Assert.Single((await Service(db).PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] })).AccountIds);
        }
        await using (var db = fixture.CreateContext())
        {
            var main = await db.Accounts.SingleAsync(x => x.Id == mainId);
            main.IsMainAccount = false; await db.SaveChangesAsync(); main.IsMainAccount = true; await db.SaveChangesAsync();
        }
        await using var verify = fixture.CreateContext();
        var result = await Service(verify).RevalidateAsync(seed.Run, false);
        Assert.Single(result.InvalidAccountIds); Assert.Equal("DependencyChanged", Assert.Single(result.Coverage).Status);
        Assert.Contains("nova", (await verify.AccountDiscoveryExecutions.SingleAsync()).PersonInputsJson);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CertificationReportsInferredUncataloguedAccountAsExcessWithoutCreatingIt()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            var audit = PartialUpdateSqlFixture.Audit(db);
            var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance,
                accessImpact: new AccessImpactService(db, audit, null!, secrets));
            var service = new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db));
            await service.ExecuteAsync(campaignId, "Manual");
        }
        await using var verify = fixture.CreateContext();
        var item = Assert.Single(await verify.CertificationItems.ToArrayAsync());
        Assert.Equal(CertificationAccessComparisonResults.Excess, item.AccessComparisonResult);
        Assert.Equal(seed.Person, item.PersonId);
        Assert.Equal(CertificationAccessKinds.PlatformAccount, item.AccessKind);
        Assert.Equal("nova\\jperez", item.AccessDisplayName);
        Assert.Null(item.AccountId);
        Assert.True(item.IsObservedAccess); Assert.False(item.IsExpectedAccess);
        Assert.Single(await verify.AccessDeviations.ToArrayAsync());
        Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
        Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal("Complete", (await verify.AccountDiscoveryExecutions.SingleAsync()).Status);
        Assert.Empty(await verify.Accounts.ToArrayAsync());
        Assert.Empty(await verify.AccountTechnicalConnections.ToArrayAsync());
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        var detail = Assert.IsType<CertificationPersonAccessDetail>(await CertificationService(verify)
            .GetPersonAccessDetailAsync(run.PublicId, seed.PersonPublicId));
        Assert.Equal(50L * 1024L * 1024L, detail.MaxEvidenceAttachmentBytes);
        Assert.Empty(detail.Accesses);
        Assert.Empty(detail.Incidents!);
        var finding = Assert.Single(detail.AccessDeviations);
        Assert.Equal(item.AccessDisplayName, finding.AccountName);
        Assert.Equal(item.PublicId, finding.ItemId);
        Assert.Equal(CertificationAccessKinds.PlatformAccount, Assert.Single(detail.Evaluations).AccessKind);
        var runResult = (await CertificationService(verify).GetRunAsync(run.PublicId))!;
        var route = Assert.Single(CertificationHierarchyProjection.SearchPersonRoutes(run.PublicId, "Juan", 1, 10,
            runResult.Evaluations, runResult.PersonResults!,
            CertificationHierarchySnapshotReader.ReadTechnicalApplications(run.ScopeSnapshotJson),
            runResult.EvidenceSources!).Items);
        var branch = Assert.IsType<CertificationHierarchyPersonAccessDetail>(await CertificationService(verify)
            .GetHierarchyPersonAccessDetailAsync(run.PublicId, route.RouteKey, seed.PersonPublicId));
        Assert.Empty(branch.Accesses);
        Assert.Empty(branch.Incidents!);
        Assert.Equal(finding.Id, Assert.Single(branch.AccessDeviations).Id);
        var discoveryEvidence = await verify.CertificationEvidencePackageItems.SingleAsync(x => x.EvidenceType == "AccountDiscoveryEvidence");
        Assert.Contains("AccountIdentityRevision", discoveryEvidence.EvidenceJson);
        Assert.Contains("RequiredVariables", discoveryEvidence.EvidenceJson);
        var generated = await new CertificationEvidencePackageService(verify, PartialUpdateSqlFixture.Audit(verify))
            .GenerateAsync(new(campaignId, "Evidencia solicitada por el administrador"));
        verify.ChangeTracker.Clear();
        var package = await verify.CertificationEvidencePackages.SingleAsync(x => x.PublicId == generated.PackageId);
        var manualEvidence = await verify.CertificationEvidencePackageItems.SingleAsync(x =>
            x.CertificationEvidencePackageId == package.Id && x.EvidenceType == "AccountDiscoveryEvidence");
        Assert.Equal(discoveryEvidence.EvidenceJson, manualEvidence.EvidenceJson);
        Assert.Equal("Sealed", package.Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CertificationWithAmbiguousOwnerStoresCoverageIncidentAndNeverReportsACompliantEmptyResult()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, collision: true);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            var audit = PartialUpdateSqlFixture.Audit(db); var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance,
                accessImpact: new AccessImpactService(db, audit, null!, secrets));
            await new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db)).ExecuteAsync(campaignId, "Manual");
        }
        await using var verify = fixture.CreateContext();
        var item = Assert.Single(await verify.CertificationItems.ToArrayAsync());
        Assert.Equal("AccountDiscovery", item.AccessKind);
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, item.AccessComparisonResult);
        Assert.Equal(seed.Person, item.PersonId);
        var connectorPlatformId = await verify.Connectors.Where(x => x.Id == seed.Connector)
            .Select(x => x.TechnicalConnection.TechnicalPlatformId).SingleAsync();
        Assert.Equal(connectorPlatformId, item.TechnicalPlatformId);
        Assert.Empty(await verify.AccessDeviations.ToArrayAsync());
        Assert.Empty(await verify.Accounts.ToArrayAsync());
        Assert.Empty(await verify.ConnectorRuns.ToArrayAsync());
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        Assert.NotEqual(CertificationEvidenceStatuses.Complete, run.EvidenceStatus);
        Assert.Equal(1, run.NotEvaluableCount);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ThreeAmbiguousExternalAccountsDoNotGiveErrorToAnUnrelatedPerson()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, collision: true);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        long unrelatedPersonId;
        await using (var db = fixture.CreateContext())
        {
            var unrelated = new Person { EmployeeNumber = "003", FirstName = "Omar", LastName = "Tra" };
            db.Persons.Add(unrelated);
            await db.SaveChangesAsync();
            unrelatedPersonId = unrelated.Id;
            await db.Database.ExecuteSqlRawAsync("UPDATE dbo.DiscoveryUsers SET Username=N'nova\\otra' WHERE Id=2; INSERT dbo.DiscoveryUsers VALUES (4,N'nova\\jperez'),(5,N'nova\\jperez');");
            var campaign = await db.CertificationCampaigns.SingleAsync();
            var applicationPublicId = await db.BusinessApplications.Where(x => x.Id == seed.Application)
                .Select(x => x.PublicId).SingleAsync();
            campaign.ScopeJson = JsonSerializer.Serialize(new
            {
                personIds = new[] { seed.PersonPublicId, unrelated.PublicId },
                businessApplicationIds = new[] { applicationPublicId }
            });
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var audit = PartialUpdateSqlFixture.Audit(db); var secrets = new TestProtector();
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance,
                accessImpact: new AccessImpactService(db, audit, null!, secrets));
            await new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
                PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: Service(db)).ExecuteAsync(campaignId, "Manual");
        }
        await using var verify = fixture.CreateContext();
        var items = await verify.CertificationItems.AsNoTracking().ToArrayAsync();
        Assert.Contains(items, item => item.PersonId == seed.Person
            && item.AccessKind == CertificationAccessKinds.AccountDiscovery
            && item.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable);
        Assert.DoesNotContain(items, item => item.PersonId == unrelatedPersonId
            && item.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable);
        Assert.Contains(items, item => item.PersonId == unrelatedPersonId
            && item.AccessComparisonResult == CertificationAccessComparisonResults.Excess);
    }

    private static async Task<Guid> ConfigureCertificationAsync(PartialUpdateSqlFixture fixture,
        (long Person, Guid PersonPublicId, long Connector, long Application, long Run) seed)
    {
        await using var db = fixture.CreateContext();
        db.SystemParameters.Add(new() { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.DiscoveryAccess(AccountId int NOT NULL, PermissionCode nvarchar(50) NOT NULL); INSERT dbo.DiscoveryAccess VALUES(1,N'SUPPORT'),(2,N'SUPPORT');");
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == seed.Connector);
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Perfiles", Kind = "SqlEntitlementTable",
            Table = "DiscoveryAccess", AccountColumn = "AccountId", AccountKey = "ExternalId", AccessColumn = "PermissionCode" };
        var config = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(connector.OperationalConfigurationJson)!;
        config["mechanisms"] = JsonSerializer.SerializeToElement(new[] { mechanism }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(config);
        var resource = new TechnicalAccessResource { Code = "SUPPORT", BusinessApplicationId = seed.Application,
            TechnicalConnectionId = connector.TechnicalConnectionId, ExternalReference = "SUPPORT", ExternalReferenceType = "SqlEntitlementTable",
            ExternalScope = string.Empty };
        db.Add(resource); await db.SaveChangesAsync();
        db.Add(new TechnicalPermission { Code = "SUPPORT", Name = "Soporte", BusinessApplicationId = seed.Application,
            ConnectorId = seed.Connector, AccessMechanismId = mechanism.Id, Action = "SqlEntitlementTable", TechnicalAccessResourceId = resource.Id });
        db.Add(new SysUser { Username = "certifier", DisplayName = "Certificador", PersonId = seed.Person, IsActive = true });
        var previousRun = await db.CertificationCampaignRuns.SingleAsync(x => x.Id == seed.Run);
        previousRun.Status = CertificationCampaignRunStatuses.PendingVerification;
        var campaign = await db.CertificationCampaigns.SingleAsync();
        campaign.Status = CertificationCampaignStatuses.Scheduled;
        campaign.OwnerPersonId = seed.Person;
        var applicationPublicId = await db.BusinessApplications.Where(x => x.Id == seed.Application).Select(x => x.PublicId).SingleAsync();
        campaign.ScopeJson = JsonSerializer.Serialize(new { personIds = new[] { seed.PersonPublicId }, businessApplicationIds = new[] { applicationPublicId } });
        await db.SaveChangesAsync(); return campaign.PublicId;
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PersonWithoutAnyLocalAccountIsDiscoveredWithoutCreatingAnAccountOrAccess()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            var service = Service(db);
            var result = await service.PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Empty(result.AccountIds); Assert.Equal("Complete", Assert.Single(result.Coverage).Status);
            var again = await service.PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal(result.AccountIds, again.AccountIds); Assert.Equal(result.ExecutionIds, again.ExecutionIds);
        }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.Accounts.ToArrayAsync());
        Assert.Empty(await verify.AccountTechnicalConnections.ToArrayAsync());
        Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToListAsync());
        Assert.Empty(await verify.AccountTechnicalRoleAssignments.ToListAsync());
        Assert.Empty(await verify.AccountTechnicalPermissionAssignments.ToListAsync());
        Assert.Empty(await verify.ExecutionQueueItems.ToListAsync());
        var execution = await verify.AccountDiscoveryExecutions.SingleAsync();
        Assert.True(execution.EnumerationComplete); Assert.Equal(3, execution.EnumeratedCount);
        Assert.Equal("Uncatalogued", (await verify.AccountDiscoveryObservations.SingleAsync()).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CollisionWithPersonOutsideScopeRemainsAmbiguousAndDoesNotCreateAccounts()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, collision: true);
        await using (var db = fixture.CreateContext())
        {
            var result = await Service(db).PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Empty(result.AccountIds); Assert.Equal("Ambiguous", Assert.Single(result.Coverage).Status);
        }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.Accounts.ToListAsync());
        Assert.Equal(2, JsonSerializer.Deserialize<Guid[]>((await verify.AccountDiscoveryObservations.SingleAsync()).CandidatePersonIdsJson)!.Length);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PersonInputRevisionIgnoresMetadataAndUnusedAttributesButDetectsChangeAndReturn()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var reader = new AccountDiscoveryInputReader(db);
        var policy = new AccountNamePolicy("{{FirstName}}");
        var original = (await reader.ReadAsync(policy, default)).Single(x => x.PersonId == seed.PersonPublicId);
        var person = await db.Persons.SingleAsync(x => x.Id == seed.Person);
        person.Notes = "Metadatos"; person.Email = "cambio@example.invalid"; await db.SaveChangesAsync();
        Assert.Equal(original.Revision, (await reader.ReadAsync(policy, default)).Single(x => x.PersonId == seed.PersonPublicId).Revision);
        person.FirstName = "Cambio"; await db.SaveChangesAsync(); person.FirstName = "Juan"; await db.SaveChangesAsync();
        Assert.NotEqual(original.Revision, (await reader.ReadAsync(policy, default)).Single(x => x.PersonId == seed.PersonPublicId).Revision);
    }

    private static AccountDiscoveryService Service(SataxisDbContext db, ICurrentSysUserService? actor = null,
        ExternalOperationErrorDiagnostics? errors = null)
    {
        var main = new MainAccountService(db, new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: PartialUpdateSqlFixture.Audit(db)), PartialUpdateSqlFixture.Audit(db));
        return new(db, new AccountPolicyService(db, main), new(db), new(db, new TestProtector(), errors),
            new(typeof(SATAxis.Worker.ExecutionQueueWorker).Assembly.Location), PartialUpdateSqlFixture.Audit(db), actor);
    }

    private static async Task<(long Person, Guid PersonPublicId, long Connector, long Application, long Run)> SeedAsync(PartialUpdateSqlFixture fixture, bool collision = false, CancellationToken ct = default)
    {
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.DiscoveryUsers (Id int PRIMARY KEY, Username nvarchar(256)); INSERT dbo.DiscoveryUsers VALUES (1,N'nova\\jperez'),(2,N'otra'),(3,N'servicio');", ct);
        var person = new Person { EmployeeNumber = "001", FirstName = "Juan", LastName = "Perez" };
        var platform = new TechnicalPlatform { Code = "DISCOVERY", Name = "SQL de prueba" };
        var application = new BusinessApplication { Code = "SAT", Name = "Aplicación de prueba" };
        var campaign = new CertificationCampaign { Name = "Descubrimiento de prueba" };
        db.AddRange(person, platform, application, campaign);
        if (collision) db.Persons.Add(new() { EmployeeNumber = "002", FirstName = "José", LastName = "Perez" });
        await db.SaveChangesAsync(ct);
        var connection = new TechnicalConnection { Code = "DISCOVERY", Name = "SQL aislado", TechnicalPlatformId = platform.Id, Type = "SqlServer",
            ConfigurationJson = JsonSerializer.Serialize(new { connectionString = db.Database.GetDbConnection().ConnectionString }) };
        db.Add(connection); await db.SaveChangesAsync(ct);
        var connector = new Connector { Code = "DISCOVERY", Name = "Identidades", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = JsonSerializer.Serialize(new { accountSource = "SqlTable", accountTable = "DiscoveryUsers", accountIdColumn = "Id", accountNameColumn = "Username",
                accountNamePolicyMode = "Custom", accountNamePolicyExpression = "nova\\{{Left(FirstName,1)}}{{LastName}}", accountNamePolicyCaseSensitive = false, accountNamePolicyRevision = Guid.NewGuid() }) };
        db.Add(connector); await db.SaveChangesAsync(ct);
        db.BusinessApplicationConnectors.Add(new() { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "DISCOVERY-" + Guid.NewGuid().ToString("N") };
        db.Add(run); await db.SaveChangesAsync(ct);
        return (person.Id, person.PublicId, connector.Id, application.Id, run.Id);
    }

    private sealed class BeforeCapture(IConnectorCaptureService inner, Func<CancellationToken, Task> before) : IConnectorCaptureService
    {
        public Task<ConnectorTestResultDto> TestAsync(Guid id, CancellationToken ct = default) => inner.TestAsync(id, ct);
        public Task<ConnectorPreviewResultDto> PreviewAsync(Guid id, int limit = 20, CancellationToken ct = default) => inner.PreviewAsync(id, limit, ct);
        public Task<ConnectorRunSummaryDto?> CaptureAsync(Guid id, RunConnectorRequest request, CancellationToken ct = default) => inner.CaptureAsync(id, request, ct);
        public async Task<CertificationEvidencePreparationResult> PrepareCertificationEvidenceAsync(CertificationScope scope, CancellationToken ct = default, bool populationResolved = false, Func<int, int, CancellationToken, Task>? progressCallback = null)
        {
            await before(ct);
            return await inner.PrepareCertificationEvidenceAsync(scope, ct, populationResolved, progressCallback);
        }
        public async Task<CertificationEvidencePreparationResult> PrepareCertificationEvidenceAsync(CertificationScope scope, IReadOnlySet<Guid> ids, CancellationToken ct = default, bool populationResolved = false, Func<int, int, CancellationToken, Task>? progressCallback = null)
        {
            await before(ct);
            return await inner.PrepareCertificationEvidenceAsync(scope, ids, ct, populationResolved, progressCallback);
        }
    }

    private sealed class TestProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => false;
        public string Protect(string? value) => value ?? "";
        public string Unprotect(string? value) => value ?? "";
    }

    private sealed class PreviewRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken,
            string? checkpointToken = null) => Task.CompletedTask;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class TestActor(Guid id) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => id;
        public string Username => "reviewer";
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL aislada";
        public string CorrelationId => "account-discovery-test";
        public string RequestPath => "/api/accountdiscoveries";
        public string HttpMethod => "POST";
    }
}
