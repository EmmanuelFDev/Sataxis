using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class CertificationAccountAbsenceEvidenceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomInventoryWithoutRowsProvesScopedAndFullAbsence(bool odbc)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.CustomCoverageUsers (UserName nvarchar(128) NOT NULL PRIMARY KEY, ExternalId nvarchar(128) NOT NULL UNIQUE);
            CREATE TABLE dbo.CustomCoverageAccess (UserName nvarchar(128) NOT NULL, PermissionCode nvarchar(128) NOT NULL);
            INSERT dbo.CustomCoverageUsers VALUES (N'sinroles', N'cuenta-original'), (N'conroles', N'cuenta-con-acceso');
            """);

        var platform = new TechnicalPlatform { Code = "CUSTOM-EMPTY-PLATFORM", Name = "Plataforma SQL" };
        var application = new BusinessApplication { Code = "CUSTOM-EMPTY-APP", Name = "Aplicación SQL" };
        var person = new Person { EmployeeNumber = "CUSTOM-EMPTY-PERSON", FirstName = "Cuenta", LastName = "Vacía" };
        var personWithAccess = new Person { EmployeeNumber = "CUSTOM-PRESENT-PERSON", FirstName = "Cuenta", LastName = "Con acceso" };
        db.AddRange(platform, application, person, personWithAccess);
        await db.SaveChangesAsync();

        var connectionString = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(db.Database.GetConnectionString());
        var configuration = odbc
            ? new Dictionary<string, string> { ["odbcConnectionString"] =
                $"Driver={{ODBC Driver 17 for SQL Server}};Server={connectionString.DataSource};Database={connectionString.InitialCatalog};Trusted_Connection=Yes;TrustServerCertificate=Yes;" }
            : new Dictionary<string, string> { ["connectionString"] = connectionString.ConnectionString };
        var connection = new TechnicalConnection
        {
            Code = "CUSTOM-EMPTY-CONNECTION", Name = "Conexión SQL",
            TechnicalPlatformId = platform.Id,
            Type = odbc ? TechnicalConnectionTypes.GenericOdbc : TechnicalConnectionTypes.SqlServer,
            ConfigurationJson = JsonSerializer.Serialize(configuration)
        };
        db.Add(connection);
        await db.SaveChangesAsync();

        const string inventory = "SELECT u.UserName, u.ExternalId AS ExternalAccountId, N'CUSTOM-EMPTY-APP' AS ApplicationCode, a.PermissionCode AS AccessCode "
            + "FROM dbo.CustomCoverageAccess a JOIN dbo.CustomCoverageUsers u ON u.UserName=a.UserName";
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Accesos",
            Kind = odbc ? "SqlCustomCommand" : "SqlEntitlementTable",
            Table = "CustomCoverageAccess", AccountColumn = "UserName", AccessColumn = "PermissionCode",
            AccessQuery = inventory,
            ScopedAccessQuery = inventory + " WHERE u.ExternalId IN ({{SATAxisExternalAccountIdParameters}})" };
        var connector = new Connector
        {
            Code = "CUSTOM_EMPTY_CONNECTOR", Name = "Conector SQL",
            TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = JsonSerializer.Serialize(new
            {
                accountSource = "Custom",
                lookupByNameCommandTemplate = "SELECT TOP (2) ExternalId AS ExternalAccountId, UserName AS ResolvedAccountName FROM dbo.CustomCoverageUsers WHERE UserName=@UserName",
                lookupByExternalIdCommandTemplate = "SELECT TOP (2) ExternalId AS ExternalAccountId, UserName AS ResolvedAccountName FROM dbo.CustomCoverageUsers WHERE ExternalId=@ExternalAccountId",
                mechanisms = new[] { mechanism }
            })
        };
        var account = new Account
        {
            PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "sinroles"
        };
        var accountWithAccess = new Account
        {
            PersonId = personWithAccess.Id, TechnicalPlatformId = platform.Id, Username = "conroles"
        };
        db.AddRange(connector, account, accountWithAccess);
        await db.SaveChangesAsync();
        db.BusinessApplicationConnectors.Add(new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id, ConnectorId = connector.Id
        });
        var resource = new TechnicalAccessResource
        {
            Code = "CUSTOM-EMPTY-RESOURCE",
            TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id,
            ExternalReference = "LEER", ExternalReferenceType = mechanism.Kind, ExternalScope = string.Empty
        };
        db.TechnicalAccessResources.Add(resource);
        await db.SaveChangesAsync();
        var permission = new TechnicalPermission
        {
            Code = "CUSTOM-EMPTY-PERMISSION", Name = "Lectura",
            TechnicalAccessResourceId = resource.Id, BusinessApplicationId = application.Id,
            ConnectorId = connector.Id, AccessMechanismId = mechanism.Id, Action = mechanism.Kind
        };
        db.TechnicalPermissions.Add(permission);
        await db.SaveChangesAsync();
        var assignment = new AccountTechnicalPermissionAssignment
        {
            AccountId = account.Id, TechnicalPermissionId = permission.Id,
            ObservedState = TechnicalAccessAssignmentStates.Present
        };
        db.AccountTechnicalPermissionAssignments.Add(assignment);
        await db.SaveChangesAsync();
        db.AccountTechnicalPermissionAssignmentSources.Add(new AccountTechnicalPermissionAssignmentSource
        {
            AccountTechnicalPermissionAssignmentId = assignment.Id,
            SourceCategory = TechnicalAccessAssignmentSourceCategories.Observation,
            SourceType = TechnicalAccessAssignmentSourceTypes.Connector,
            SourceReference = "Connector:CUSTOM_EMPTY_CONNECTOR"
        });
        await db.SaveChangesAsync();

        var secrets = new PlainSecretProtector();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var impact = new AccessImpactService(db, audit, null!, secrets);
        var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
            NullLogger<ConnectorCaptureService>.Instance, accessImpact: impact);
        var scope = CertificationScope.All with
        {
            AccountIds = new HashSet<long> { account.Id, accountWithAccess.Id },
            TechnicalPlatformIds = new HashSet<long> { platform.Id },
            BusinessApplicationIds = new HashSet<long> { application.Id }
        };
        var scoped = await capture.PrepareCertificationEvidenceAsync(scope, populationResolved: true);
        Assert.True(scoped.Succeeded, string.Join("; ", scoped.Errors));
        var scopedSource = Assert.Single(scoped.Sources);
        Assert.Equal(0, scopedSource.RecordsRead);
        Assert.Equal(ConnectorRunStatuses.Completed, scopedSource.Status);
        Assert.Equal(new[] { account.Id, accountWithAccess.Id }.Order(), scopedSource.AbsenceAccountIds);
        Assert.True(scopedSource.AbsenceEvidenceComplete);

        await using (var verify = fixture.CreateContext())
        {
            Assert.Equal(TechnicalAccessAssignmentStates.Absent,
                (await verify.AccountTechnicalPermissionAssignments.AsNoTracking()
                    .SingleAsync(x => x.Id == assignment.Id)).ObservedState);
        }

        var full = await capture.PrepareCertificationEvidenceAsync(CertificationScope.All, populationResolved: false);
        Assert.True(full.Succeeded, string.Join("; ", full.Errors));
        var fullSource = Assert.Single(full.Sources);
        Assert.Equal(0, fullSource.RecordsRead);
        Assert.Equal(ConnectorRunStatuses.Completed, fullSource.Status);
        Assert.True(fullSource.AbsenceEvidenceComplete);

        await db.Database.ExecuteSqlRawAsync("INSERT dbo.CustomCoverageAccess VALUES (N'conroles', N'LEER');");
        var mixed = await capture.PrepareCertificationEvidenceAsync(scope, populationResolved: true);
        Assert.True(mixed.Succeeded, string.Join("; ", mixed.Errors));
        var mixedSource = Assert.Single(mixed.Sources);
        Assert.Equal(1, mixedSource.RecordsRead);
        Assert.Equal(new[] { account.Id, accountWithAccess.Id }.Order(), mixedSource.AbsenceAccountIds);
        var mixedRunId = await db.ConnectorRuns.AsNoTracking()
            .Where(run => run.PublicId == mixedSource.RunId).Select(run => run.Id).SingleAsync();
        Assert.DoesNotContain(await db.ConnectorSyncWarnings.AsNoTracking()
            .Where(x => x.ConnectorRunId == mixedRunId)
            .Select(x => x.Code).ToListAsync(), code => code == ConnectorCaptureWarningCodes.IncompleteCoverage);

        await db.Database.ExecuteSqlRawAsync("DELETE FROM dbo.CustomCoverageUsers WHERE UserName = N'sinroles';");
        var neverFound = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "no_existe" };
        db.Accounts.Add(neverFound);
        await db.SaveChangesAsync();
        var absenceScope = scope with { AccountIds = new HashSet<long> { account.Id, neverFound.Id } };
        var absent = await capture.PrepareCertificationEvidenceAsync(absenceScope, populationResolved: true);
        Assert.True(absent.Succeeded, string.Join("; ", absent.Errors));
        var source = Assert.Single(absent.Sources);
        Assert.Equal(0, source.RecordsRead);
        Assert.Empty(source.AbsenceAccountIds!);
        Assert.Equal(2, source.ConfirmedAbsentAccounts!.Count);
        foreach (var absentAccount in new[] { account, neverFound })
        {
            var proof = Assert.Single(source.ConfirmedAbsentAccounts, row => row.AccountId == absentAccount.Id);
            var recipient = new CertificationRecipientResolutionSnapshot("Resolved", "", application.PublicId, application.Code,
                application.Name, connector.PublicId, connector.Code, connector.Name, 1, absentAccount.PublicId,
                absentAccount.Username, "NotFound", proof.ExternalAccountId, proof.ExternalAccountIdType, proof.ExternalScope);
            var fact = new CertificationAccessFact(person.Id, absentAccount.Id, null, null, null, platform.Id, application.Id,
                CertificationAccessKinds.TechnicalPermission, permission.Id, permission.Code, permission.Name, "Medium", false,
                [new("FormalPositionRole", 1, "Prueba", "Prueba", "Permiso requerido", CertificationExpectedStates.Required)], [],
                EvidenceAvailable: false, RecipientResolution: recipient);
            Assert.True(CertificationEvidenceSourceEvaluator.ConfirmsExternalAccountAbsence(source, fact));
            var evaluated = Assert.Single(new CertificationEvaluationEngine().Evaluate(
                [fact with { ExternalAccountAbsenceConfirmed = true }], CertificationScope.All));
            Assert.Equal(CertificationEvaluationReasonCodes.ExternalAccountAbsent, evaluated.EvaluationReasonCode);
            Assert.Equal("Missing", evaluated.AccessComparisonResult);
        }
        Assert.Empty(Assert.Single(source.ConfirmedAbsentAccounts, row => row.AccountId == neverFound.Id).ExternalAccountId);

        var historicalSnapshots = db.ConnectorRawSnapshots.AsNoTracking()
            .Where(row => row.ConnectorRun!.PublicId == source.RunId).OrderBy(row => row.Id).Select(row => row.ContentJson);
        var frozenAbsence = await historicalSnapshots.ToArrayAsync();
        Assert.NotEmpty(frozenAbsence);
        var accountScope = scope with { AccountIds = new HashSet<long> { account.Id } };
        await db.Database.ExecuteSqlRawAsync("""
            INSERT dbo.CustomCoverageUsers VALUES (N'sinroles', N'cuenta-original');
            INSERT dbo.CustomCoverageAccess VALUES (N'sinroles', N'LEER');
            """);

        var restored = await capture.PrepareCertificationEvidenceAsync(accountScope, populationResolved: true);
        Assert.True(restored.Succeeded, string.Join("; ", restored.Errors));
        var restoredSource = Assert.Single(restored.Sources);
        Assert.Equal(1, restoredSource.RecordsRead);
        Assert.Empty(restoredSource.ConfirmedAbsentAccounts ?? []);
        Assert.Equal(TechnicalAccessAssignmentStates.Present, await db.AccountTechnicalPermissionAssignments.AsNoTracking()
            .Where(row => row.Id == assignment.Id).Select(row => row.ObservedState).SingleAsync());

        await db.Database.ExecuteSqlRawAsync("UPDATE dbo.CustomCoverageUsers SET ExternalId=N'cuenta-nueva' WHERE UserName=N'sinroles';");
        var recreated = await impact.ResolveSqlAccountForCaptureAsync(account, connector, application.Id, default);
        Assert.Null(recreated.ExternalAccountId);
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Recreated, recreated.ObservationStatus);
        var link = await db.AccountTechnicalConnections.AsNoTracking()
            .SingleAsync(row => row.AccountId == account.Id && row.ConnectorId == connector.Id);
        Assert.Equal("cuenta-original", link.ExternalAccountId);
        Assert.False(await db.AccountTechnicalConnections.AnyAsync(row => row.ExternalAccountId == "cuenta-nueva"));
        Assert.Equal(3, await db.Accounts.CountAsync());
        Assert.Equal(frozenAbsence, await historicalSnapshots.ToArrayAsync());

        var invalid = System.Text.Json.Nodes.JsonNode.Parse(connector.OperationalConfigurationJson)!;
        invalid["lookupByNameCommandTemplate"] =
            "SELECT UserName AS ColumnaIncorrecta FROM dbo.CustomCoverageUsers WHERE UserName=@UserName";
        connector.OperationalConfigurationJson = invalid.ToJsonString();
        await db.SaveChangesAsync();
        var invalidScope = absenceScope with { AccountIds = new HashSet<long> { neverFound.Id } };
        var rejected = await capture.PrepareCertificationEvidenceAsync(invalidScope, populationResolved: true);
        Assert.False(rejected.Succeeded);
        Assert.Empty(Assert.Single(rejected.Sources).ConfirmedAbsentAccounts ?? []);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PartialCaptureProvesOnlyExactAccountAbsenceAndDoesNotCreateRevocation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long capturedAccountId;
        long missingAccountId;
        long capturedPersonId;
        long missingPersonId;
        long connectorId;
        long platformId;
        long applicationId;
        long presentPermissionId;
        long missingPermissionId;
        CertificationEvidenceSourceResult source;

        await using (var db = fixture.CreateContext())
        {
            var platform = new TechnicalPlatform { Code = "ABSENCE-SQL", Name = "Plataforma de prueba" };
            var application = new BusinessApplication { Code = "ABSENCE-APP", Name = "Aplicación de prueba" };
            var capturedPerson = new Person { EmployeeNumber = "ABS-1", FirstName = "Julián", LastName = "Acosta", Email = "julian@example.invalid" };
            var missingPerson = new Person { EmployeeNumber = "ABS-2", FirstName = "Otra", LastName = "Persona", Email = "otra@example.invalid" };
            db.AddRange(platform, application, capturedPerson, missingPerson);
            await db.SaveChangesAsync();

            var connection = new TechnicalConnection
            {
                Code = "ABSENCE-CONNECTION", Name = "Conexión de prueba",
                TechnicalPlatformId = platform.Id, Type = TechnicalConnectionTypes.SqlServer,
                ConfigurationJson = JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString() })
            };
            await db.Database.ExecuteSqlRawAsync("CREATE TABLE dbo.AbsenceAccounts (Id int NOT NULL PRIMARY KEY, UserName nvarchar(128) NOT NULL UNIQUE); INSERT dbo.AbsenceAccounts VALUES (1,N'jacosta');");
            var resource = new TechnicalAccessResource
            {
                Code = "ABSENCE-RESOURCE",
                ExternalReference = "PERM_PRESENT",
                BusinessApplicationId = application.Id, TechnicalConnectionId = connection.Id
            };
            db.Add(connection);
            await db.SaveChangesAsync();
            resource.TechnicalConnectionId = connection.Id;
            db.TechnicalAccessResources.Add(resource);
            var absentResource = new TechnicalAccessResource
            {
                Code = "ABSENT-RESOURCE",
                ExternalReference = "PERM_MISSING",
                BusinessApplicationId = application.Id, TechnicalConnectionId = connection.Id
            };
            db.TechnicalAccessResources.Add(absentResource);
            await db.SaveChangesAsync();

            var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Accesos", Kind = "SqlEntitlementTable",
                Table = "Accesos", AccountColumn = "UserName", AccessColumn = "PermissionCode" };
            resource.ExternalScope = absentResource.ExternalScope = string.Empty;
            resource.ExternalReferenceType = absentResource.ExternalReferenceType = "SqlEntitlementTable";
            var connector = new Connector
            {
                Code = "ABSENCE_CONNECTOR", Name = "Conector SQL", TechnicalConnectionId = connection.Id,
                OperationalConfigurationJson = JsonSerializer.Serialize(new { accountSource = "SqlTable", accountTable = "AbsenceAccounts",
                    accountIdColumn = "Id", accountNameColumn = "UserName", mechanisms = new[] { mechanism } }, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            };
            var applicationConnector = new BusinessApplicationConnector
            {
                BusinessApplicationId = application.Id, ConnectorId = connector.Id
            };
            var capturedAccount = new Account
            {
                PersonId = capturedPerson.Id, TechnicalPlatformId = platform.Id, Username = "jacosta"
            };
            var missingAccount = new Account
            {
                PersonId = missingPerson.Id, TechnicalPlatformId = platform.Id, Username = "sinlectura"
            };
            db.AddRange(connector, capturedAccount, missingAccount);
            await db.SaveChangesAsync();
            applicationConnector.ConnectorId = connector.Id;
            db.BusinessApplicationConnectors.Add(applicationConnector);
            await db.SaveChangesAsync();

            var presentPermission = new TechnicalPermission
            {
                Code = "PERM_PRESENT", Name = "Permiso presente", BusinessApplicationId = application.Id,
                ConnectorId = connector.Id, AccessMechanismId = mechanism.Id, Action = mechanism.Kind, TechnicalAccessResourceId = resource.Id
            };
            var missingPermission = new TechnicalPermission
            {
                Code = "PERM_MISSING", Name = "Permiso esperado", BusinessApplicationId = application.Id,
                ConnectorId = connector.Id, AccessMechanismId = mechanism.Id, Action = mechanism.Kind, TechnicalAccessResourceId = absentResource.Id
            };
            db.AddRange(presentPermission, missingPermission);
            await db.SaveChangesAsync();

            foreach (var account in new[] { capturedAccount, missingAccount })
            {
                var assignment = new AccountTechnicalPermissionAssignment
                {
                    AccountId = account.Id, TechnicalPermissionId = missingPermission.Id,
                    ObservedState = TechnicalAccessAssignmentStates.Present
                };
                db.AccountTechnicalPermissionAssignments.Add(assignment);
                await db.SaveChangesAsync();
                db.AccountTechnicalPermissionAssignmentSources.Add(new AccountTechnicalPermissionAssignmentSource
                {
                    AccountTechnicalPermissionAssignmentId = assignment.Id,
                    SourceCategory = TechnicalAccessAssignmentSourceCategories.Observation,
                    SourceType = TechnicalAccessAssignmentSourceTypes.Connector,
                    SourceReference = "Connector:ABSENCE_CONNECTOR"
                });
            }
            await db.SaveChangesAsync();

            var reader = new FakeSqlReader(
            [
                new ExternalSqlAccessObservation("jacosta", application.Code, "PERM_PRESENT", "observado", "SqlEntitlementTable", resource.ExternalScope) { ExternalAccountId = "1", AccessMechanismId = mechanism.Id, CoverageComplete = true }
            ]);
            var secrets = new PlainSecretProtector();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var accessImpact = new AccessImpactService(db, audit, null!, secrets);
            var capture = new ConnectorCaptureService(db, reader, secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance, accessImpact: accessImpact);
            var scope = CertificationScope.All with
            {
                AccountIds = new HashSet<long> { capturedAccount.Id, missingAccount.Id },
                TechnicalPlatformIds = new HashSet<long> { platform.Id },
                BusinessApplicationIds = new HashSet<long> { application.Id }
            };
            var evidence = await capture.PrepareCertificationEvidenceAsync(scope, populationResolved: true);
            Assert.True(evidence.Succeeded, string.Join("; ", evidence.Errors));
            source = Assert.Single(evidence.Sources);
            Assert.Equal(2, source.TargetAccountCount);
            Assert.Equal(1, source.AccountCount);
            Assert.False(source.AbsenceEvidenceComplete);
            Assert.Equal(new[] { capturedAccount.Id }, source.AbsenceAccountIds);
            Assert.Equal(new[] { "1" }, reader.RequestedAccounts);

            capturedAccountId = capturedAccount.Id;
            missingAccountId = missingAccount.Id;
            capturedPersonId = capturedPerson.Id;
            missingPersonId = missingPerson.Id;
            connectorId = connector.Id;
            platformId = platform.Id;
            applicationId = application.Id;
            presentPermissionId = presentPermission.Id;
            missingPermissionId = missingPermission.Id;
        }

        await using var verify = fixture.CreateContext();
        var runId = await verify.ConnectorRuns.AsNoTracking()
            .Where(x => x.PublicId == source.RunId).Select(x => x.Id).SingleAsync();
        var warnings = await verify.ConnectorSyncWarnings.AsNoTracking()
            .Where(x => x.ConnectorRunId == runId).Select(x => x.Code).ToArrayAsync();
        Assert.DoesNotContain(ConnectorCaptureWarningCodes.UnmappedAccess, warnings);
        Assert.Contains(ConnectorCaptureWarningCodes.UnresolvedAccount, warnings);
        Assert.Contains(ConnectorCaptureWarningCodes.IncompleteCoverage, warnings);
        var snapshot = await verify.ConnectorRawSnapshots.AsNoTracking()
            .Where(x => x.ConnectorRunId == runId && x.SourceType == "SqlAccessInventory")
            .Select(x => x.ContentJson).SingleAsync();
        using (var document = JsonDocument.Parse(snapshot))
        {
            Assert.Equal(capturedAccountId,
                Assert.Single(document.RootElement.GetProperty("completeAccountIds").EnumerateArray()).GetInt64());
        }
        var assignments = await verify.AccountTechnicalPermissionAssignments.AsNoTracking()
            .Where(x => x.TechnicalPermissionId == missingPermissionId)
            .ToDictionaryAsync(x => x.AccountId);
        Assert.Equal(TechnicalAccessAssignmentStates.Absent, assignments[capturedAccountId].ObservedState);
        Assert.Equal(TechnicalAccessAssignmentStates.Present, assignments[missingAccountId].ObservedState);
        Assert.True(await verify.DetectedTechnicalAccesses.AsNoTracking()
            .AnyAsync(x => x.ConnectorRunId == runId && x.AccountId == capturedAccountId
                && x.TechnicalPermissionId == presentPermissionId));
        Assert.False(await verify.DetectedAccounts.AsNoTracking()
            .AnyAsync(x => x.ConnectorRunId == runId && x.AccountId == missingAccountId));
        Assert.Equal(0, await verify.AccessRemediationTasks.CountAsync());

        var complete = new HashSet<(long AccountId, long ConnectorId)>
        {
            (Assert.Single(source.AbsenceAccountIds!), connectorId)
        };
        CertificationAccessFact Fact(long personId, long accountId, long permissionId, string code,
            IReadOnlyList<CertificationObservedSource> observed) => new(
            personId, accountId, null, null, null, platformId, applicationId,
            CertificationAccessKinds.TechnicalPermission, permissionId, code, code,
            "Medium", false,
            [new CertificationAccessSource("FormalPositionRole", 1, "Cajero", "Cajero", "Rol vigente")],
            observed,
            EvidenceAvailable: CertificationEvidenceCoverage.IsAvailable(
                new CertificationAccessFact(personId, accountId, null, null, null, platformId,
                    applicationId, CertificationAccessKinds.TechnicalPermission, permissionId,
                    code, code, "Medium", false, [], []), connectorId, complete));
        var facts = new[]
        {
            Fact(capturedPersonId, capturedAccountId, missingPermissionId, "PERM_MISSING", []),
            Fact(capturedPersonId, capturedAccountId, presentPermissionId, "PERM_PRESENT",
                [new CertificationObservedSource("PlatformConnector", connectorId, runId,
                    "PERM_PRESENT", "Conector SQL", DateTimeOffset.UtcNow, "captura")]),
            Fact(missingPersonId, missingAccountId, missingPermissionId, "PERM_MISSING", [])
        };
        var evaluations = new CertificationEvaluationEngine().Evaluate(facts, CertificationScope.All);
        Assert.Equal(CertificationAccessComparisonResults.Missing,
            evaluations.Single(x => x.AccountId == capturedAccountId && x.AccessCode == "PERM_MISSING").AccessComparisonResult);
        Assert.Equal(CertificationAccessComparisonResults.Compliant,
            evaluations.Single(x => x.AccessCode == "PERM_PRESENT").AccessComparisonResult);
        Assert.Equal(CertificationAccessComparisonResults.NotEvaluable,
            evaluations.Single(x => x.AccountId == missingAccountId).AccessComparisonResult);
        Assert.Equal(0, await verify.AccessRemediationTasks.CountAsync());
    }

    private sealed class FakeSqlReader(IReadOnlyList<ExternalSqlAccessObservation> observations) : IExternalSqlReadService
    {
        public IReadOnlyCollection<string> RequestedAccounts { get; private set; } = [];
        public Task<ExternalSqlPreviewResult> PreviewAsync(IReadOnlyDictionary<string, object?> configuration,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExternalSqlPreviewResult([], "Prueba", "Prueba", []));
        public Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesAsync(string configurationJson,
            CancellationToken cancellationToken = default) => Task.FromResult(observations);
        public Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesForExternalAccountIdsAsync(
            string configurationJson, IReadOnlyCollection<string> externalAccountIds,
            CancellationToken cancellationToken = default)
        {
            RequestedAccounts = externalAccountIds;
            return Task.FromResult(observations);
        }
    }

    private sealed class PlainSecretProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => false;
        public string Protect(string? plainText) => plainText ?? string.Empty;
        public string Unprotect(string? protectedOrPlainText) => protectedOrPlainText ?? string.Empty;
    }
}
