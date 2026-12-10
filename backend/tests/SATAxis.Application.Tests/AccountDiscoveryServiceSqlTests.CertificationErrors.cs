using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task KnownAccountIsEvaluatedWhenTheNamePolicyFindsNoCandidate()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.SingleAsync(x => x.Id == seed.Connector);
            var configuration = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(connector.OperationalConfigurationJson)!;
            configuration["accountNamePolicyExpression"] = JsonSerializer.SerializeToElement("nova\\{{EmployeeNumber}}");
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(configuration);
            var platformId = await db.Connectors.Where(x => x.Id == seed.Connector)
                .Select(x => x.TechnicalConnection.TechnicalPlatformId).SingleAsync();
            var account = new Account { PersonId = seed.Person, TechnicalPlatformId = platformId,
                Username = "nova\\jperez", Status = "Active" };
            db.Accounts.Add(account);
            await db.SaveChangesAsync();
            var identity = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new TestProtector());
            Assert.NotNull(await identity.ResolveSqlAccountIdForCaptureAsync(account, connector, seed.Application, default));
            await ExecuteCertificationAsync(db, campaignId);
        }

        await using var verify = fixture.CreateContext();
        var coverage = Assert.Single(JsonSerializer.Deserialize<SATAxis.Application.AccountDiscovery.AccountDiscoveryCoverage[]>(
            (await verify.AccountDiscoveryExecutions.SingleAsync()).PersonCoverageJson)!);
        Assert.Equal("Complete", coverage.Status);
        Assert.Equal(1, coverage.IncludedAccounts);
        Assert.Empty(await verify.AccountDiscoveryObservations.ToArrayAsync());
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        var items = await verify.CertificationItems.Where(item => item.CertificationCampaignRunId == run.Id).ToArrayAsync();
        Assert.DoesNotContain(items, item => item.AccessKind == CertificationAccessKinds.AccountDiscovery);
        Assert.Contains(items, item => item.AccountId.HasValue
            && item.AccessComparisonResult == CertificationAccessComparisonResults.Excess);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccentDifferenceDoesNotPreventAccountDiscovery()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            (await db.Persons.SingleAsync(person => person.Id == seed.Person)).LastName = "Pérez";
            await db.SaveChangesAsync();
            var result = await Service(db).PrepareAsync(seed.Run, [seed.Person],
                new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
            Assert.Equal("Complete", Assert.Single(result.Coverage).Status);
            Assert.Empty(result.AccountIds);
        }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.Accounts.ToArrayAsync());
        Assert.Equal("Uncatalogued", (await verify.AccountDiscoveryObservations.SingleAsync()).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OneConnectorDiscoveryErrorIsPersistedOnceForTwoApplications()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            await RequireSupportPermissionAsync(db, seed.Person);
            var second = new BusinessApplication { Code = "OTHER", Name = "Otra aplicación" };
            db.BusinessApplications.Add(second);
            await db.SaveChangesAsync();
            db.BusinessApplicationConnectors.Add(new()
            { BusinessApplicationId = second.Id, ConnectorId = seed.Connector });
            var campaign = await db.CertificationCampaigns.SingleAsync();
            var firstPublicId = await db.BusinessApplications.Where(x => x.Id == seed.Application)
                .Select(x => x.PublicId).SingleAsync();
            campaign.ScopeJson = JsonSerializer.Serialize(new
            { personIds = new[] { seed.PersonPublicId }, businessApplicationIds = new[] { firstPublicId, second.PublicId } });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.DiscoveryUsers WHERE Id=1");
            await ExecuteCertificationAsync(db, campaignId);
        }

        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        var item = Assert.Single(await verify.CertificationItems
            .Where(x => x.CertificationCampaignRunId == run.Id && x.AccessKind == CertificationAccessKinds.AccountDiscovery)
            .ToArrayAsync());
        Assert.Null(item.BusinessApplicationId);
        var hierarchy = Assert.IsType<CertificationHierarchyNodePage>(await CertificationService(verify)
            .GetHierarchyAsync(run.PublicId, new(PageSize: 100)));
        Assert.Equal(1, Assert.Single(hierarchy.Items).Statistics.CoverageIncomplete);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("SqlTable", null)]
    [InlineData("SqlCustom", null)]
    [InlineData("SqlCustom", "no_existe")]
    [InlineData("Odbc", null)]
    [InlineData("Odbc", "no_existe")]
    public async Task EmptyTableAccountSourceCertifiesConfiguredRecipientAsAbsent(string source, string? priorExternalId)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        long accountId;
        await using (var db = fixture.CreateContext())
        {
            await RequireSupportPermissionAsync(db, seed.Person);
            var route = await db.BusinessApplicationConnectors.Include(x => x.Connector).ThenInclude(x => x.TechnicalConnection)
                .SingleAsync(x => x.ConnectorId == seed.Connector && x.BusinessApplicationId == seed.Application);
            if (source != "SqlTable")
                await ConfigureCustomCertificationSourceAsync(db, route.Connector, source == "Odbc");

            var account = new Account
            {
                PersonId = seed.Person, Username = "no_existe",
                TechnicalPlatformId = route.Connector.TechnicalConnection.TechnicalPlatformId
            };
            db.Add(account);
            await db.SaveChangesAsync();
            accountId = account.Id;
            var link = new AccountTechnicalConnection
            {
                AccountId = account.Id, ConnectorId = route.ConnectorId,
                TechnicalConnectionId = route.Connector.TechnicalConnectionId,
                ExternalAccountId = priorExternalId,
                ExternalAccountIdType = priorExternalId is null ? null : "Custom",
                ResolutionStatus = priorExternalId is null
                    ? AccountTechnicalConnectionResolutionStatuses.PendingResolution
                    : AccountTechnicalConnectionResolutionStatuses.Verified
            };
            db.Add(link);
            await db.SaveChangesAsync();
            db.ApplicationConnectorAccountRecipients.Add(new ApplicationConnectorAccountRecipient
            {
                PersonId = seed.Person, BusinessApplicationConnectorId = route.Id, AccountTechnicalConnectionId = link.Id
            });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.DiscoveryUsers;");
            await ExecuteCertificationAsync(db, campaignId);
        }
        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        var discovery = await verify.AccountDiscoveryExecutions.SingleAsync(x => x.CertificationCampaignRunId == run.Id);
        Assert.True(discovery.EnumerationComplete);
        Assert.Equal(0L, discovery.EnumeratedCount);

        var missing = Assert.Single(await verify.CertificationItems.Where(x => x.CertificationCampaignRunId == run.Id
            && x.AccountId == accountId && x.AccessKind == CertificationAccessKinds.TechnicalPermission).ToArrayAsync());
        Assert.Equal(CertificationAccessComparisonResults.Missing, missing.AccessComparisonResult);
        Assert.Equal(CertificationEvaluationReasonCodes.ExternalAccountAbsent,
            CertificationAccessEvaluationEvidenceReader.ReadEvaluationReasonCode(missing.AccessEvaluationEvidenceJson));
        Assert.Contains("enumeración completa de Cuentas", missing.EvaluationExplanation);
        var relation = await verify.AccountTechnicalConnections.SingleAsync(x => x.AccountId == accountId);
        Assert.Equal(priorExternalId, relation.ExternalAccountId);
        if (priorExternalId is null)
            Assert.NotEqual(AccountTechnicalConnectionResolutionStatuses.Verified, relation.ResolutionStatus);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());

        var service = CertificationService(verify);
        var detail = Assert.IsType<CertificationPersonAccessDetail>(
            await service.GetPersonAccessDetailAsync(run.PublicId, seed.PersonPublicId));
        var incident = Assert.Single(detail.Incidents!,
            item => item.ReasonCode == CertificationEvaluationReasonCodes.ExternalAccountAbsent);
        Assert.Equal("no_existe", incident.AccountName);
        Assert.Equal("Identidades", incident.ConnectorName);
        Assert.True(incident.AffectsResult);
        var people = Assert.IsType<CertificationPersonResultPage>(
            await service.GetPersonResultsAsync(run.PublicId, new(PageSize: 100)));
        Assert.Equal(CertificationPersonResultStatuses.CoverageIncomplete, Assert.Single(people.Items).Metrics.Status);
        var hierarchy = Assert.IsType<CertificationHierarchyNodePage>(
            await service.GetHierarchyAsync(run.PublicId, new(PageSize: 100)));
        Assert.Equal(1, Assert.Single(hierarchy.Items).Statistics.CoverageIncomplete);
        var reports = new ReportService(verify);
        var report = await reports.QueryAsync(new ReportQueryRequest(
            "CERT_CAMPAIGN_RESULTS", FiltersJson: JsonSerializer.Serialize(new
            {
                runId = run.PublicId,
                selectedColumns = "cuenta,conector,resultado,accion_recomendada"
            }), PageSize: 100));
        var reportRow = Assert.Single(report.Items, row => row["cuenta"] == "no_existe" && row["resultado"] == "Faltante");
        Assert.Equal("Identidades", reportRow["conector"]);
        const string nextStep = "Resolver la Cuenta externa receptora y obtener nueva evidencia antes de asignar permisos.";
        Assert.Equal(nextStep, reportRow["accion_recomendada"]);
        var deviations = await reports.QueryAsync(new ReportQueryRequest("CERT_DEVIATIONS",
            FiltersJson: """{"selectedColumns":"cuenta,recomendacion"}""", PageSize: 100));
        Assert.Contains(deviations.Items, row => row["cuenta"] == "no_existe" && row["recomendacion"] == nextStep);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingRecipientWithoutAccessRemainsPermissionNotObservedInCertificationReports(bool odbc)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == seed.Connector);
            await ConfigureCustomCertificationSourceAsync(db, connector, odbc);
            await RequireSupportPermissionAsync(db, seed.Person);
            var account = new Account
            {
                PersonId = seed.Person, Username = @"nova\jperez",
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId
            };
            db.Add(account);
            await db.SaveChangesAsync();
            var identity = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new TestProtector());
            Assert.Equal(account.Username, await identity.ResolveSqlAccountIdForCaptureAsync(account, connector, seed.Application, default));
            var linkId = await db.AccountTechnicalConnections.Where(x => x.AccountId == account.Id).Select(x => x.Id).SingleAsync();
            var bindingId = await db.BusinessApplicationConnectors.Where(x => x.ConnectorId == connector.Id)
                .Select(x => x.Id).SingleAsync();
            db.ApplicationConnectorAccountRecipients.Add(new()
            {
                PersonId = seed.Person, AccountTechnicalConnectionId = linkId, BusinessApplicationConnectorId = bindingId
            });
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.DiscoveryAccess;");
            await ExecuteCertificationAsync(db, campaignId);
        }

        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        var discovery = await verify.AccountDiscoveryExecutions.SingleAsync(x => x.CertificationCampaignRunId == run.Id);
        Assert.True(discovery.EnumerationComplete);
        Assert.Equal(3L, discovery.EnumeratedCount);
        var finding = await verify.CertificationItems.SingleAsync(x => x.CertificationCampaignRunId == run.Id
            && x.AccessKind == CertificationAccessKinds.TechnicalPermission);
        Assert.Equal(CertificationAccessComparisonResults.Missing, finding.AccessComparisonResult);
        Assert.Equal(CertificationEvaluationReasonCodes.PermissionNotObserved,
            CertificationAccessEvaluationEvidenceReader.ReadEvaluationReasonCode(finding.AccessEvaluationEvidenceJson));
        Assert.NotNull(finding.AccountId);
        var reportedAccount = await verify.Accounts.SingleAsync(x => x.Id == finding.AccountId);
        var detail = Assert.IsType<CertificationPersonAccessDetail>(
            await CertificationService(verify).GetPersonAccessDetailAsync(run.PublicId, seed.PersonPublicId));
        Assert.DoesNotContain(detail.Incidents!,
            item => item.ReasonCode == CertificationEvaluationReasonCodes.ExternalAccountAbsent);
        var hierarchy = Assert.IsType<CertificationHierarchyNodePage>(
            await CertificationService(verify).GetHierarchyAsync(run.PublicId, new(PageSize: 100)));
        Assert.Equal(0, Assert.Single(hierarchy.Items).Statistics.CoverageIncomplete);

        var reports = new ReportService(verify);
        var report = await reports.QueryAsync(new ReportQueryRequest("CERT_CAMPAIGN_RESULTS",
            FiltersJson: JsonSerializer.Serialize(new { runId = run.PublicId, selectedColumns = "cuenta,resultado,accion_recomendada" }),
            PageSize: 100));
        var reportRow = Assert.Single(report.Items, row => row["cuenta"] == reportedAccount.Username && row["resultado"] == "Faltante");
        var deviations = await reports.QueryAsync(new ReportQueryRequest("CERT_DEVIATIONS",
            FiltersJson: """{"selectedColumns":"cuenta,recomendacion"}""", PageSize: 100));
        Assert.Contains(deviations.Items, row => row["cuenta"] == reportedAccount.Username
            && row["recomendacion"] == reportRow["accion_recomendada"]);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CertificationKeepsAnExactAbsenceAndValidAccessesWhenAnIndependentSourceFails(bool odbc)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE dbo.EmptyDiscoveryUsers (Id int PRIMARY KEY, Username nvarchar(256));
                INSERT dbo.DiscoveryAccess VALUES(1,N'EXCESS');
                """);
            var current = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == seed.Connector);
            await ConfigureCustomCertificationSourceAsync(db, current, odbc);
            var absent = NewConnector("ABSENT", "EmptyDiscoveryUsers");
            var failed = NewConnector("FAILED", "UnavailableDiscoveryUsers");
            db.AddRange(absent, failed);
            await db.SaveChangesAsync();

            await RequireSupportPermissionAsync(db, seed.Person);
            await AddPermissionAsync(current, "EXCESS", required: false);
            await AddPermissionAsync(absent, "ABSENT", required: true);
            await AddPermissionAsync(failed, "FAILED", required: true);
            await AddRecipientAsync(current, @"nova\jperez", exists: true);
            await AddRecipientAsync(absent, "cuenta_ausente", exists: false);
            await AddRecipientAsync(failed, "cuenta_sin_evidencia", exists: false);
            await ExecuteCertificationAsync(db, campaignId);

            Connector NewConnector(string code, string accountTable) => new()
            {
                Code = code, Name = "Conector " + code, TechnicalConnectionId = current.TechnicalConnectionId,
                OperationalConfigurationJson = current.OperationalConfigurationJson.Replace("DiscoveryUsers", accountTable, StringComparison.Ordinal)
            };

            async Task AddPermissionAsync(Connector connector, string code, bool required)
            {
                var mechanism = Assert.Single(ConnectorAccessMechanisms.Read(connector));
                var resource = new TechnicalAccessResource
                {
                    Code = code, BusinessApplicationId = seed.Application, TechnicalConnectionId = connector.TechnicalConnectionId,
                    ExternalReference = code, ExternalReferenceType = mechanism.Kind, ExternalScope = string.Empty
                };
                db.Add(resource);
                await db.SaveChangesAsync();
                var permission = new TechnicalPermission
                {
                    Code = code, Name = "Permiso " + code, BusinessApplicationId = seed.Application, ConnectorId = connector.Id,
                    AccessMechanismId = mechanism.Id, Action = mechanism.Kind, TechnicalAccessResourceId = resource.Id
                };
                db.Add(permission);
                await db.SaveChangesAsync();
                if (!required) return;
                var roleId = await db.LaborRoles.Where(x => x.Code == "LR-DISCOVERY-SUPPORT").Select(x => x.Id).SingleAsync();
                db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = roleId, TechnicalPermissionId = permission.Id });
                await db.SaveChangesAsync();
            }

            async Task AddRecipientAsync(Connector connector, string username, bool exists)
            {
                var binding = await db.BusinessApplicationConnectors.SingleOrDefaultAsync(x => x.ConnectorId == connector.Id);
                if (binding is null)
                {
                    binding = new() { ConnectorId = connector.Id, BusinessApplicationId = seed.Application };
                    db.Add(binding);
                }
                var account = new Account
                {
                    PersonId = seed.Person, Username = username, TechnicalPlatformId = current.TechnicalConnection.TechnicalPlatformId
                };
                db.Add(account);
                await db.SaveChangesAsync();
                if (exists)
                {
                    var identity = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new TestProtector());
                    Assert.Equal(username, await identity.ResolveSqlAccountIdForCaptureAsync(account, connector, seed.Application, default));
                }
                else
                {
                    db.Add(new AccountTechnicalConnection
                    {
                        AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId
                    });
                    await db.SaveChangesAsync();
                }
                var link = await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == account.Id);
                db.Add(new ApplicationConnectorAccountRecipient
                {
                    PersonId = seed.Person, BusinessApplicationConnectorId = binding.Id, AccountTechnicalConnectionId = link.Id
                });
                await db.SaveChangesAsync();
            }
        }

        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        var items = await verify.CertificationItems.Where(x => x.CertificationCampaignRunId == run.Id
            && x.AccessKind == CertificationAccessKinds.TechnicalPermission).ToDictionaryAsync(x => x.AccessCode);
        Assert.Equal(CertificationAccessComparisonResults.Compliant, items["SUPPORT"].AccessComparisonResult);
        Assert.Equal(CertificationAccessComparisonResults.Excess, items["EXCESS"].AccessComparisonResult);
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, items["FAILED"].AccessComparisonResult);
        Assert.Equal(CertificationAccessComparisonResults.Missing, items["ABSENT"].AccessComparisonResult);
        Assert.Equal(CertificationEvaluationReasonCodes.ExternalAccountAbsent,
            CertificationAccessEvaluationEvidenceReader.ReadEvaluationReasonCode(items["ABSENT"].AccessEvaluationEvidenceJson));
    }

    private static async Task ConfigureCustomCertificationSourceAsync(SataxisDbContext db, Connector connector, bool odbc)
    {
        if (odbc)
        {
            var sql = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
            connector.TechnicalConnection.Type = TechnicalConnectionTypes.GenericOdbc;
            connector.TechnicalConnection.ConfigurationJson = "{}";
            db.Add(new TechnicalConnectionParameter
            {
                TechnicalConnectionId = connector.TechnicalConnectionId,
                Key = OdbcConnectorTransport.ConnectionStringKey,
                IsSensitive = true,
                Value = $"Driver={{ODBC Driver 17 for SQL Server}};Server={sql.DataSource};Database={sql.InitialCatalog};Trusted_Connection=Yes;TrustServerCertificate=Yes;"
            });
        }

        const string inventory = "SELECT u.Username AS UserName, u.Username AS ExternalAccountId, N'SAT' AS ApplicationCode, "
            + "a.PermissionCode AS AccessCode FROM dbo.DiscoveryUsers u JOIN dbo.DiscoveryAccess a ON a.AccountId=u.Id";
        var mechanism = Assert.Single(ConnectorAccessMechanisms.Read(connector)) with
        {
            Kind = "SqlCustomCommand",
            AccessQuery = inventory,
            ScopedAccessQuery = inventory + " WHERE u.Username IN ({{SATAxisExternalAccountIdParameters}})"
        };
        var config = JsonNode.Parse(connector.OperationalConfigurationJson)!.AsObject();
        config["accountSource"] = "Custom";
        config["externalAccountIdType"] = "Custom";
        config["accountEnumerationQuery"] = "SELECT Username AS ExternalAccountId, Username AS AccountName FROM dbo.DiscoveryUsers";
        const string lookup = "SELECT Username AS ExternalAccountId, Username AS ResolvedAccountName FROM dbo.DiscoveryUsers WHERE Username=";
        config["lookupByNameCommandTemplate"] = lookup + "@UserName";
        config["lookupByExternalIdCommandTemplate"] = lookup + "@ExternalAccountId";
        config["mechanisms"] = JsonSerializer.SerializeToNode(new[] { mechanism }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        connector.OperationalConfigurationJson = config.ToJsonString();

        var permission = await db.TechnicalPermissions.Include(x => x.TechnicalAccessResource)
            .SingleAsync(x => x.ConnectorId == connector.Id && x.Code == "SUPPORT");
        permission.Action = mechanism.Kind;
        permission.TechnicalAccessResource!.ExternalReferenceType = mechanism.Kind;
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MissingExternalAccountAfterCompleteEnumerationIsPersonError()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            await RequireSupportPermissionAsync(db, seed.Person);
            await db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.DiscoveryUsers WHERE Id=1");
            await ExecuteCertificationAsync(db, campaignId);
        }

        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        var coverage = Assert.Single(JsonSerializer.Deserialize<SATAxis.Application.AccountDiscovery.AccountDiscoveryCoverage[]>(
            (await verify.AccountDiscoveryExecutions.SingleAsync()).PersonCoverageJson)!);
        Assert.Equal("MissingExternalAccount", coverage.Status);
        Assert.Contains("No se identificó una Cuenta externa atribuida", coverage.Message);
        var item = Assert.Single(await verify.CertificationItems.Where(x => x.CertificationCampaignRunId == run.Id
            && x.AccessKind == CertificationAccessKinds.AccountDiscovery).ToArrayAsync());
        Assert.Equal(CertificationAccessKinds.AccountDiscovery, item.AccessKind);
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, item.AccessComparisonResult);
        Assert.Contains("No se identificó una Cuenta externa atribuida", item.EvaluationExplanation);
        Assert.Empty(await verify.Accounts.ToArrayAsync());

        var service = CertificationService(verify);
        var people = Assert.IsType<CertificationPersonResultPage>(await service.GetPersonResultsAsync(run.PublicId, new(PageSize: 100)));
        Assert.Equal(1, people.Counts.CoverageIncomplete);
        Assert.Equal(0, people.Counts.NoApplicableAccess);
        Assert.Equal(CertificationPersonResultStatuses.CoverageIncomplete, Assert.Single(people.Items).Metrics.Status);
        var hierarchy = Assert.IsType<CertificationHierarchyNodePage>(await service.GetHierarchyAsync(run.PublicId, new(PageSize: 100)));
        Assert.Equal(1, Assert.Single(hierarchy.Items).Statistics.CoverageIncomplete);
        var detail = Assert.IsType<CertificationPersonAccessDetail>(await service.GetPersonAccessDetailAsync(run.PublicId, seed.PersonPublicId));
        Assert.Contains(detail.Incidents!, incident => incident.Message.Contains("No se identificó una Cuenta externa atribuida"));
        var connectorId = Guid.ParseExact(item.AccessCode["DISCOVERY_".Length..], "N");
        var connectorName = await verify.Connectors.Where(x => x.PublicId == connectorId).Select(x => x.Name).SingleAsync();
        Assert.Contains(detail.Incidents!, incident => incident.ConnectorName == connectorName);
        Assert.Equal(connectorName, CertificationAccessEvaluationEvidenceReader.ReadConnectorName(item.AccessEvaluationEvidenceJson));

        var historicalEvidence = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(item.AccessEvaluationEvidenceJson)!;
        Assert.True(historicalEvidence.Remove("connectorName"));
        item.AccessEvaluationEvidenceJson = JsonSerializer.Serialize(historicalEvidence);
        await verify.SaveChangesAsync();
        var historicalDetail = Assert.IsType<CertificationPersonAccessDetail>(
            await service.GetPersonAccessDetailAsync(run.PublicId, seed.PersonPublicId));
        Assert.Contains(historicalDetail.Incidents!, incident => incident.ConnectorName == connectorName);

        item.AccessKind = CertificationAccessKinds.EvidenceCoverage;
        item.AccessCode = $"EVIDENCE_{connectorId:N}";
        await verify.SaveChangesAsync();
        var historicalEvidenceDetail = Assert.IsType<CertificationPersonAccessDetail>(
            await service.GetPersonAccessDetailAsync(run.PublicId, seed.PersonPublicId));
        Assert.Contains(historicalEvidenceDetail.Incidents!, incident => incident.ConnectorName == connectorName);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MissingExternalAccountWithoutExpectedAccessDoesNotCreatePersonError()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.DiscoveryUsers WHERE Id=1");
            await ExecuteCertificationAsync(db, campaignId);
        }

        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        var execution = await verify.AccountDiscoveryExecutions.SingleAsync();
        var coverage = Assert.Single(JsonSerializer.Deserialize<SATAxis.Application.AccountDiscovery.AccountDiscoveryCoverage[]>(
            execution.PersonCoverageJson)!);
        Assert.Equal("Complete", execution.Status);
        Assert.Equal("Complete", coverage.Status);
        Assert.Equal(0, coverage.IncludedAccounts);
        Assert.Contains("No tiene accesos esperados", coverage.Message);
        Assert.DoesNotContain(await verify.CertificationItems.Where(x => x.CertificationCampaignRunId == run.Id).ToArrayAsync(),
            item => item.AccessKind == CertificationAccessKinds.AccountDiscovery);
        var service = CertificationService(verify);
        var people = Assert.IsType<CertificationPersonResultPage>(await service.GetPersonResultsAsync(run.PublicId, new(PageSize: 100)));
        Assert.Equal(0, people.Counts.CoverageIncomplete);
        Assert.Equal(1, people.Counts.NoApplicableAccess);
        var hierarchy = Assert.IsType<CertificationHierarchyNodePage>(await service.GetHierarchyAsync(run.PublicId,
            new(PageSize: 100)));
        Assert.DoesNotContain(hierarchy.Items, node => node.Statistics.CoverageIncomplete > 0);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnrelatedMissingAccountDoesNotHideExcessFromAnotherConnector()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.EmptyDiscoveryUsers (Id int PRIMARY KEY, Username nvarchar(256));");
            var emptyConnector = await db.Connectors.SingleAsync(x => x.Id == seed.Connector);
            var observedConnector = new Connector { Code = "DISCOVERY-OBSERVED", Name = "Identidades observadas",
                TechnicalConnectionId = emptyConnector.TechnicalConnectionId,
                OperationalConfigurationJson = emptyConnector.OperationalConfigurationJson };
            db.Add(observedConnector);
            await db.SaveChangesAsync();
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = seed.Application,
                ConnectorId = observedConnector.Id });
            var emptyConfiguration = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                emptyConnector.OperationalConfigurationJson)!;
            emptyConfiguration["accountTable"] = JsonSerializer.SerializeToElement("EmptyDiscoveryUsers");
            emptyConnector.OperationalConfigurationJson = JsonSerializer.Serialize(emptyConfiguration);
            await db.SaveChangesAsync();
            await ExecuteCertificationAsync(db, campaignId);
        }

        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        var emptyExecution = await verify.AccountDiscoveryExecutions.SingleAsync(x => x.ConnectorId == seed.Connector);
        var emptyCoverage = Assert.Single(JsonSerializer.Deserialize<SATAxis.Application.AccountDiscovery.AccountDiscoveryCoverage[]>(
            emptyExecution.PersonCoverageJson)!);
        Assert.Equal("Complete", emptyCoverage.Status);
        Assert.Equal(0, emptyCoverage.IncludedAccounts);
        var items = await verify.CertificationItems.Where(x => x.CertificationCampaignRunId == run.Id).ToArrayAsync();
        Assert.Contains(items, item => item.AccessComparisonResult == CertificationAccessComparisonResults.Excess);
        Assert.DoesNotContain(items, item => item.AccessKind == CertificationAccessKinds.AccountDiscovery);
        var people = Assert.IsType<CertificationPersonResultPage>(await CertificationService(verify)
            .GetPersonResultsAsync(run.PublicId, new(PageSize: 100)));
        Assert.Equal(0, people.Counts.CoverageIncomplete);
        Assert.Equal(1, people.Counts.WithFindings);
    }

    private static async Task RequireSupportPermissionAsync(SataxisDbContext db, long personId)
    {
        var role = new LaborRole { Code = "LR-DISCOVERY-SUPPORT", Name = "Soporte requerido" };
        db.Add(role);
        await db.SaveChangesAsync();
        var permissionId = await db.TechnicalPermissions.Where(x => x.Code == "SUPPORT").Select(x => x.Id).SingleAsync();
        db.AddRange(new PersonAdditionalLaborRoleAssignment { PersonId = personId, LaborRoleId = role.Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = role.Id, TechnicalPermissionId = permissionId });
        await db.SaveChangesAsync();
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FailedConnectorEnumerationWithoutLocalAccountsIsPersonError()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.DiscoveryUsers");
            await ExecuteCertificationAsync(db, campaignId);
        }

        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        var item = Assert.Single(await verify.CertificationItems.Where(x => x.CertificationCampaignRunId == run.Id).ToArrayAsync());
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, item.AccessComparisonResult);
        Assert.Contains("No se pudo completar la enumeración de identidades", item.EvaluationExplanation);
        var people = Assert.IsType<CertificationPersonResultPage>(
            await CertificationService(verify).GetPersonResultsAsync(run.PublicId, new(PageSize: 100)));
        Assert.Equal(1, people.Counts.CoverageIncomplete);
        Assert.Equal(0, people.Counts.NoApplicableAccess);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task InvalidAccountPolicyWithoutLocalAccountsIsPersonError()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            var connector = await db.Connectors.SingleAsync(x => x.Id == seed.Connector);
            var configuration = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(connector.OperationalConfigurationJson)!;
            configuration["accountNamePolicyExpression"] = JsonSerializer.SerializeToElement("{{UnknownFunction(FirstName)}}");
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(configuration);
            await db.SaveChangesAsync();
            await ExecuteCertificationAsync(db, campaignId);
        }

        await using var verify = fixture.CreateContext();
        var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
        var coverage = Assert.Single(JsonSerializer.Deserialize<SATAxis.Application.AccountDiscovery.AccountDiscoveryCoverage[]>(
            (await verify.AccountDiscoveryExecutions.SingleAsync()).PersonCoverageJson)!);
        Assert.Equal("InvalidPolicy", coverage.Status);
        var item = Assert.Single(await verify.CertificationItems.Where(x => x.CertificationCampaignRunId == run.Id).ToArrayAsync());
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable, item.AccessComparisonResult);
        Assert.Contains("política", item.EvaluationExplanation, StringComparison.OrdinalIgnoreCase);
        var people = Assert.IsType<CertificationPersonResultPage>(
            await CertificationService(verify).GetPersonResultsAsync(run.PublicId, new(PageSize: 100)));
        Assert.Equal(1, people.Counts.CoverageIncomplete);
    }

    private static CertificationCampaignApplicationService CertificationService(SataxisDbContext db, bool resolveDimensions = false)
    {
        var audit = PartialUpdateSqlFixture.Audit(db);
        var secrets = new TestProtector();
        var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
            NullLogger<ConnectorCaptureService>.Instance, accessImpact: new AccessImpactService(db, audit, null!, secrets));
        return new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
            PartialUpdateSqlFixture.CurrentUser(),
            scopeResolver: resolveDimensions ? new CertificationScopeResolver(db, new EnterpriseLookupService(db)) : null,
            accountDiscovery: Service(db));
    }

    private static async Task ExecuteCertificationAsync(SataxisDbContext db, Guid campaignId)
    {
        await CertificationService(db).ExecuteAsync(campaignId, "Manual");
    }
}
