using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationKnownAccountCaptureSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task KnownOwnersSurviveNameCollisionsAndRenamesButReplacementIdentityCannotProveAbsence()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long[] accountIds;
        long[] ownerIds;
        long applicationId;
        long platformId;
        long permissionId;
        long connectorId;
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE dbo.KnownAccounts(Id int NOT NULL PRIMARY KEY, UserName nvarchar(128) NOT NULL UNIQUE);
                CREATE TABLE dbo.KnownAccess(AccountId int NOT NULL, PermissionCode nvarchar(50) NOT NULL);
                INSERT dbo.KnownAccounts VALUES(1,N'nova\jvega'),(2,N'nova\vrojas'),(3,N'fuera');
                INSERT dbo.KnownAccess VALUES(1,N'SUPPORT'),(2,N'SUPPORT'),(3,N'SUPPORT');
                INSERT dbo.KnownAccess VALUES(1,N'SATAXIS_DRIFT_UNCATALOGUED_20261002');
                INSERT dbo.KnownAccess VALUES(1,N'REVIEW'),(1,N'APPROVE');
                """);
            var platform = new TechnicalPlatform { Code = "KNOWN-SQL", Name = "SQL de prueba" };
            var application = new BusinessApplication { Code = "KNOWN-APP", Name = "Aplicación de prueba" };
            var owners = new[]
            {
                new Person { EmployeeNumber = "OWN-1", FirstName = "Julián", LastName = "Vega", Email = "jvega02@example.invalid" },
                new Person { EmployeeNumber = "OWN-2", FirstName = "Valentina", LastName = "Rojas", Email = "vrojas02@example.invalid" }
            };
            db.AddRange(platform, application);
            db.AddRange(owners);
            db.AddRange(
                new Person { EmployeeNumber = "OTHER-1", FirstName = "Julieta", LastName = "Vega", Email = "jvega@example.invalid" },
                new Person { EmployeeNumber = "OTHER-2", FirstName = "Victoria", LastName = "Rojas", Email = "vrojas@example.invalid" });
            await db.SaveChangesAsync();
            var connection = new TechnicalConnection
            {
                Code = "KNOWN-CONNECTION", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id,
                Type = TechnicalConnectionTypes.SqlServer,
                ConfigurationJson = JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString() })
            };
            db.Add(connection);
            await db.SaveChangesAsync();
            var mechanism = new ConnectorAccessMechanismConfiguration
            {
                Id = Guid.NewGuid(), Name = "Perfiles", Kind = "SqlEntitlementTable", Table = "KnownAccess",
                AccountColumn = "AccountId", AccountKey = "ExternalId", AccessColumn = "PermissionCode"
            };
            var connector = new Connector
            {
                Code = "KNOWN_CONNECTOR", Name = "Conector SQL", TechnicalConnectionId = connection.Id,
                OperationalConfigurationJson = JsonSerializer.Serialize(new
                {
                    accountSource = "SqlTable", accountTable = "KnownAccounts", accountIdColumn = "Id",
                    accountNameColumn = "UserName", mechanisms = new[] { mechanism }
                }, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            };
            var resource = new TechnicalAccessResource
            {
                Code = "SUPPORT", BusinessApplicationId = application.Id,
                TechnicalConnectionId = connection.Id, ExternalReference = "SUPPORT",
                ExternalReferenceType = "SqlEntitlementTable", ExternalScope = string.Empty
            };
            var accounts = new[]
            {
                new Account { PersonId = owners[0].Id, TechnicalPlatformId = platform.Id, Username = @"nova\jvega" },
                new Account { PersonId = owners[1].Id, TechnicalPlatformId = platform.Id, Username = @"nova\vrojas" }
            };
            db.AddRange(connector, resource);
            db.AddRange(accounts);
            await db.SaveChangesAsync();
            var applicationConnector = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
            db.Add(applicationConnector);
            var permission = new TechnicalPermission
            {
                Code = "SUPPORT", Name = "Soporte técnico", BusinessApplicationId = application.Id,
                ConnectorId = connector.Id, AccessMechanismId = mechanism.Id, Action = "SqlEntitlementTable",
                TechnicalAccessResourceId = resource.Id
            };
            db.Add(permission);
            await db.SaveChangesAsync();
            foreach (var code in new[] { "REVIEW", "APPROVE" })
            {
                var extraResource = new TechnicalAccessResource
                {
                    Code = code, BusinessApplicationId = application.Id,
                    TechnicalConnectionId = connection.Id, ExternalReference = code,
                    ExternalReferenceType = "SqlEntitlementTable", ExternalScope = string.Empty
                };
                db.Add(extraResource);
                await db.SaveChangesAsync();
                db.Add(new TechnicalPermission
                {
                    Code = code, Name = code, BusinessApplicationId = application.Id,
                    ConnectorId = connector.Id, AccessMechanismId = mechanism.Id, Action = "SqlEntitlementTable",
                    TechnicalAccessResourceId = extraResource.Id
                });
                await db.SaveChangesAsync();
            }
            var identity = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new PlainSecretProtector());
            foreach (var account in accounts)
            {
                Assert.NotNull(await identity.ResolveSqlAccountIdForCaptureAsync(account, connector, application.Id, default));
                var relation = await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == account.Id && x.ConnectorId == connector.Id);
                db.Add(new ApplicationConnectorAccountRecipient
                {
                    PersonId = account.PersonId!.Value, BusinessApplicationConnectorId = applicationConnector.Id,
                    AccountTechnicalConnectionId = relation.Id
                });
            }
            await db.SaveChangesAsync();
            accountIds = accounts.Select(x => x.Id).ToArray();
            ownerIds = owners.Select(x => x.Id).ToArray();
            applicationId = application.Id;
            platformId = platform.Id;
            permissionId = permission.Id;
            connectorId = connector.Id;
        }

        async Task<CertificationEvidenceSourceResult> CaptureAsync(bool accountChangesInParallel = false,
            bool expectSuccess = true)
        {
            await using var db = fixture.CreateContext();
            if (accountChangesInParallel)
            {
                // La certificación ya tiene una versión vieja en su contexto.
                // Otro trabajo actualiza la Cuenta antes de persistir la evidencia.
                _ = await db.Accounts.SingleAsync(x => x.Id == accountIds[0]);
                await using var other = fixture.CreateContext();
                var changed = await other.Accounts.SingleAsync(x => x.Id == accountIds[0]);
                changed.Status = "Disabled";
                changed.Source = "ConcurrentModelChange";
                await other.SaveChangesAsync();
            }
            var secrets = new PlainSecretProtector();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance,
                accessImpact: new AccessImpactService(db, audit, null!, secrets));
            var evidence = await capture.PrepareCertificationEvidenceAsync(CertificationScope.All with
            {
                AccountIds = accountIds.ToHashSet(), BusinessApplicationIds = new HashSet<long> { applicationId },
                TechnicalPlatformIds = new HashSet<long> { platformId }
            }, populationResolved: true);
            if (expectSuccess) Assert.True(evidence.Succeeded, string.Join("; ", evidence.Errors));
            return Assert.Single(evidence.Sources);
        }

        var first = await CaptureAsync();
        Assert.True(first.AbsenceEvidenceComplete);
        Assert.Equal(2, first.AccountCount);
        Assert.True(CertificationEvidenceSourceEvaluator.IsAvailable(first));
        Assert.Equal(5, first.RecordsRead);
        await using (var supplemental = fixture.CreateContext())
        {
            var captureId = await supplemental.ConnectorRuns.Where(x => x.PublicId == first.RunId).Select(x => x.Id).SingleAsync();
            var observation = Assert.Single(await supplemental.DetectedTechnicalAccesses.AsNoTracking()
                .Where(x => x.ConnectorRunId == captureId && !x.TechnicalPermissionId.HasValue && !x.TechnicalRoleId.HasValue).ToArrayAsync());
            Assert.Equal("SATAXIS_DRIFT_UNCATALOGUED_20261002", observation.TechnicalAccessCode);
            Assert.Equal(ownerIds[0], observation.PersonId);
            Assert.Null(observation.BusinessApplicationId);
            var catalogued = await supplemental.DetectedTechnicalAccesses.AsNoTracking()
                .Where(x => x.ConnectorRunId == captureId && x.AccountId == accountIds[0] && x.TechnicalPermissionId.HasValue).ToArrayAsync();
            Assert.Equal(3, catalogued.Length);
            var facts = catalogued.Select(item => new CertificationAccessFact(ownerIds[0], accountIds[0], null, null, null,
                platformId, applicationId, CertificationAccessKinds.TechnicalPermission, item.TechnicalPermissionId,
                item.TechnicalAccessCode, item.TechnicalAccessCode, "Medium", false,
                [new CertificationAccessSource("Position", 1, "Requerido", "Requerido", "Acceso esperado del escenario")],
                [new CertificationObservedSource("SqlConnector", connectorId, captureId, item.TechnicalAccessCode,
                    "Conector SQL", first.CapturedAt, "captura real de la base temporal")],
                EvidenceAvailable: CertificationEvidenceSourceEvaluator.ProvesAbsence(first, accountIds[0]))).ToArray();
            var evaluations = new CertificationEvaluationEngine().Evaluate(facts, CertificationScope.All);
            Assert.Equal(3, evaluations.Count);
            Assert.All(evaluations, evaluation => Assert.Equal(CertificationAccessComparisonResults.Compliant, evaluation.AccessComparisonResult));
            Assert.Empty(CertificationPersonIncidentProjector.Project(evaluations));
            Assert.Equal(CertificationPersonResultStatuses.CertifiedWithoutFindings,
                CertificationPersonResultSemantics.Consolidate(evaluations.Select(x => x.AccessComparisonResult)).Status);
            Assert.Empty(await supplemental.AccessRemediationTasks.ToArrayAsync());
        }
        var concurrent = await CaptureAsync(accountChangesInParallel: true);
        Assert.True(concurrent.AbsenceEvidenceComplete);
        await using (var verifyConcurrent = fixture.CreateContext())
        {
            var account = await verifyConcurrent.Accounts.AsNoTracking().SingleAsync(x => x.Id == accountIds[0]);
            Assert.Equal("Disabled", account.Status);
            Assert.Equal("ConcurrentModelChange", account.Source);
            var runId = await verifyConcurrent.ConnectorRuns.AsNoTracking()
                .Where(x => x.PublicId == concurrent.RunId).Select(x => x.Id).SingleAsync();
            Assert.Equal("Active", await verifyConcurrent.DetectedAccounts.AsNoTracking()
                .Where(x => x.ConnectorRunId == runId && x.AccountId == accountIds[0])
                .Select(x => x.Status).SingleAsync());
        }
        await using (var db = fixture.CreateContext())
            await db.Database.ExecuteSqlRawAsync("UPDATE dbo.KnownAccounts SET UserName=N'nova\\renombrado' WHERE Id=1;");
        var renamed = await CaptureAsync();
        Assert.True(renamed.AbsenceEvidenceComplete);
        Assert.Equal(2, renamed.AccountCount);

        await using (var verify = fixture.CreateContext())
        {
            for (var i = 0; i < accountIds.Length; i++)
            {
                var id = accountIds[i];
                Assert.Equal(ownerIds[i], (await verify.Accounts.AsNoTracking().SingleAsync(x => x.Id == id)).PersonId);
                var relation = await verify.AccountTechnicalConnections.AsNoTracking().SingleAsync(x => x.AccountId == id && x.ConnectorId == connectorId);
                Assert.Equal((i + 1).ToString(), relation.ExternalAccountId);
                Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Verified, relation.ResolutionStatus);
                Assert.Equal(ownerIds[i], (await verify.ApplicationConnectorAccountRecipients.AsNoTracking()
                    .SingleAsync(x => x.AccountTechnicalConnectionId == relation.Id)).PersonId);
                Assert.Equal(TechnicalAccessAssignmentStates.Present,
                    (await verify.AccountTechnicalPermissionAssignments.AsNoTracking().SingleAsync(x => x.AccountId == id && x.TechnicalPermissionId == permissionId)).ObservedState);
            }
            var runId = await verify.ConnectorRuns.Where(x => x.PublicId == renamed.RunId).Select(x => x.Id).SingleAsync();
            Assert.Contains(await verify.DetectedAccounts.Where(x => x.ConnectorRunId == runId).ToListAsync(),
                x => x.ExternalId == "1" && x.Username == @"nova\renombrado" && x.PersonId == ownerIds[0]);
            Assert.Equal(0, await verify.AccessRemediationTasks.CountAsync());
            await verify.Database.ExecuteSqlRawAsync("DELETE dbo.KnownAccounts WHERE Id=2; INSERT dbo.KnownAccounts VALUES(99,N'nova\\vrojas');");
        }
        var replaced = await CaptureAsync();
        Assert.False(replaced.AbsenceEvidenceComplete);
        Assert.Equal(1, replaced.AccountCount);
        Assert.Equal(new[] { accountIds[0] }, replaced.AbsenceAccountIds);
        Assert.Empty(replaced.ConfirmedAbsentAccounts!);
        await using (var verify = fixture.CreateContext())
        {
            Assert.Equal(TechnicalAccessAssignmentStates.Present,
                (await verify.AccountTechnicalPermissionAssignments.AsNoTracking().SingleAsync(x => x.AccountId == accountIds[1] && x.TechnicalPermissionId == permissionId)).ObservedState);
            Assert.Equal(ownerIds[1], (await verify.Accounts.SingleAsync(x => x.Id == accountIds[1])).PersonId);
            Assert.Equal(0, await verify.AccessRemediationTasks.CountAsync());
            await verify.Database.ExecuteSqlRawAsync("DELETE dbo.KnownAccounts WHERE Id=1;");
        }
        var unresolved = await CaptureAsync();
        Assert.Equal(ConnectorRunStatuses.CompletedWithWarnings, unresolved.Status);
        Assert.Equal(0, unresolved.ErrorCount);
        Assert.True(unresolved.WarningCount > 0);
        Assert.True(CertificationEvidenceSourceEvaluator.IsAvailable(unresolved));
        Assert.False(CertificationEvidenceSourceEvaluator.RequiresRetry(unresolved));
        Assert.Equal(0, unresolved.RecordsRead);
        Assert.Equal(0, unresolved.AccountCount);
        Assert.False(unresolved.AbsenceEvidenceComplete);
        Assert.Empty(unresolved.AbsenceAccountIds!);
        Assert.Equal(accountIds[0], Assert.Single(unresolved.ConfirmedAbsentAccounts!).AccountId);
        Assert.All(accountIds, id => Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(unresolved, id)));
        Dictionary<long, string> priorResolutionStates;
        Dictionary<long, byte[]> priorResolutionVersions;
        await using (var db = fixture.CreateContext())
        {
            priorResolutionStates = await db.AccountTechnicalConnections.AsNoTracking()
                .Where(x => accountIds.Contains(x.AccountId) && x.ConnectorId == connectorId)
                .ToDictionaryAsync(x => x.AccountId, x => x.ResolutionStatus);
            var connector = await db.Connectors.SingleAsync(x => x.Id == connectorId);
            var configuration = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                connector.OperationalConfigurationJson)!;
            configuration["accountSource"] = JsonSerializer.SerializeToElement("Custom");
            configuration["lookupByExternalIdCommandTemplate"] = JsonSerializer.SerializeToElement(
                "SELECT TOP (2) CONVERT(nvarchar(max), Id) AS ExternalAccountId, UserName AS ResolvedAccountName FROM dbo.KnownAccounts WHERE CONVERT(nvarchar(max), Id) = @ExternalAccountId;");
            configuration["lookupByNameCommandTemplate"] = JsonSerializer.SerializeToElement(
                "SELECT TOP (2) CONVERT(nvarchar(max), Id) AS ExternalAccountId, UserName AS ResolvedAccountName FROM dbo.KnownAccounts WHERE UserName = @UserName;");
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(configuration);
            var connection = await db.TechnicalConnections.SingleAsync(x => x.TechnicalPlatformId == platformId);
            connection.ConfigurationJson = JsonSerializer.Serialize(new
            {
                connectionString = "Server=tcp:127.0.0.1,1;Database=Unavailable;Integrated Security=true;TrustServerCertificate=true;Connect Timeout=1"
            });
            await db.SaveChangesAsync();
            priorResolutionVersions = await db.AccountTechnicalConnections.AsNoTracking()
                .Where(x => accountIds.Contains(x.AccountId) && x.ConnectorId == connectorId)
                .ToDictionaryAsync(x => x.AccountId, x => x.RowVersion);
        }
        var disconnected = await CaptureAsync(expectSuccess: false);
        Assert.Equal(ConnectorRunStatuses.Failed, disconnected.Status);
        Assert.Equal(1, disconnected.ErrorCount);
        Assert.Equal(0, disconnected.RecordsRead);
        Assert.False(CertificationEvidenceSourceEvaluator.IsAvailable(disconnected));
        Assert.Contains("error técnico de identificación", disconnected.Message, StringComparison.OrdinalIgnoreCase);
        await using (var verify = fixture.CreateContext())
        {
            var failedRunId = await verify.ConnectorRuns.AsNoTracking()
                .Where(x => x.PublicId == disconnected.RunId).Select(x => x.Id).SingleAsync();
            Assert.Equal("CAPTURE_FAILED", (await verify.ConnectorSyncErrors.AsNoTracking()
                .SingleAsync(x => x.ConnectorRunId == failedRunId)).Code);
            Assert.Empty(await verify.ConnectorRawSnapshots.AsNoTracking()
                .Where(x => x.ConnectorRunId == failedRunId).ToArrayAsync());
            Assert.All(await verify.AccountTechnicalConnections.AsNoTracking()
                .Where(x => accountIds.Contains(x.AccountId) && x.ConnectorId == connectorId).ToArrayAsync(),
                relation =>
                {
                    Assert.Equal(priorResolutionStates[relation.AccountId], relation.ResolutionStatus);
                    Assert.Equal(priorResolutionVersions[relation.AccountId], relation.RowVersion);
                });
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NativeSqlIdentityAbsenceIsFrozenAndReplacementOrUnknownIdentityCannotProveIt()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long accountId, connectorId, applicationId, platformId;
        await using (var db = fixture.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE USER [cert_absence_test] WITHOUT LOGIN;
                CREATE TABLE dbo.NativeTestAccess(AccountId nvarchar(600) NOT NULL, PermissionCode nvarchar(50) NOT NULL);
                """);
            var platform = new TechnicalPlatform { Code = "NATIVE", Name = "SQL de prueba" };
            var application = new BusinessApplication { Code = "NATIVE", Name = "Aplicación de prueba" };
            var person = new Person { EmployeeNumber = "NATIVE", FirstName = "Persona", LastName = "Prueba" };
            db.AddRange(platform, application, person);
            await db.SaveChangesAsync();
            var connection = new TechnicalConnection
            {
                Code = "NATIVE", Name = "SQL de prueba", TechnicalPlatformId = platform.Id,
                Type = TechnicalConnectionTypes.SqlServer,
                ConfigurationJson = JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString() })
            };
            db.Add(connection);
            await db.SaveChangesAsync();
            var connector = new Connector
            {
                Code = "NATIVE", Name = "Conector de prueba", TechnicalConnectionId = connection.Id,
                OperationalConfigurationJson = JsonSerializer.Serialize(new
                {
                    accountSource = "Native", mechanisms = new[] { new ConnectorAccessMechanismConfiguration
                    {
                        Id = Guid.NewGuid(), Name = "Permisos", Kind = "SqlEntitlementTable", Table = "NativeTestAccess",
                        AccountColumn = "AccountId", AccountKey = "ExternalId", AccessColumn = "PermissionCode"
                    } }
                }, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            };
            var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "cert_absence_test" };
            db.AddRange(connector, account);
            await db.SaveChangesAsync();
            var link = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
            db.Add(link);
            await db.SaveChangesAsync();
            var identity = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new PlainSecretProtector());
            Assert.NotNull(await identity.ResolveSqlAccountIdForCaptureAsync(account, connector, application.Id, default));
            var relation = await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == account.Id);
            db.Add(new ApplicationConnectorAccountRecipient
            {
                PersonId = person.Id, BusinessApplicationConnectorId = link.Id, AccountTechnicalConnectionId = relation.Id
            });
            await db.SaveChangesAsync();
            accountId = account.Id; connectorId = connector.Id; applicationId = application.Id; platformId = platform.Id;
            await db.Database.ExecuteSqlRawAsync("DROP USER [cert_absence_test];");
        }

        async Task<CertificationEvidenceSourceResult> CaptureAsync()
        {
            await using var db = fixture.CreateContext();
            var secrets = new PlainSecretProtector();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), secrets, audit,
                NullLogger<ConnectorCaptureService>.Instance, accessImpact: new AccessImpactService(db, audit, null!, secrets));
            var result = await capture.PrepareCertificationEvidenceAsync(CertificationScope.All with
            {
                AccountIds = new HashSet<long> { accountId }, BusinessApplicationIds = new HashSet<long> { applicationId },
                TechnicalPlatformIds = new HashSet<long> { platformId }
            }, populationResolved: true);
            Assert.True(result.Succeeded, string.Join("; ", result.Errors));
            return Assert.Single(result.Sources);
        }

        var missing = await CaptureAsync();
        var proof = Assert.Single(missing.ConfirmedAbsentAccounts!);
        Assert.Equal(accountId, proof.AccountId);
        Assert.Equal("SqlDatabasePrincipal", proof.ExternalAccountIdType);
        Assert.True(CertificationEvidenceSourceEvaluator.IsAvailable(missing));
        Assert.False(CertificationEvidenceSourceEvaluator.ProvesAbsence(missing, accountId));
        await using (var verify = fixture.CreateContext())
        {
            var runId = await verify.ConnectorRuns.Where(x => x.PublicId == missing.RunId).Select(x => x.Id).SingleAsync();
            var raw = await verify.ConnectorRawSnapshots.Where(x => x.ConnectorRunId == runId && x.SourceType == "SqlAccessInventory")
                .Select(x => x.ContentJson).SingleAsync();
            Assert.Contains(proof.ExternalAccountId, raw);
            Assert.Contains("confirmedAbsentAccounts", raw);
            Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
            await verify.Database.ExecuteSqlRawAsync("CREATE USER [cert_absence_test] WITHOUT LOGIN;");
        }
        var replaced = await CaptureAsync();
        Assert.Empty(replaced.ConfirmedAbsentAccounts!);
        Assert.False(CertificationEvidenceSourceEvaluator.IsAvailable(replaced));
        await using (var db = fixture.CreateContext())
        {
            var relation = await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == accountId && x.ConnectorId == connectorId);
            Assert.Equal(proof.ExternalAccountId, relation.ExternalAccountId);
            relation.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.NotFound;
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("DROP USER [cert_absence_test];");
        }
        Assert.Empty((await CaptureAsync()).ConfirmedAbsentAccounts!);
        Assert.Single(missing.ConfirmedAbsentAccounts!); // La evidencia anterior permanece congelada.
    }

    private sealed class PlainSecretProtector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => false;
        public string Protect(string? plainText) => plainText ?? string.Empty;
        public string Unprotect(string? protectedOrPlainText) => protectedOrPlainText ?? string.Empty;
    }
}
