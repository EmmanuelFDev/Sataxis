using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

/// <summary>
/// Evita la regresión observada al cargar una aplicación híbrida AD + SQL:
/// BusinessApplicationConnector debe admitir varios Conectores para la misma Aplicación,
/// manteniendo unicidad por Conector.
/// </summary>
public sealed partial class BusinessApplicationConnectorRegressionTests
{
    private static readonly string Root = FindRepositoryRoot();

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void ConnectorEditorUsesThePublicTechnicalPlatformIdentifierForTheLookup()
    {
        var source = Read("frontend", "src", "features", "connectors", "connectorModel.ts");

        Assert.Contains("readValue(connector, 'technicalPlatformId')", source, StringComparison.Ordinal);
        Assert.DoesNotContain("numericTechnicalPlatformId", source, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void ActiveDirectoryConnectorUsesTheSameConfigurableAuthenticationPolicyInEveryRuntimePath()
    {
        var policy = Read("backend", "src", "SATAxis.Infrastructure", "Services", "ActiveDirectoryLdapConnectionFactory.cs");
        var capture = Read("backend", "src", "SATAxis.Infrastructure", "Services", "ConnectorCaptureService.cs");
        var console = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "ConnectorConsoleApplicationService.cs");
        var access = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs");
        var model = Read("frontend", "src", "features", "connectors", "technicalConnectionModel.ts");
        var panels = Read("frontend", "src", "features", "connectors", "components", "TechnicalConnectionFields.tsx");
        var validation = Read("frontend", "src", "features", "connectors", "technicalConnectionValidation.ts");

        Assert.Contains("DefaultAuthenticationType = \"Negotiate\"", policy, StringComparison.Ordinal);
        Assert.Contains("AuthType.Kerberos", policy, StringComparison.Ordinal);
        Assert.Contains("AuthType.Ntlm", policy, StringComparison.Ordinal);
        Assert.Contains("AuthType.Basic", policy, StringComparison.Ordinal);
        Assert.Contains("AuthType.Anonymous", policy, StringComparison.Ordinal);
        Assert.Contains("LDAP Basic requiere LDAPS/SSL", policy, StringComparison.Ordinal);
        Assert.Contains("LDAP Basic requiere un usuario de bind", policy, StringComparison.Ordinal);
        Assert.Contains("Kerberos requiere un dominio cuando el usuario no lo incluye", policy, StringComparison.Ordinal);
        Assert.Contains("NTLM requiere un dominio cuando el usuario no lo incluye", policy, StringComparison.Ordinal);
        Assert.Contains("user.Contains('=')", policy, StringComparison.Ordinal);
        Assert.Contains("ActiveDirectoryLdapConnectionFactory.Open", capture, StringComparison.Ordinal);
        Assert.Contains("ActiveDirectoryLdapConnectionFactory.Open", console, StringComparison.Ordinal);
        Assert.Contains("ActiveDirectoryLdapConnectionFactory.Open", access, StringComparison.Ordinal);
        Assert.DoesNotContain("AuthType = string.IsNullOrWhiteSpace(bindUser) ? AuthType.Negotiate : AuthType.Basic", capture, StringComparison.Ordinal);
        Assert.Contains("ldapAuthentication: 'Negotiate'", model, StringComparison.Ordinal);
        Assert.Contains("ldapAuthentication: form.ldapAuthentication", model, StringComparison.Ordinal);
        Assert.Contains("['Negotiate', 'Negotiate']", panels, StringComparison.Ordinal);
        Assert.Contains("form.ldapAuthentication === 'Kerberos'", panels, StringComparison.Ordinal);
        Assert.Contains("form.ldapAuthentication === 'Ntlm'", panels, StringComparison.Ordinal);
        Assert.Contains("Dominio DNS / realm Kerberos", panels, StringComparison.Ordinal);
        Assert.Contains("Basic requiere LDAPS y un usuario de bind", panels, StringComparison.Ordinal);
        Assert.Contains("['Anonymous', 'Anónimo']", panels, StringComparison.Ordinal);
        Assert.Contains("La autenticación LDAP Basic requiere LDAPS/SSL.", validation, StringComparison.Ordinal);
        Assert.Contains("La autenticación LDAP Basic requiere un usuario de bind.", validation, StringComparison.Ordinal);
        Assert.Contains("Kerberos requiere el dominio DNS del usuario.", validation, StringComparison.Ordinal);
        Assert.Contains("NTLM requiere el dominio NetBIOS del usuario.", validation, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void ActiveDirectoryTechnicalPermissionsOnlyOfferDirectoryGroupMembership()
    {
        var operationConfiguration = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "ConnectorOperationConfigurationService.cs");
        var resourceTypes = Read("backend", "src", "SATAxis.Domain", "Entities", "Access", "TechnicalAccessResourceTypes.cs");
        var dialog = Read("frontend", "src", "features", "functional-access", "components", "FunctionalAccessForms.tsx");
        var strategies = Read("frontend", "src", "features", "business-applications", "domain", "applicationCommandStrategies.ts");
        var model = Read("frontend", "src", "features", "business-applications", "domain", "applicationTechnicalPermissionModel.ts");

        Assert.Contains("[TechnicalConnectionTypes.ActiveDirectoryLdap] = [\"AdGroupMembership\"]", operationConfiguration, StringComparison.Ordinal);
        Assert.DoesNotContain("LocalGroupMembership", operationConfiguration, StringComparison.Ordinal);
        Assert.DoesNotContain("LocalGroup", resourceTypes, StringComparison.Ordinal);
        Assert.DoesNotContain("LocalGroupMembership", dialog, StringComparison.Ordinal);
        Assert.DoesNotContain("LocalGroupMembership", strategies, StringComparison.Ordinal);
        Assert.DoesNotContain("LocalGroupMembership", model, StringComparison.Ordinal);
    }

    [Fact]
    public void ActiveDirectoryCaptureMapsObservedSamAccountNameToTechnicalPermission()
    {
        const string distinguishedName = "CN=452_Intranet_PR1,OU=Grupos,DC=nova,DC=com,DC=ar";
        var resource = new TechnicalAccessResource
        {
            Id = 17,
            TechnicalConnectionId = 1,
            ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "452_Intranet_PR1",
            ExternalReferenceType = "SamAccountName"
        };
        var permission = new TechnicalPermission
        {
            Id = 17,
            ConnectorId = 1,
            TechnicalAccessResourceId = resource.Id,
            Action = "AdGroupMembership",
            Code = "452_Intranet",
            Name = "452_Intranet"
        };

        var matches = ResolveActiveDirectoryPermissions(
            1,
            distinguishedName,
            "452_intranet_pr1",
            new[] { resource },
            new[] { permission });

        var match = Assert.Single(matches);
        Assert.Equal(permission.Id, match.Id);
        var capture = Read("backend", "src", "SATAxis.Infrastructure", "Services", "ConnectorCaptureService.cs");
        Assert.Contains("var directPermissions = ResolveActiveDirectoryPermissions(", capture, StringComparison.Ordinal);
        Assert.Equal(2, CountOccurrences(capture, "await UpsertObservedPermissionAsync("));
    }

    [Fact]
    public void ActiveDirectoryCaptureUsesResolvedDnAndExcludesOtherConnectors()
    {
        const string distinguishedName = "CN=Nombre visible,OU=Grupos,DC=nova,DC=com,DC=ar";
        var resolvedResource = new TechnicalAccessResource
        {
            Id = 21,
            TechnicalConnectionId = 1,
            ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "SAM_DIFERENTE",
            ExternalReferenceType = "SamAccountName",
            ResolvedResourcePath = distinguishedName
        };
        var otherConnectorResource = new TechnicalAccessResource
        {
            Id = 22,
            TechnicalConnectionId = 1,
            ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "Nombre visible",
            ExternalReferenceType = "SamAccountName"
        };
        var expected = new TechnicalPermission
        {
            Id = 31,
            ConnectorId = 1,
            TechnicalAccessResourceId = resolvedResource.Id,
            Action = "AdGroupMembership"
        };
        var otherConnector = new TechnicalPermission
        {
            Id = 32,
            ConnectorId = 2,
            TechnicalAccessResourceId = otherConnectorResource.Id,
            Action = "AdGroupMembership"
        };

        var matches = ResolveActiveDirectoryPermissions(
            1,
            distinguishedName,
            "Nombre visible",
            new[] { resolvedResource, otherConnectorResource },
            new[] { expected, otherConnector });

        var match = Assert.Single(matches);
        Assert.Equal(expected.Id, match.Id);
    }

    [Fact]
    public void BusinessApplicationDerivesPlatformsWithoutPersistingAnotherRelation()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("business-application-platform-model-" + Guid.NewGuid().ToString("N"))
            .Options;

        using var db = new SataxisDbContext(options);
        var application = db.Model.FindEntityType(typeof(BusinessApplication));
        Assert.NotNull(application);
        Assert.Null(application!.FindProperty("TechnicalPlatformId"));
        Assert.Null(application.FindProperty("TechnicalPlatformIds"));
        Assert.DoesNotContain(db.Model.GetEntityTypes(), entity => entity.ClrType.Name == "BusinessApplicationTechnicalPlatform");
        Assert.NotNull(application.FindNavigation(nameof(BusinessApplication.ConnectorLinks)));
    }

    [Fact]
    public void AccountTechnicalConnectionKeepsOneCanonicalAccountPerExternalIdentity()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("account-connector-identity-model-" + Guid.NewGuid().ToString("N"))
            .Options;

        using var db = new SataxisDbContext(options);
        var account = db.Model.FindEntityType(typeof(Account));
        var relation = db.Model.FindEntityType(typeof(AccountTechnicalConnection));

        Assert.NotNull(account);
        Assert.NotNull(relation);
        Assert.Null(relation!.FindProperty("Status"));
        Assert.Null(relation.FindProperty("Notes"));
        Assert.DoesNotContain(account!.GetIndexes(), index =>
            index.IsUnique && index.Properties.Any(property => property.Name == nameof(Account.Username)));
        Assert.Contains(relation.GetIndexes(), index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name).SequenceEqual(new[]
            {
                nameof(AccountTechnicalConnection.AccountId),
                nameof(AccountTechnicalConnection.ConnectorId)
            }));
        var externalIdentityIndex = Assert.Single(relation.GetIndexes().Where(index =>
            index.GetDatabaseName() == "IX_AccountTechnicalConnection_ExternalIdentity"));
        Assert.True(externalIdentityIndex.IsUnique);
    }

    [Fact]
    public void BusinessApplicationConnectorAllowsMultipleConnectorsOnTheSameApplication()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("business-application-connector-model-" + Guid.NewGuid().ToString("N"))
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.Model.FindEntityType(typeof(BusinessApplicationConnector));
        Assert.NotNull(entity);

        var indexes = entity!.GetIndexes().ToList();
        Assert.Null(entity.FindProperty("TechnicalPlatformId"));
        Assert.Null(entity.FindProperty("PlatformType"));
        Assert.False(entity.FindProperty(nameof(BusinessApplicationConnector.ConnectorId))!.IsNullable);
        foreach (var removedField in new[] { "IsPrimaryConnector", "AccessSource", "Status", "Notes" })
            Assert.Null(entity.FindProperty(removedField));
        Assert.Null(entity.FindProperty("AccountResolutionExecutorType"));
        Assert.Null(entity.FindProperty("LookupByExternalIdCommandTemplate"));
        Assert.Null(entity.FindProperty("LookupByNameCommandTemplate"));
        Assert.Null(entity.FindProperty("CreateAccountCommandTemplate"));
        Assert.Null(entity.FindProperty("ExternalAccountIdType"));
        Assert.Null(entity.FindProperty("ExternalAccountScope"));
        Assert.Null(entity.FindProperty("NaturalKeyIsAuthoritative"));

        var connectorIndex = Assert.Single(indexes.Where(index =>
            index.IsUnique
            && index.Properties.Select(property => property.Name)
                .SequenceEqual(new[]
                {
                    nameof(BusinessApplicationConnector.BusinessApplicationId),
                    nameof(BusinessApplicationConnector.ConnectorId)
                })));
        var filter = connectorIndex.FindAnnotation("Relational:Filter")?.Value?.ToString() ?? string.Empty;
        Assert.Equal("[IsDeleted] = 0", filter);

        Assert.Contains(entity.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(BusinessApplication));
        Assert.Contains(entity.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(Connector));
    }

    [Theory]
    [InlineData("Connector", TechnicalConnectionTypes.ActiveDirectoryLdap, "ActiveDirectoryLdap")]
    [InlineData("Connector", TechnicalConnectionTypes.SqlServer, "SqlServer")]
    [InlineData("Connector", TechnicalConnectionTypes.PowerShell, "PowerShell")]
    [InlineData("Connector", TechnicalConnectionTypes.CommandLine, "CommandLine")]
    [InlineData("ActiveDirectory", TechnicalConnectionTypes.GenericRestApi, "Unavailable")]
    [InlineData("Sql", TechnicalConnectionTypes.GenericRestApi, "Unavailable")]
    [InlineData("Rest", TechnicalConnectionTypes.GenericRestApi, "Unavailable")]
    [InlineData("Connector", TechnicalConnectionTypes.GenericRestApi, "Unavailable")]
    [InlineData("ContainsSqlButIsNotExact", TechnicalConnectionTypes.SqlServer, "Unavailable")]
    public void AccountResolutionUsesAnExactExecutorRegistry(
        string configuredExecutor,
        string connectorType,
        string expected
    )
    {
        Assert.Equal(
            expected,
            AccessImpactService.ResolveExternalAccountResolutionExecutorName(configuredExecutor, connectorType));
    }

    [Fact]
    public async Task DeferredRestResolutionRemainsUnavailable()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("deferred-rest-account-resolution-" + Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new SataxisDbContext(options);
        var application = new BusinessApplication { Code = "APP-REST", Name = "Aplicación REST", Status = "Active" };
        var platform = new TechnicalPlatform { Code = "PLT-REST", Name = "Plataforma REST", Status = "Active" };
        db.AddRange(application, platform);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-REST-NOVA",
            Name = "Acceso REST Nova",
            Type = TechnicalConnectionTypes.GenericRestApi,
            TechnicalPlatformId = platform.Id,
            Status = "Active",
            ConfigurationJson = "{\"host\":\"https://nova.local/api/\"}"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "REST-NOVA",
            Name = "REST Nova",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active",
            ReadOnlyMode = true
        };
        db.Connectors.Add(connector);
        await db.SaveChangesAsync();
        var definition = new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
        };
        db.BusinessApplicationConnectors.Add(definition);
        await db.SaveChangesAsync();
        var service = new AccessImpactService(db, null!, null!, null!);

        var result = await service.TestByInternalIdAsync(definition.Id, new ExternalAccountResolutionTestRequest("jlopez"));

        Assert.NotNull(result);
        Assert.False(result!.Success);
        Assert.Equal(AccountTechnicalConnectionResolutionStatuses.TechnicalError, result.ResolutionStatus);
        Assert.Contains("no está habilitado", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PowerShellResolutionExecutesTheStructuredReadOnlyContract()
    {
        var script = """
            $inputData = $env:SATAXIS_RESOLUTION_INPUT | ConvertFrom-Json
            @{ externalAccountId = "EXT-$($inputData.username)"; externalAccountIdType = 'TestId'; externalAccountScope = 'test-scope'; resolvedAccountName = $inputData.username; externalAccountStatus = 'Active'; resolutionStatus = 'Verified' } | ConvertTo-Json -Compress
            """;
        var (db, definition) = await CreateExternalResolutionTestContextAsync(
            TechnicalConnectionTypes.PowerShell,
            "PowerShell",
            script);
        await using (db)
        {
            var service = new AccessImpactService(db, null!, null!, null!);

            var result = await service.TestByInternalIdAsync(definition.Id, new ExternalAccountResolutionTestRequest("jlopez"));

            Assert.NotNull(result);
            Assert.True(result!.Success, result.Message);
            Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Verified, result.ResolutionStatus);
            Assert.Equal("EXT-jlopez", result.ExternalAccountId);
            Assert.Equal("jlopez", result.ResolvedAccountName);
        }
    }

    [Fact]
    public async Task CommandLineResolutionUsesTheClosedExecutableDefinition()
    {
        var executable = ResolveExternalProcessAdapterPath();
        var definitionJson = System.Text.Json.JsonSerializer.Serialize(new
        {
            executable,
            arguments = new[] { "resolve" },
            workingDirectory = Path.GetDirectoryName(executable),
            successExitCodes = new[] { 0 }
        });
        var (db, definition) = await CreateExternalResolutionTestContextAsync(
            TechnicalConnectionTypes.CommandLine,
            "CommandLine",
            definitionJson);
        await using (db)
        {
            var service = new AccessImpactService(db, null!, null!, null!);

            var result = await service.TestByInternalIdAsync(definition.Id, new ExternalAccountResolutionTestRequest("jlopez"));

            Assert.NotNull(result);
            Assert.True(result!.Success, result.Message);
            Assert.Equal(AccountTechnicalConnectionResolutionStatuses.Verified, result.ResolutionStatus);
            Assert.Equal("EXT-jlopez", result.ExternalAccountId);
            Assert.Equal("jlopez", result.ResolvedAccountName);
        }
    }

    [Theory]
    [InlineData("resolve-not-found", "EXTERNAL_IDENTITY_NOT_FOUND", "AccessRemediationExecution")]
    [InlineData("fail", "EXTERNAL_IDENTITY_QUERY_FAILED", "AccessRemediationExecution")]
    [InlineData("resolve-name-only", "EXTERNAL_IDENTITY_UNVERIFIED", "AccessRemediationExecution")]
    [InlineData("resolve-ambiguous", "EXTERNAL_IDENTITY_CONFLICT", "AccessRemediationExecution")]
    [InlineData("resolve-recreated", "EXTERNAL_IDENTITY_RECREATED", "AccessRemediationExecution")]
    [InlineData("missing-configuration", "EXTERNAL_IDENTITY_CONFIGURATION_MISSING", "AccessRemediationExecution")]
    [InlineData("resolve-not-found", "EXTERNAL_IDENTITY_NOT_FOUND", "GrantPermission")]
    [InlineData("resolve-not-found", "EXTERNAL_IDENTITY_NOT_FOUND", "RevokePermission")]
    public async Task GovernedIdentityFailureReachesTheWorkerAndRequiresManualRetry(string mode, string code, string jobType)
        => await VerifyGovernedIdentityFailureAsync(mode, code, jobType, closeFollowUp: false);

    private async Task VerifyGovernedIdentityFailureAsync(string mode, string code, string jobType, bool closeFollowUp)
    {
        await using var sqlFixture = closeFollowUp ? new PartialUpdateSqlFixture() : null;
        if (sqlFixture is not null) await sqlFixture.InitializeAsync();
        await using var sqlContext = sqlFixture?.CreateContext();
        var executable = ResolveExternalProcessAdapterPath();
        string Command(string argument) => System.Text.Json.JsonSerializer.Serialize(new
        {
            executable, arguments = new[] { argument }, workingDirectory = Path.GetDirectoryName(executable), successExitCodes = new[] { 0 }
        });
        var (db, definition) = await CreateExternalResolutionTestContextAsync(
            TechnicalConnectionTypes.CommandLine, "CommandLine", Command(mode == "resolve-recreated" ? "resolve" : mode),
            sqlContext?.Database.GetConnectionString());
        await using (db)
        {
            var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
            var person = new Person { EmployeeNumber = "IDENTIDAD-CONTROLADA", FirstName = "Persona", LastName = "Prueba" };
            db.Persons.Add(person);
            await db.SaveChangesAsync();
            var account = new Account { Username = "cuenta-controlada", PersonId = person.Id,
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId, Status = "Active" };
            db.Accounts.Add(account);
            await db.SaveChangesAsync();
            var relation = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId,
                ExternalScope = ConnectorAccountIdentification.From(connector, definition.BusinessApplicationId).ExternalAccountScope,
                ResolutionStatus = mode == "resolve-recreated" ? AccountTechnicalConnectionResolutionStatuses.Recreated : AccountTechnicalConnectionResolutionStatuses.PendingResolution,
                ExternalAccountId = mode == "resolve-recreated" ? "ID-ANTERIOR" : "" };
            db.AccountTechnicalConnections.Add(relation);
            await db.SaveChangesAsync();
            var recipient = new ApplicationConnectorAccountRecipient { PersonId = person.Id, AccountTechnicalConnectionId = relation.Id,
                BusinessApplicationConnectorId = definition.Id, Status = "Active" };
            db.ApplicationConnectorAccountRecipients.Add(recipient);
            await db.SaveChangesAsync();
            var task = new AccessRemediationTask { TaskNumber = "IDENTIDAD-REINTENTO", RemediationType = "GovernedAccountResolveOrLink",
                AccountId = account.Id, PersonId = person.Id, ConnectorId = connector.Id, BusinessApplicationId = definition.BusinessApplicationId,
                AccountTechnicalConnectionId = relation.Id, ApplicationConnectorAccountRecipientId = recipient.Id,
                IsAutomatic = true, IsDryRunOnly = false, Status = AccessRemediationStatuses.PendingExecution };
            db.AccessRemediationTasks.Add(task);
            if (mode == "missing-configuration") definition.IsDeleted = true;
            if (mode == "resolve-recreated") SetIdentityQuery(connector, "lookupByExternalIdCommandTemplate", Command("resolve"));
            await db.SaveChangesAsync();
            var queue = new ExecutionQueueService(db);
            var queued = await queue.EnqueueAsync(new EnqueueExecutionRequest(jobType,
                PayloadJson: System.Text.Json.JsonSerializer.Serialize(new { accessRemediationTaskId = task.Id }),
                EntityType: nameof(AccessRemediationTask), InternalEntityId: task.Id));
            if (closeFollowUp)
            {
                // El envío genérico del fixture no pasa por el despachador automático,
                // que registra esta reserva de Cuenta-Conector en la aplicación real.
                db.Add(new ExecutionQueueItemResource { ExecutionQueueItemId = queued.Id,
                    ResourceKey = $"accounttechnicalconnection:{relation.Id}" });
                await db.SaveChangesAsync();
            }
            var impact = new AccessImpactService(db, new IdentityTestAuditWriter(), null!, null!);
            var dispatcher = new ExecutionQueueJobDispatcher(
                [new AccessImpactQueueJobHandler(impact, null!, null!, null!, null!, null!, null!)],
                new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
            async Task<CompleteExecutionQueueItemRequest> ExecuteAsync()
            {
                var claimed = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-identidad-controlada", TimeSpan.FromMinutes(10)));
                var completion = await dispatcher.ProcessAsync(claimed, new IdentityTestRuntime(), CancellationToken.None);
                await queue.CompleteOwnedByInternalIdAsync(claimed.Id, "worker-identidad-controlada", completion);
                return completion;
            }
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var completion = await ExecuteAsync();
                // El cierre reconstruye el seguimiento. Comprobar la fila
                // persistida, no la instancia anterior a la ejecución.
                task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
                Assert.False(completion.Success);
                Assert.False(completion.Retryable);
                Assert.True(code == completion.ErrorCode, $"Esperado={code}; código={completion.ErrorCode}; causa={completion.ErrorMessage}");
                Assert.True(AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(completion.ResultJson));
                Assert.True(AccessRemediationExecutionPolicy.HasConfirmedNoExternalEffects(completion.ResultJson));
                Assert.False(AccessRemediationExecutionPolicy.CanRetryAutomatically(ExecutionQueueStatuses.Failed, completion.ResultJson));
                Assert.Equal(AccessRemediationStatuses.Failed, task.Status);
                Assert.Equal(code, AccessRemediationFailureCodes.GetManualRetryFailureCode(task.ResultSummary));
                Assert.NotEmpty(task.ErrorMessage);
                Assert.Equal(ExecutionQueueStatuses.Failed, (await db.ExecutionQueueItems.SingleAsync()).Status);
                Assert.Null(await queue.ClaimNextAsync("worker-identidad-controlada", TimeSpan.FromMinutes(10)));
                if (closeFollowUp)
                {
                    await VerifyFailedIdentityReadClosureAsync(db, person, queued.Id);
                    return;
                }
                if (attempt == 0) await queue.RetryByInternalIdAsync(queued.Id);
            }
            Assert.Equal(2, await db.AutomatedRemediationRuns.CountAsync(x => x.AccessRemediationTaskId == task.Id));
            relation = await db.AccountTechnicalConnections.SingleAsync(x => x.Id == relation.Id);
            if (mode is "resolve-ambiguous" or "resolve-recreated")
            {
                if (mode == "resolve-recreated") Assert.Equal("ID-ANTERIOR", relation.ExternalAccountId);
                return; // Reintentar no autoriza resolver conflictos ni sustituir una identidad anterior.
            }
            connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == connector.Id);
            recipient = await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.Id == recipient.Id);
            if (mode == "missing-configuration")
            {
                var replacement = new BusinessApplicationConnector
                {
                    BusinessApplicationId = definition.BusinessApplicationId,
                    ConnectorId = definition.ConnectorId
                };
                db.Add(replacement);
                await db.SaveChangesAsync();
                recipient.BusinessApplicationConnectorId = replacement.Id;
            }
            SetIdentityQuery(connector, "lookupByNameCommandTemplate", Command("resolve"));
            await db.SaveChangesAsync();
            await queue.RetryByInternalIdAsync(queued.Id);
            var recovered = await ExecuteAsync();
            task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
            Assert.True(recovered.Success, recovered.ErrorMessage);
            Assert.Equal(AccessRemediationStatuses.Verified, task.Status);
            Assert.Equal(ExecutionQueueStatuses.Completed, (await db.ExecutionQueueItems.SingleAsync()).Status);
            Assert.Equal(2, await db.AutomatedRemediationRuns.CountAsync(x => x.AccessRemediationTaskId == task.Id && x.Status == "Failed"));
            Assert.Single(await db.Accounts.ToListAsync());
        }
    }

    [Theory]
    [InlineData("resolve-not-found", AccessRemediationFailureCodes.IdentityNotFound)]
    [InlineData("fail", AccessRemediationFailureCodes.IdentityQueryFailed)]
    public async Task SynchronizationResolvesIdentityOncePerAttemptAndDoesNotInventExecutedQueries(string mode, string code)
        => await VerifySynchronizationFailuresAsync(mode, code);

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task SynchronizationDistinguishesIdentityFailureFromLaterQueryFailureOnSql()
    {
        const string prefix = "SATAxisIdentitySyncTest_";
        var databaseName = prefix + Guid.NewGuid().ToString("N");
        var connectionString = new SqlConnectionStringBuilder { DataSource = "localhost", InitialCatalog = databaseName,
            IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10 }.ConnectionString;
        try
        {
            await VerifySynchronizationFailuresAsync("resolve-not-found", AccessRemediationFailureCodes.IdentityNotFound, connectionString);
        }
        finally
        {
            if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            using var pool = new SqlConnection(connectionString);
            SqlConnection.ClearPool(pool);
            await using var master = new SqlConnection(new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" }.ConnectionString);
            await master.OpenAsync();
            await using var command = master.CreateCommand();
            command.CommandText = $"IF DB_ID(N'{databaseName}') IS NOT NULL BEGIN ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]; END";
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task VerifySynchronizationFailuresAsync(string mode, string code, string? sqlConnectionString = null)
    {
        var invocationLog = Path.GetTempFileName();
        try
        {
            var executable = ResolveExternalProcessAdapterPath();
            string Command(string argument) => System.Text.Json.JsonSerializer.Serialize(new
            {
                executable, arguments = new[] { argument, "--invocation-log", invocationLog },
                workingDirectory = Path.GetDirectoryName(executable), successExitCodes = new[] { 0 }
            });
            var (db, definition) = await CreateExternalResolutionTestContextAsync(
                TechnicalConnectionTypes.CommandLine, "CommandLine", Command(mode), sqlConnectionString);
            await using (db)
            {
                var connector = await db.Connectors.SingleAsync();
                var person = new Person { EmployeeNumber = "SYNC-IDENTIDAD", FirstName = "Persona", LastName = "Prueba" };
                db.Persons.Add(person);
                await db.SaveChangesAsync();
                var account = new Account { Username = "cuenta-sync", PersonId = person.Id,
                    TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId, Status = "Active" };
                db.Accounts.Add(account);
                await db.SaveChangesAsync();
                var relation = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
                    TechnicalConnectionId = connector.TechnicalConnectionId, ResolutionStatus = "PendingResolution" };
                db.AccountTechnicalConnections.Add(relation);
                await db.SaveChangesAsync();
                var recipient = new ApplicationConnectorAccountRecipient { AccountTechnicalConnectionId = relation.Id,
                    PersonId = person.Id, BusinessApplicationConnectorId = definition.Id, Status = "Active" };
                db.ApplicationConnectorAccountRecipients.Add(recipient);
                var resource = new TechnicalAccessResource { Code = "SYNC-RECURSO",
                    TechnicalConnectionId = connector.TechnicalConnectionId, BusinessApplicationId = definition.BusinessApplicationId };
                db.TechnicalAccessResources.Add(resource);
                await db.SaveChangesAsync();
                for (var index = 1; index <= 8; index++)
                    db.TechnicalPermissions.Add(new TechnicalPermission { Code = $"SYNC-{index}", Name = $"Permiso {index}",
                        BusinessApplicationId = definition.BusinessApplicationId, ConnectorId = connector.Id,
                        TechnicalAccessResourceId = resource.Id, Status = "Active" });
                db.TechnicalRoles.Add(new TechnicalRole { Code = "SYNC-ROL", Name = "Rol de prueba",
                    BusinessApplicationId = definition.BusinessApplicationId, ConnectorId = connector.Id,
                    TechnicalAccessResourceId = resource.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                    Status = "Active" });
                    db.ConnectorOperationConfigurations.Add(new ConnectorOperationConfiguration { ConnectorId = connector.Id,
                        OperationType = TechnicalPermissionOperationTypes.Query,
                        ExecutionMode = TechnicalPermissionExecutionModes.Automatic, CommandTemplate = Command("fail"), MaxRetries = 1,
                        IdempotencyMode = TechnicalPermissionIdempotencyModes.Executor });
                var task = new AccessRemediationTask { TaskNumber = "SYNC-REINTENTO",
                    RemediationType = "GovernedApplicationConnectorAccountRecipientSynchronization",
                    PersonId = person.Id, AccountId = account.Id, BusinessApplicationId = definition.BusinessApplicationId,
                    ConnectorId = connector.Id, AccountTechnicalConnectionId = relation.Id,
                    ApplicationConnectorAccountRecipientId = recipient.Id, IsAutomatic = true, IsDryRunOnly = false,
                    Status = AccessRemediationStatuses.PendingExecution };
                db.AccessRemediationTasks.Add(task);
                await db.SaveChangesAsync();
                foreach (var permission in await db.TechnicalPermissions.ToListAsync())
                    db.TechnicalPermissionOperations.Add(new TechnicalPermissionOperation
                    {
                        TechnicalPermissionId = permission.Id, OperationType = TechnicalPermissionOperationTypes.Query,
                        ExecutionMode = TechnicalPermissionExecutionModes.InheritConnector
                    });
                await db.SaveChangesAsync();
                var queue = new ExecutionQueueService(db);
                var queued = await queue.EnqueueAsync(new EnqueueExecutionRequest(ExecutionQueueTypes.AccessRemediationExecution,
                    PayloadJson: System.Text.Json.JsonSerializer.Serialize(new { accessRemediationTaskId = task.Id }),
                    EntityType: nameof(AccessRemediationTask), InternalEntityId: task.Id));
                var audit = new IdentityTestAuditWriter();
                var recipientAccess = new ApplicationConnectorAccountRecipientAccessService(db, null!, null!, audit);
                var impact = new AccessImpactService(db, audit, null!, null!, recipientAccess);
                var dispatcher = new ExecutionQueueJobDispatcher(
                    [new AccessImpactQueueJobHandler(impact, null!, null!, null!, null!, null!, null!)],
                    new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
                async Task<CompleteExecutionQueueItemRequest> ExecuteAsync()
                {
                    var claimed = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-sync", TimeSpan.FromMinutes(10)));
                    var completion = await dispatcher.ProcessAsync(claimed, new IdentityTestRuntime(), CancellationToken.None);
                    Assert.False(completion.Success);
                    await queue.CompleteOwnedByInternalIdAsync(claimed.Id, "worker-sync", completion);
                    return completion;
                }
                for (var attempt = 1; attempt <= 2; attempt++)
                {
                    await ExecuteAsync();
                    task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
                    Assert.Null((await queue.GetByInternalIdAsync(queued.Id))!.RetryBlockReason);
                    var page = await queue.ListAsync(new SATAxis.Application.Common.PagedRequest());
                    Assert.Null(page.Items.Single(x => x.Id == queued.Id).RetryBlockReason);
                    Assert.Equal(attempt, File.ReadAllLines(invocationLog).Length);
                    Assert.Equal(code, AccessRemediationFailureCodes.GetManualRetryFailureCode(task.ResultSummary));
                    using var result = System.Text.Json.JsonDocument.Parse(task.ResultSummary);
                    var operations = result.RootElement.GetProperty("operations").EnumerateArray().ToArray();
                    Assert.Equal(9, operations.Length);
                    Assert.All(operations, x => Assert.False(x.GetProperty("Executed").GetBoolean()));
                    Assert.Equal(operations[0].GetProperty("Message").GetString(), task.ErrorMessage);
                    Assert.DoesNotContain(" | ", task.ErrorMessage);
                    Assert.Null(await queue.ClaimNextAsync("worker-sync", TimeSpan.FromMinutes(10)));
                    await queue.RetryByInternalIdAsync(queued.Id);
                }
                // La evidencia posterior a Query requiere el proveedor SQL real.
                if (!db.Database.IsRelational()) return;
                // Ahora la identidad se verifica, pero falla la consulta de accesos posterior.
                connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == connector.Id);
                SetIdentityQuery(connector, "lookupByNameCommandTemplate", Command("resolve"));
                await db.SaveChangesAsync();
                var queryFailure = await ExecuteAsync();
                task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id);
                relation = await db.AccountTechnicalConnections.SingleAsync(x => x.Id == relation.Id);
                Assert.Equal("Verified", relation.ResolutionStatus);
                Assert.True(queryFailure.ErrorCode == AccessRemediationFailureCodes.ObservationFailed,
                    $"Código={queryFailure.ErrorCode}; causa={queryFailure.ErrorMessage}");
                Assert.Equal(AccessRemediationFailureCodes.ObservationFailed,
                    AccessRemediationFailureCodes.GetManualRetryFailureCode(task.ResultSummary));
                var calls = File.ReadAllLines(invocationLog).Skip(2).ToArray();
                Assert.Equal("resolve", calls[0]);
                // Una resolución y nueve Query. El código 7 es un fallo no transitorio:
                // MaxRetries=1 e idempotencia no autorizan repetir ese error.
                Assert.Equal(10, calls.Length);
                Assert.All(calls.Skip(1), x => Assert.Equal("fail", x));
                using var queried = System.Text.Json.JsonDocument.Parse(task.ResultSummary);
                var queriedOperations = queried.RootElement.GetProperty("operations").EnumerateArray().ToArray();
                Assert.Equal(9, queriedOperations.Length);
                Assert.All(queriedOperations,
                    x => Assert.True(x.GetProperty("Executed").GetBoolean()));
                Assert.True(AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(task.ResultSummary));
            }
        }
        finally { File.Delete(invocationLog); }
    }

    [Fact]
    public async Task SqlIdentityExceptionUsesSpanishOperationalMessageAndKeepsTechnicalEvidence()
    {
        var (db, definition) = await CreateExternalResolutionTestContextAsync(
            TechnicalConnectionTypes.SqlServer, "Sql", "SELECT @username");
        await using (db)
        {
            // No se configura una conexión SQL: el proveedor falla antes de abrir la red.
            var connector = await db.Connectors.SingleAsync();
            var account = new Account { Username = "cuenta-sin-configuracion",
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
            db.Accounts.Add(account);
            await db.SaveChangesAsync();
            var service = new AccessImpactService(db, null!, null!, null!);
            var method = typeof(AccessImpactService).GetMethod("ResolveExternalAccountAsync",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            // La reflexión exige indicar también preparedConfiguration, aunque sea opcional.
            var execution = (Task)method.Invoke(service,
                [account, connector, definition.BusinessApplicationId, new Dictionary<string, string>(), CancellationToken.None, null, false, true, null])!;
            await execution;
            var relation = await db.AccountTechnicalConnections.SingleAsync();
            Assert.Equal(AccountTechnicalConnectionResolutionStatuses.TechnicalError, relation.ResolutionStatus);
            using var evidence = System.Text.Json.JsonDocument.Parse(relation.ResolutionEvidenceJson);
            Assert.StartsWith("No se pudo consultar la identidad externa.", evidence.RootElement.GetProperty("message").GetString());
            Assert.Contains("Exception", evidence.RootElement.GetProperty("technicalError").GetString());
            Assert.NotEqual(evidence.RootElement.GetProperty("message").GetString(),
                evidence.RootElement.GetProperty("technicalError").GetString());
        }
    }

    private sealed class IdentityTestRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken,
            string? checkpointToken = null) => Task.CompletedTask;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class IdentityTestAuditWriter : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => Task.CompletedTask;
    }

    [Fact]
    public void ConsolidatedMigrationCreatesTheFinalBusinessApplicationConnectorIndexes()
    {
        var migrationPath = Assert.Single(Directory.GetFiles(
            Path.Combine(Root, "backend", "src", "SATAxis.Infrastructure", "Migrations"),
            "*_SchemaChange001.cs"));
        var migration = File.ReadAllText(migrationPath);
        Assert.Contains("IX_BusinessApplicationConnector_BusinessApplicationId_ConnectorId", migration, StringComparison.Ordinal);
        Assert.Contains("IX_BusinessApplicationConnector_Connector", migration, StringComparison.Ordinal);
        Assert.Contains("[IsDeleted] = 0", migration, StringComparison.Ordinal);
        Assert.DoesNotContain("BusinessApplicationConnector_BusinessApplicationId_TechnicalPlatformId", migration, StringComparison.Ordinal);
    }

    [Fact]
    public void TechnicalRolesAndPermissionsDeriveTheirTechnicalPlatformFromTheConnector()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("technical-access-scope-model-" + Guid.NewGuid().ToString("N"))
            .Options;

        using var db = new SataxisDbContext(options);
        var role = db.Model.FindEntityType(typeof(TechnicalRole));
        Assert.NotNull(role);
        Assert.True(role!.FindProperty("BusinessApplicationId")!.IsNullable);
        Assert.True(role.FindProperty("ConnectorId")!.IsNullable);
        Assert.True(role.FindProperty(nameof(TechnicalRole.TechnicalAccessResourceId))!.IsNullable);
        Assert.Contains(role.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(BusinessApplication));
        Assert.DoesNotContain(role.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalPlatform));
        Assert.Contains(role.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(Connector));
        Assert.Contains(role.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalAccessResource));

        var permission = db.Model.FindEntityType(typeof(TechnicalPermission));
        Assert.NotNull(permission);
        Assert.False(permission!.FindProperty("BusinessApplicationId")!.IsNullable);
        Assert.False(permission.FindProperty("ConnectorId")!.IsNullable);
        Assert.False(permission.FindProperty("TechnicalAccessResourceId")!.IsNullable);
        Assert.Contains(permission.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(BusinessApplication));
        Assert.Contains(permission.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(Connector));
        Assert.Contains(permission.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalAccessResource));
        Assert.DoesNotContain(permission.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalPlatform));

        var migrationPath = Assert.Single(Directory.GetFiles(
            Path.Combine(Root, "backend", "src", "SATAxis.Infrastructure", "Migrations"),
            "*_SchemaChange001.cs"));
        var migration = File.ReadAllText(migrationPath);
        Assert.Contains("FK_TechnicalRole_BusinessApplication_BusinessApplicationId", migration, StringComparison.Ordinal);
        Assert.Contains("FK_TechnicalRole_Connector_ConnectorId", migration, StringComparison.Ordinal);
        Assert.Contains("FK_TechnicalRole_TechnicalAccessResource_TechnicalAccessResourceId", migration, StringComparison.Ordinal);
        Assert.Contains("FK_TechnicalPermission_BusinessApplication_BusinessApplicationId", migration, StringComparison.Ordinal);
        Assert.Contains("FK_TechnicalPermission_Connector_ConnectorId", migration, StringComparison.Ordinal);
        Assert.Contains("FK_TechnicalPermission_TechnicalAccessResource_TechnicalAccessResourceId", migration, StringComparison.Ordinal);
    }

    [Fact]
    public void TechnicalRoleCompositionUsesTypedReceivingAndContributingSemantics()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("technical-role-composition-model-" + Guid.NewGuid().ToString("N"))
            .Options;

        using var db = new SataxisDbContext(options);
        var entity = db.Model.FindEntityType(typeof(TechnicalRoleComposition));
        Assert.NotNull(entity);
        Assert.Null(entity!.FindProperty("IsRequired"));
        Assert.Null(entity.FindProperty("IsAllowed"));
        Assert.Null(entity.FindProperty("IsForbidden"));
        Assert.Null(entity.FindProperty("TechnicalPlatformId"));
        Assert.Null(entity.FindProperty("BusinessApplicationId"));
        Assert.Null(entity.FindProperty("SourceMatrixVersionId"));
        Assert.Null(entity.FindProperty("Source"));
        Assert.Null(entity.FindProperty("Status"));
        Assert.Null(entity.FindProperty("Notes"));
        foreach (var propertyName in new[]
                 {
                     "CreatedAt", "CreatedBySysUserId", "CreatedBySysUserPublicId",
                     "UpdatedAt", "UpdatedBySysUserId", "UpdatedBySysUserPublicId",
                     "DeletedAt", "DeletedBySysUserId", "DeletedBySysUserPublicId",
                     "IsDeleted", "RowVersion"
                 })
            Assert.Null(entity.FindProperty(propertyName));
        Assert.Null(entity.FindProperty("RelationKind"));
        var roleForeignKeys = entity.GetForeignKeys()
            .Where(x => x.PrincipalEntityType.ClrType == typeof(TechnicalRole))
            .ToArray();
        Assert.Equal(2, roleForeignKeys.Length);
        Assert.All(roleForeignKeys, foreignKey => Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior));
        var pairIndex = Assert.Single(entity.GetIndexes().Where(x =>
            x.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(TechnicalRoleComposition.ReceivingTechnicalRoleId), nameof(TechnicalRoleComposition.ContributingTechnicalRoleId)])));
        Assert.True(pairIndex.IsUnique);
        Assert.Null(pairIndex.GetFilter());
        var contributingIndex = Assert.Single(entity.GetIndexes().Where(x =>
            x.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(TechnicalRoleComposition.ContributingTechnicalRoleId)])));
        Assert.Null(contributingIndex.GetFilter());
    }

    [Fact]
    public void TechnicalRoleExecutionModelIsExplicitAndKeptInTheInitialSchema()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("technical-role-execution-model-" + Guid.NewGuid().ToString("N"))
            .Options;

        using var db = new SataxisDbContext(options);
        var role = db.Model.FindEntityType(typeof(TechnicalRole));
        Assert.NotNull(role);
        Assert.False(role!.FindProperty(nameof(TechnicalRole.MaterializationMode))!.IsNullable);
        Assert.False(role.FindProperty(nameof(TechnicalRole.DefaultTargetScope))!.IsNullable);

        var operation = db.Model.FindEntityType(typeof(TechnicalRoleOperation));
        Assert.NotNull(operation);
        Assert.False(operation!.FindProperty(nameof(TechnicalRoleOperation.ConfigurationSource))!.IsNullable);
        Assert.True(operation.FindProperty(nameof(TechnicalRoleOperation.ExecutionMode))!.IsNullable);
        Assert.True(operation.FindProperty(nameof(TechnicalRoleOperation.TargetScope))!.IsNullable);
        Assert.Contains(operation.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalRole));
        var operationIndex = Assert.Single(operation.GetIndexes().Where(x =>
            x.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(TechnicalRoleOperation.TechnicalRoleId), nameof(TechnicalRoleOperation.OperationType)])));
        Assert.True(operationIndex.IsUnique);

        var rolePermission = db.Model.FindEntityType(typeof(TechnicalRolePermission));
        Assert.NotNull(rolePermission);
        Assert.Contains(rolePermission!.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalRole));
        Assert.Contains(rolePermission.GetForeignKeys(), foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(TechnicalPermission));
        var rolePermissionIndex = Assert.Single(rolePermission.GetIndexes().Where(x =>
            x.Properties.Select(property => property.Name).SequenceEqual(
                [nameof(TechnicalRolePermission.TechnicalRoleId), nameof(TechnicalRolePermission.TechnicalPermissionId)])));
        Assert.True(rolePermissionIndex.IsUnique);

        var migrationPath = Assert.Single(Directory.GetFiles(
            Path.Combine(Root, "backend", "src", "SATAxis.Infrastructure", "Migrations"),
            "*_SchemaChange001.cs"));
        var migration = File.ReadAllText(migrationPath);
        Assert.Contains("MaterializationMode = table.Column", migration, StringComparison.Ordinal);
        Assert.Contains("DefaultTargetScope = table.Column", migration, StringComparison.Ordinal);
        Assert.Contains("name: \"TechnicalRoleOperation\"", migration, StringComparison.Ordinal);
        Assert.Contains("ConfigurationSource = table.Column", migration, StringComparison.Ordinal);
        Assert.Contains("FK_TechnicalRolePermission_TechnicalRole_TechnicalRoleId", migration, StringComparison.Ordinal);
        Assert.Contains("FK_TechnicalRolePermission_TechnicalPermission_TechnicalPermissionId", migration, StringComparison.Ordinal);
    }

    [Fact]
    public void CertificationPersistsPhysicalTargetsWithoutTurningCapabilitiesIntoItems()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("technical-role-certification-model-" + Guid.NewGuid().ToString("N"))
            .Options;

        using var db = new SataxisDbContext(options);
        var item = db.Model.FindEntityType(typeof(CertificationItem));
        Assert.NotNull(item);
        Assert.NotNull(item!.FindProperty(nameof(CertificationItem.FulfillmentTargetSnapshotJson)));
        Assert.NotNull(item.FindProperty(nameof(CertificationItem.EffectiveCapabilitiesSnapshotJson)));
        Assert.NotNull(item.FindProperty(nameof(CertificationItem.TechnicalRoleResolutionSnapshotJson)));

        var deviation = db.Model.FindEntityType(typeof(AccessDeviation));
        Assert.NotNull(deviation);
        Assert.NotNull(deviation!.FindProperty(nameof(AccessDeviation.TechnicalRoleId)));

        var service = Read("backend", "src", "SATAxis.Infrastructure", "Services", "CertificationCampaignApplicationService.cs");
        var itemBuilder = Read(
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Services",
            "CertificationItemBuilder.cs"
        );
        var scope = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "CertificationScopeResolver.cs");
        Assert.Contains("TechnicalRoleExecutionResolver", service, StringComparison.Ordinal);
        Assert.Contains("!x.ParentTechnicalRoleId.HasValue", service, StringComparison.Ordinal);
        Assert.Contains("FulfillmentTargetSnapshotJson", itemBuilder, StringComparison.Ordinal);
        Assert.Contains("EffectiveCapabilitiesSnapshotJson", itemBuilder, StringComparison.Ordinal);
        Assert.Contains("TechnicalRoleResolutionSnapshotJson", itemBuilder, StringComparison.Ordinal);
        Assert.Contains("EmptyTechnicalScopeAccessKind", service, StringComparison.Ordinal);
        Assert.Contains("UnionResolvedRoleTargets", scope, StringComparison.Ordinal);
        Assert.DoesNotContain("ExpandRoleClosure", scope, StringComparison.Ordinal);
    }

    [Fact]
    public void RoleAndPermissionRemediationUseTheirRealTechnicalTargets()
    {
        var service = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs");
        Assert.DoesNotContain("syntheticRole", service, StringComparison.Ordinal);
        Assert.DoesNotContain("RoleType = \"Permission\"", service, StringComparison.Ordinal);
        Assert.Contains("ExecutePlatformWithRetryAsync(connector, null, permission", service, StringComparison.Ordinal);
        Assert.Contains("LoadTechnicalRoleExecutionPlanAsync", service, StringComparison.Ordinal);
        Assert.Contains("TechnicalRoleGraphResolutionService", service, StringComparison.Ordinal);
        Assert.Contains("ExecuteRolePlatformOperationAsync", service, StringComparison.Ordinal);
        Assert.Contains("TechnicalAccessRuntimeCommand", service, StringComparison.Ordinal);
        Assert.Contains("TechnicalRoleResolvedKinds.TechnicalRole", service, StringComparison.Ordinal);
        Assert.Contains("BuildResolvedRoleEffectiveOperationSnapshot", service, StringComparison.Ordinal);
        Assert.Contains("TechnicalRoleId,TechnicalPermissionId,Operation", service, StringComparison.Ordinal);
        Assert.Contains("RecordVerifiedRoleStateAsync", service, StringComparison.Ordinal);
        Assert.Contains("AssignmentSourcesSnapshotJson", service, StringComparison.Ordinal);
        Assert.Contains("AccessImpactExecutorKind.ActiveDirectoryLdap => await ExecuteActiveDirectoryAsync(connector, role, permission", service, StringComparison.Ordinal);
        Assert.Contains("AccessImpactExecutorKind.SqlServer or AccessImpactExecutorKind.Odbc => await ExecuteSqlAsync(connector, role, permission", service, StringComparison.Ordinal);
        Assert.Contains("AccessImpactExecutorKind.PowerShell => await ExecutePowerShellAsync", service, StringComparison.Ordinal);
        Assert.Contains("AccessImpactExecutorKind.CommandLine => await ExecuteCommandLineAsync", service, StringComparison.Ordinal);
        Assert.Contains("TechnicalRoleCompositions", service, StringComparison.Ordinal);
        Assert.Contains("connector, role, null, account", service, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void PermissionExecutionResolvesAndPersistsExternalIdentityBeforeOperating()
    {
        var service = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs");
        var executorSelector = Read(
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Services",
            "AccessImpactExecutorSelector.cs"
        );
        var accountTechnicalConnectionStatuses = Read("backend", "src", "SATAxis.Domain", "Entities", "Access", "AccountTechnicalConnectionResolutionStatuses.cs");
        var connectorDialog = Read("frontend", "src", "features", "connectors", "components", "ConnectorEditorForm.tsx");
        var commandEditor = Read("frontend", "src", "features", "connectors", "components", "ConnectorCommandEditor.tsx");
        var technicalConnectionFields = Read("frontend", "src", "features", "connectors", "components", "TechnicalConnectionFields.tsx");

        Assert.Contains("ResolveExternalAccountAsync", service, StringComparison.Ordinal);
        Assert.Contains("ResolveExternalAccountResolutionExecutor", service, StringComparison.Ordinal);
        Assert.Contains("ExternalAccountResolutionExecutors", executorSelector, StringComparison.Ordinal);
        Assert.Contains("AccessImpactExecutorKind.CommandLine", executorSelector, StringComparison.Ordinal);
        Assert.Contains("LookupByExternalIdCommandTemplate", service, StringComparison.Ordinal);
        Assert.Contains("LookupByNameCommandTemplate", service, StringComparison.Ordinal);
        Assert.Contains("@ExternalAccountId", service, StringComparison.Ordinal);
        Assert.Contains("SATAXIS_RESOLUTION_INPUT", service, StringComparison.Ordinal);
        Assert.Contains("SqlReadOnlyStatementValidator.Validate(sql)", service, StringComparison.Ordinal);
        Assert.Contains("psi.ArgumentList.Add(\"AllSigned\")", service, StringComparison.Ordinal);
        Assert.Contains("RunCommandLineDefinitionAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("psi.ArgumentList.Add(\"Bypass\")", service, StringComparison.Ordinal);
        Assert.DoesNotContain("Environment.GetEnvironmentVariable(\"COMSPEC\")", service, StringComparison.Ordinal);
        Assert.Contains("BlockedByExternalIdentityConflict", service, StringComparison.Ordinal);
        Assert.Contains("AccountTechnicalConnectionResolutionStatuses.Recreated", service, StringComparison.Ordinal);
        Assert.Contains("GovernedAccountResolveOrLink", service, StringComparison.Ordinal);
        Assert.Contains("FailureCode: verified ? null : AccessRemediationFailureCodes.ForIdentity(identity.ResolutionStatus)", service, StringComparison.Ordinal);
        Assert.Contains("SATAxis no creó la Cuenta física", service, StringComparison.Ordinal);
        Assert.DoesNotContain("GovernedAccountCreateOrLink", service, StringComparison.Ordinal);
        Assert.DoesNotContain("ExecuteExternalAccountCreationAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateAccountCommandTemplate", service, StringComparison.Ordinal);
        Assert.Contains("ExecuteCommandLineIdentityScriptAsync", service, StringComparison.Ordinal);
        Assert.Contains("AuditValueSanitizer.Serialize(payload)", service, StringComparison.Ordinal);
        Assert.Contains("RedactSensitivePayloadValues", service, StringComparison.Ordinal);
        Assert.Contains("requestedAccountTechnicalConnectionId", service, StringComparison.Ordinal);
        Assert.Contains("ValidateGovernedPermissionTaskAsync", service, StringComparison.Ordinal);
        Assert.Contains("IdempotencyKey = Guid.NewGuid()", service, StringComparison.Ordinal);
        Assert.Contains("NameMatched", accountTechnicalConnectionStatuses, StringComparison.Ordinal);
        Assert.Contains("NaturalKeyVerified", accountTechnicalConnectionStatuses, StringComparison.Ordinal);
        Assert.Contains("Buscar cuenta por nombre", connectorDialog, StringComparison.Ordinal);
        Assert.Contains("lookupByExternalIdCommandTemplate", connectorDialog, StringComparison.Ordinal);
        Assert.Contains("successExitCodes", commandEditor, StringComparison.Ordinal);
        Assert.DoesNotContain("API REST/OData", connectorDialog, StringComparison.Ordinal);
        Assert.DoesNotContain("kind === 'GenericRestApi'", connectorDialog, StringComparison.Ordinal);
        Assert.Contains("URL base del API", technicalConnectionFields, StringComparison.Ordinal);
        Assert.DoesNotContain("Creación de Cuenta (opcional)", connectorDialog, StringComparison.Ordinal);
        Assert.Contains("testaccountresolution", BackendSourceGroupReader.ReadCrudControllerSources(), StringComparison.Ordinal);
    }

    [Fact]
    public void ActiveDirectoryAndSqlOperateOnTheResolvedExternalIdentity()
    {
        var service = Read("backend", "src", "SATAxis.Infrastructure", "Services", "AccessImpactService.cs");
        var sqlReadOnlyStatementValidator = Read(
            "backend",
            "src",
            "SATAxis.Infrastructure",
            "Services",
            "SqlReadOnlyStatementValidator.cs"
        );
        var controllers = BackendSourceGroupReader.ReadCrudControllerSources();

        Assert.Contains("FindUserDnByExternalIdentity", service, StringComparison.Ordinal);
        Assert.Contains("IsDirectMember", service, StringComparison.Ordinal);
        Assert.Contains("SizeLimit = 2", service, StringComparison.Ordinal);
        Assert.Contains("No se ejecutó la operación por nombre", service, StringComparison.Ordinal);
        Assert.DoesNotContain("FindUserDn(connection, baseDn, account.Username)", service, StringComparison.Ordinal);
        Assert.Contains("new ExternalAccountObservation(1, sid, \"SID\"", service, StringComparison.Ordinal);
        Assert.Contains("AlternativeExternalAccountId: objectGuid", service, StringComparison.Ordinal);
        Assert.Contains("CanReplaceExistingExternalIdentifier: canReplaceExistingExternalIdentifier", service, StringComparison.Ordinal);
        Assert.Contains("x.ExternalAccountId == alternativeExternalAccountId", service, StringComparison.Ordinal);
        Assert.Contains("x.ExternalScope == externalScope", service, StringComparison.Ordinal);
        Assert.DoesNotContain("var preferSid", service, StringComparison.Ordinal);
        Assert.Contains("ResolveActiveDirectoryGroupAsync", service, StringComparison.Ordinal);
        Assert.Contains("TechnicalAccessResourceIdentityPersistence.PersistAsync", service, StringComparison.Ordinal);
        Assert.Contains("_db, resource, observation.SecurityIdentifier, \"SID\", observation.DistinguishedName", service, StringComparison.Ordinal);
        Assert.DoesNotContain("resource.ExternalReference = observation.SecurityIdentifier", service, StringComparison.Ordinal);
        Assert.DoesNotContain("resource.ResourcePath = observation.DistinguishedName", service, StringComparison.Ordinal);
        Assert.Contains("var resourcePath = NormalizeActiveDirectoryResourceReference(resource.ResourcePath)", service, StringComparison.Ordinal);
        Assert.Contains("externalReferenceType.Contains(\"samaccountname\"", service, StringComparison.Ordinal);
        Assert.Contains("$\"(&(objectClass=group)(sAMAccountName={clean}))\"", service, StringComparison.Ordinal);
        Assert.Contains("FindGroupDnByExternalIdentity", service, StringComparison.Ordinal);
        Assert.Contains("group.SecurityIdentifier", service, StringComparison.Ordinal);
        Assert.Contains("normalizedOperation == TechnicalPermissionOperationTypes.Query", service, StringComparison.Ordinal);
        Assert.Contains("normalizedOperation == TechnicalPermissionOperationTypes.Verify", service, StringComparison.Ordinal);
        Assert.Contains("Otro Recurso Técnico de la Conexión ya identifica el mismo grupo AD", service, StringComparison.Ordinal);
        Assert.DoesNotContain("FindGroupDn(connection, baseDn, groupName)", service, StringComparison.Ordinal);
        Assert.Contains("var executionUserName = payload.GetValueOrDefault(\"resolvedAccountName\")", service, StringComparison.Ordinal);
        Assert.Contains("@ResolvedAccountName", service, StringComparison.Ordinal);
        Assert.Contains("ResolveSqlResourceIdentityAsync", service, StringComparison.Ordinal);
        Assert.Contains("_db, resource, resolvedExternalReference, externalReferenceType", service, StringComparison.Ordinal);
        Assert.Contains("No se cambió el destino de la operación automáticamente", service, StringComparison.Ordinal);
        Assert.Contains("normalizedOperation is TechnicalPermissionOperationTypes.Query or TechnicalPermissionOperationTypes.Verify", service, StringComparison.Ordinal);
        Assert.Contains("ExecuteSqlPresenceQueryAsync", service, StringComparison.Ordinal);
        Assert.Contains("SqlReadOnlyStatementValidator.Validate", service, StringComparison.Ordinal);
        Assert.Contains("No se admiten lotes ni varias sentencias SQL", sqlReadOnlyStatementValidator, StringComparison.Ordinal);
        Assert.Contains("EffectiveTemplate", service, StringComparison.Ordinal);
        Assert.Contains("IsolationLevel.Serializable", service, StringComparison.Ordinal);
        Assert.Contains("transaction.RollbackAsync", service, StringComparison.Ordinal);
        Assert.Contains("transactionRolledBack: !verified", service, StringComparison.Ordinal);
        Assert.Contains("new ExternalSqlParameter(\"@TechnicalAccessResourceId\", SqlDbType.BigInt,", service, StringComparison.Ordinal);
        Assert.Contains("new ExternalSqlParameter(\"@ExpectedPermissionPresent\", SqlDbType.Bit,", service, StringComparison.Ordinal);
        Assert.Contains("@ResourceExternalReference", service, StringComparison.Ordinal);
        Assert.DoesNotContain("sql = RenderTemplate(sql, payload)", service, StringComparison.Ordinal);
        Assert.DoesNotContain("roleCode = permission?.Code", service, StringComparison.Ordinal);
        Assert.DoesNotContain("command?.RevokeCommandTemplate ?? command?.GrantCommandTemplate", service, StringComparison.Ordinal);
        Assert.DoesNotContain("RoleCode = '{{sqlRole}}'", service, StringComparison.Ordinal);
        Assert.Contains("RequiresPostOperationIdentityVerification", service, StringComparison.Ordinal);
        Assert.Contains("RepresentsSameExternalAccount", service, StringComparison.Ordinal);
        Assert.Contains("La identidad externa fue revalidada después de la operación", service, StringComparison.Ordinal);
        var activeDirectoryExecutor = service[
            service.IndexOf("private async Task<PlatformExecutionResult> ExecuteActiveDirectoryAsync", StringComparison.Ordinal)..
            service.IndexOf("internal static async Task<PlatformExecutionResult> ExecutePowerShellAsync", StringComparison.Ordinal)];
        Assert.Contains("new ModifyRequest(groupDn, modification)", activeDirectoryExecutor, StringComparison.Ordinal);
        Assert.DoesNotContain("new AddRequest(", activeDirectoryExecutor, StringComparison.Ordinal);
        Assert.DoesNotContain("new DeleteRequest(", activeDirectoryExecutor, StringComparison.Ordinal);
        Assert.Contains("UpdatePreservingResolvedIdentityAsync", controllers, StringComparison.Ordinal);
        Assert.Contains("entity.ResolvedExternalReference = current.ResolvedExternalReference", controllers, StringComparison.Ordinal);
        Assert.Contains("ClearResolvedIdentity(entity)", controllers, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "LegacyFrontendSourceInspection")]
    public void TechnicalAccessSidebarLinksMatchTheRegisteredRoutes()
    {
        var menu = Read("frontend", "src", "config", "navigationMenu.ts");
        var routes = Read("frontend", "src", "app", "App.tsx");
        var governanceSettings = Read("frontend", "src", "features", "system-settings", "components", "SystemSettingsGovernanceSection.tsx");
        var settingsContent = Read("frontend", "src", "features", "system-settings", "components", "SystemSettingsContent.tsx");
        var automaticDispatcher = Read("backend", "src", "SATAxis.Infrastructure", "Operations", "AutomaticAccessRemediationDispatcher.cs");
        var accessChangeController = Read("backend", "src", "SATAxis.Api", "Controllers", "AccessChangeTasksController.cs");
        var enterpriseConfiguration = Read("backend", "src", "SATAxis.Infrastructure", "Services", "EnterpriseConfigurationService.cs");
        var pendingChangesHook = Read("frontend", "src", "features", "access-change-tasks", "api", "accessChangeTasksApi.ts");

        Assert.Contains("to: '/technicalroles'", menu, StringComparison.Ordinal);
        Assert.Contains("to: '/technicalpermissions'", menu, StringComparison.Ordinal);
        Assert.Contains("path=\"technicalroles\"", routes, StringComparison.Ordinal);
        Assert.Contains("path=\"technicalpermissions\"", routes, StringComparison.Ordinal);
        Assert.Contains("to: '/accessgovernancepolicies'", menu, StringComparison.Ordinal);
        Assert.Contains("to: '/access-approval-policy'", menu, StringComparison.Ordinal);
        Assert.Contains("value(\"WorkerDispatch.TechnicalAccessChange\")", governanceSettings, StringComparison.Ordinal);
        Assert.Contains("setValue(\"WorkerDispatch.AccessModelChange\"", governanceSettings, StringComparison.Ordinal);
        Assert.DoesNotContain("Remediación de plataforma fuera de esta fase", governanceSettings, StringComparison.Ordinal);
        Assert.Contains("<SystemSettingsGovernanceSection value={settings.value} setValue={settings.setValue} />", settingsContent, StringComparison.Ordinal);
        Assert.Contains("path=\"access-approval-policy\"", routes, StringComparison.Ordinal);
        Assert.Contains("<AccessApprovalPolicyPage />", routes, StringComparison.Ordinal);
        Assert.Contains("path=\"accessgovernancepolicies\"", routes, StringComparison.Ordinal);
        Assert.Contains("<AccessGovernancePoliciesPage />", routes, StringComparison.Ordinal);
        Assert.Contains("WorkerDispatchGroups.TechnicalAccessChange", automaticDispatcher, StringComparison.Ordinal);
        Assert.Contains("WorkerDispatchModes.AutomaticAfterApproval", automaticDispatcher, StringComparison.Ordinal);
        Assert.Contains("ExecutionQueueTypes.AccessRemediationExecution", automaticDispatcher, StringComparison.Ordinal);
        Assert.Contains("[HttpPost(\"{taskId}/retrydispatch\")]", accessChangeController, StringComparison.Ordinal);
        Assert.DoesNotContain("retry-dispatch", accessChangeController, StringComparison.Ordinal);
        Assert.Contains("/api/accesschangetasks/${id}/retrydispatch", pendingChangesHook, StringComparison.Ordinal);
        Assert.Contains("WorkerDispatchParameterKeys.TechnicalAccessChange", enterpriseConfiguration, StringComparison.Ordinal);
        Assert.Contains("WorkerDispatchParameterKeys.AccessModelChange", enterpriseConfiguration, StringComparison.Ordinal);
        Assert.Contains("WorkerDispatchModes.Manual, WorkerDispatchModes.AutomaticAfterApproval", enterpriseConfiguration, StringComparison.Ordinal);
        Assert.DoesNotContain("AutomaticRemediationEnabled", enterpriseConfiguration, StringComparison.Ordinal);
        Assert.Contains("task.RequiredApprovalCount > task.ApprovalCount", automaticDispatcher, StringComparison.Ordinal);
        Assert.DoesNotContain("to: '/roles'", menu, StringComparison.Ordinal);
        Assert.DoesNotContain("to: '/permissions'", menu, StringComparison.Ordinal);
    }

    [Fact]
    public void TestDataCheckpointsAreAtomicAndApplicationConnectorsAreUpserted()
    {
        var service = Read("backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.cs");
        var scenario = Read("backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.EnterpriseScenario.cs");
        var documentedScenario = Read("backend", "src", "SATAxis.Infrastructure", "TestData", "Sets", "Default", "DefaultTestDataSet.DocumentedLocalScenario.cs");

        Assert.Contains("UpsertBusinessApplicationConnectorAndTrackAsync", service, StringComparison.Ordinal);
        Assert.Contains("SataxisEfTransaction.ExecuteAsync(_db, async ct =>", service, StringComparison.Ordinal);
        Assert.Contains("IsolationLevel.Serializable", service, StringComparison.Ordinal);
        Assert.Contains("manifestEntryAdded", service, StringComparison.Ordinal);
        Assert.Contains("manifest.Remove<TEntity>(entity.Id)", service, StringComparison.Ordinal);
        Assert.Contains("PurgeResidualBusinessApplicationConnectorsAsync", service, StringComparison.Ordinal);
        Assert.DoesNotContain("persisted.IsDeleted = false;", service, StringComparison.Ordinal);
        Assert.DoesNotContain("persisted.DeletedAt = null;", service, StringComparison.Ordinal);
        Assert.Equal(2, CountOccurrences(scenario, "UpsertBusinessApplicationConnectorAndTrackAsync(manifest"));
        Assert.Contains("TechnicalConnectionTypes.ActiveDirectoryLdap", scenario, StringComparison.Ordinal);
        Assert.Contains("TechnicalConnectionTypes.SqlServer", scenario, StringComparison.Ordinal);
        Assert.Contains("new DocumentedPermissionDefinition(\"Navegacion_Estandar\", \"Navegacion_Estandar\", \"Internet\")", documentedScenario, StringComparison.Ordinal);
        Assert.Contains("ExternalReferenceType = \"SamAccountName\"", documentedScenario, StringComparison.Ordinal);
        Assert.DoesNotContain("ResourcePath = $\"AD:GROUPS:", documentedScenario, StringComparison.Ordinal);
    }

    private static async Task<(SataxisDbContext Db, BusinessApplicationConnector Definition)> CreateExternalResolutionTestContextAsync(
        string connectorType,
        string executorType,
        string lookupByName,
        string? sqlConnectionString = null
    )
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>();
        if (sqlConnectionString is not null)
            options.UseSqlServer(sqlConnectionString, sql => sql.CommandTimeout(120)
                .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema));
        else
            options.UseInMemoryDatabase("external-account-resolution-" + Guid.NewGuid().ToString("N"))
                .ConfigureWarnings(warnings => warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning));
        var db = new SataxisDbContext(options.Options);
        if (sqlConnectionString is not null) await db.Database.MigrateAsync();
        var application = new BusinessApplication { Code = "APP-RESOLVE", Name = "Aplicación", Status = "Active" };
        var platform = new TechnicalPlatform { Code = "PLT-RESOLVE", Name = "Plataforma", Status = "Active" };
        db.AddRange(application, platform);
        await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection
        {
            Code = "TECH-RESOLVE",
            Name = "Acceso técnico",
            Type = connectorType,
            TechnicalPlatformId = platform.Id,
            Status = "Active"
        };
        db.TechnicalConnections.Add(technicalConnection);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "CONN-RESOLVE",
            Name = "Conector",
            TechnicalConnectionId = technicalConnection.Id,
            Status = "Active",
            ReadOnlyMode = true
        };
        db.Connectors.Add(connector);
        await db.SaveChangesAsync();
        var definition = new BusinessApplicationConnector
        {
            BusinessApplicationId = application.Id,
            ConnectorId = connector.Id,
        };
        SetIdentityQuery(connector, "lookupByNameCommandTemplate", lookupByName);
        SetIdentityQuery(connector, "lookupByExternalIdCommandTemplate", lookupByName);
        db.BusinessApplicationConnectors.Add(definition);
        await db.SaveChangesAsync();
        return (db, definition);
    }

    private static void SetIdentityQuery(Connector connector, string key, string query)
    {
        var configuration = System.Text.Json.Nodes.JsonNode.Parse(connector.OperationalConfigurationJson)!.AsObject();
        configuration["accountSource"] = "Custom";
        configuration[key] = query;
        connector.OperationalConfigurationJson = configuration.ToJsonString();
    }

    private static string ResolveExternalProcessAdapterPath()
    {
        var configuration = TestAssemblyConfiguration.BuildConfiguration;
        var paths = new[] { configuration, "Debug", "Release" }
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(candidate => Path.Combine(
                FindRepositoryRoot(),
                "backend",
                "tests",
                "SATAxis.ExternalProcessTestAdapter",
                "bin",
                candidate,
                "net8.0",
                "SATAxis.ExternalProcessTestAdapter.exe"))
            .ToArray();
        var path = paths.FirstOrDefault(File.Exists);
        Assert.False(string.IsNullOrWhiteSpace(path),
            $"No se encontró el adaptador CommandLine de prueba. Rutas verificadas: {string.Join(", ", paths)}");
        return path!;
    }

    private static int CountOccurrences(
        string source,
        string value
    )
    {
        var count = 0;
        var offset = 0;
        while ((offset = source.IndexOf(value, offset, StringComparison.Ordinal)) >= 0)
        {
            count++;
            offset += value.Length;
        }
        return count;
    }

    private static IReadOnlyList<TechnicalPermission> ResolveActiveDirectoryPermissions(
        long connectorId,
        string externalGroup,
        string commonName,
        IReadOnlyList<TechnicalAccessResource> resources,
        IReadOnlyList<TechnicalPermission> permissions
    )
    {
        var method = typeof(ConnectorCaptureService).GetMethod(
            "ResolveActiveDirectoryPermissions",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("No se encontró el normalizador de permisos observados desde Active Directory.");
        return Assert.IsAssignableFrom<IReadOnlyList<TechnicalPermission>>(
            method.Invoke(null, new object[] { connectorId, externalGroup, commonName, resources, permissions }));
    }

    private static string Read(params string[] parts)
    {
        return File.ReadAllText(Path.Combine(new[] { Root }.Concat(parts).ToArray()));
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend")))
                return current.FullName;
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio SATAxis.");
    }
}
