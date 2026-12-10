using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

// Estas pruebas SQL acreditan decisiones y persistencia con evidencia controlada.
// No atribuyen la evidencia del fixture a una consulta externa real.
public sealed partial class RecipientNeedClosureSqlTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task VerifiedAbsenceClosesOnlySelectionAndNewNeedCanSelectAgain(bool role, bool automaticLink)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db, role);
        if (role)
        {
            (await db.ApplicationConnectorAccountRecipients.SingleAsync()).Status = "Inactive";
            await db.SaveChangesAsync();
        }
        var recipients = Service(db);
        await recipients.CompleteRetirementByInternalIdAsync(seed.TaskId);
        db.ChangeTracker.Clear();
        var retired = await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.RecipientId);
        Assert.True(retired.IsDeleted);
        Assert.Equal("Inactive", retired.Status);
        Assert.Equal("{}", retired.RetirementSnapshotJson);
        var account = await db.Accounts.IgnoreQueryFilters().SingleAsync();
        Assert.False(account.IsDeleted);
        Assert.False((await db.AccountTechnicalConnections.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.Single(await db.PlatformAccessChangeEvidence.ToArrayAsync());
        Assert.False(await recipients.TryCloseUnusedRecipientAsync(seed.RecipientId));
        Assert.Single(await db.AuditLogs.Where(x => x.TargetEntityPublicId == account.PublicId).ToArrayAsync());
        var workspace = Assert.IsType<ApplicationConnectorAccountRecipientAccessWorkspace>((await recipients.GetByInternalIdAsync(seed.PersonId)).Value);
        Assert.Empty(workspace.Items);

        await AddNeedAsync(db, seed, DateTimeOffset.UtcNow.AddMinutes(-1));
        if (automaticLink)
        {
            var policy = await db.SystemParameters.SingleOrDefaultAsync(x => x.Key == LogicalAccountRecipientPolicy.ExistingLinkKey);
            if (policy is null)
                db.SystemParameters.Add(new SystemParameter
                {
                    Key = LogicalAccountRecipientPolicy.ExistingLinkKey,
                    Value = LogicalAccountRecipientPolicy.AutomaticLink
                });
            else policy.Value = LogicalAccountRecipientPolicy.AutomaticLink;
            await db.SaveChangesAsync();
        }
        var reconciliation = await recipients.ReconcilePolicyAccountsByInternalIdAsync(seed.PersonId, "Nueva necesidad después del cierre");
        db.ChangeTracker.Clear();
        var selections = await db.ApplicationConnectorAccountRecipients.Where(x => !x.IsDeleted).ToArrayAsync();
        if (automaticLink)
        {
            Assert.True(selections.Length == 1, JsonSerializer.Serialize(reconciliation));
            var current = selections[0];
            Assert.NotEqual(seed.RecipientId, current.Id);
            Assert.Equal(seed.RelationId, current.AccountTechnicalConnectionId);
        }
        else
        {
            Assert.Empty(selections);
            Assert.True(await db.AccessDeviations.AnyAsync(x => x.PersonId == seed.PersonId
                && x.DeviationType == AccessDeviationTypes.MissingRecipientAccount
                && x.Status == AccessDeviationStatuses.Open));
        }
        Assert.True(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            .Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
    }

    [Theory]
    [InlineData("CurrentNeed")]
    [InlineData("FutureNeed")]
    [InlineData("ObservedPresent")]
    [InlineData("ObservationUnknown")]
    [InlineData("MissingEvidence")]
    [InlineData("MalformedEvidence")]
    [InlineData("ChangedIdentity")]
    [InlineData("ChangedResource")]
    [InlineData("PendingTask")]
    [InlineData("FailedTask")]
    [InlineData("ExecutedTask")]
    [InlineData("PendingModel")]
    [InlineData("UncataloguedAccess")]
    [InlineData("DryRunEvidence")]
    [InlineData("LaterUnverifiedObservation")]
    [InlineData("LaterFailedEvidence")]
    [InlineData("QueryNotExecuted")]
    [InlineData("ConnectorReadInProgress")]
    public async Task IncompleteConditionsKeepRecipient(string blocker)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db, false);
        var proof = await db.PlatformAccessChangeEvidence.SingleAsync();
        switch (blocker)
        {
            case "CurrentNeed": await AddNeedAsync(db, seed, DateTimeOffset.UtcNow.AddDays(-1)); break;
            case "FutureNeed": await AddNeedAsync(db, seed, DateTimeOffset.UtcNow.AddDays(8)); break;
            case "ObservedPresent": (await db.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState = TechnicalAccessAssignmentStates.Present; break;
            case "ObservationUnknown": (await db.AccountTechnicalPermissionAssignments.SingleAsync()).ObservedState = TechnicalAccessAssignmentStates.Unknown; break;
            case "MissingEvidence": db.Remove(proof); break;
            case "MalformedEvidence": proof.VerificationJson = "{}"; break;
            case "ChangedIdentity": (await db.AccountTechnicalConnections.SingleAsync()).ExternalAccountId = "otra-identidad"; break;
            case "ChangedResource": (await db.TechnicalAccessResources.SingleAsync()).ExternalReference = "otro-destino"; break;
            case "DryRunEvidence": (await db.AccessRemediationTasks.SingleAsync()).IsDryRunOnly = true; break;
            case "QueryNotExecuted": proof.ResultJson = JsonSerializer.Serialize(new { Executed = false, StructuredOutputJson = "{\"accessPresent\":false}" }); break;
            case "LaterUnverifiedObservation": (await db.AccountTechnicalPermissionAssignments.SingleAsync()).LastObservedAt = DateTimeOffset.UtcNow.AddSeconds(1); break;
            case "LaterFailedEvidence":
                db.Add(new PlatformAccessChangeEvidence { AccessRemediationTaskId = seed.TaskId,
                    ConnectorId = proof.ConnectorId, PersonId = seed.PersonId, AccountId = proof.AccountId,
                    TechnicalPermissionId = seed.AccessId, Operation = TechnicalPermissionOperationTypes.Query,
                    StartedAt = DateTimeOffset.UtcNow, FinishedAt = DateTimeOffset.UtcNow,
                    Error = "La consulta posterior falló", VerificationJson = "{\"Verified\":false}" });
                break;
            case "UncataloguedAccess":
            case "ConnectorReadInProgress":
                var target = await db.BusinessApplicationConnectors.SingleAsync();
                var run = new ConnectorRun { ConnectorId = target.ConnectorId,
                    TechnicalConnectionId = (await db.AccountTechnicalConnections.SingleAsync()).TechnicalConnectionId,
                    TechnicalPlatformId = (await db.Accounts.SingleAsync()).TechnicalPlatformId,
                    DryRun = false, Status = blocker == "UncataloguedAccess" ? "Completed" : "Running" };
                db.Add(run); await db.SaveChangesAsync();
                if (blocker == "UncataloguedAccess") db.Add(new DetectedTechnicalAccess { ConnectorRunId = run.Id, PersonId = seed.PersonId,
                    AccountId = (await db.Accounts.SingleAsync()).Id, BusinessApplicationId = target.BusinessApplicationId,
                    ExternalTechnicalAccessId = "sin-catalogar", TechnicalAccessName = "Acceso observado sin catalogar" });
                break;
            case "PendingTask": (await db.AccessRemediationTasks.SingleAsync()).Status = AccessRemediationStatuses.PendingApproval; break;
            case "FailedTask": (await db.AccessRemediationTasks.SingleAsync()).Status = AccessRemediationStatuses.Failed; break;
            case "ExecutedTask": (await db.AccessRemediationTasks.SingleAsync()).Status = AccessRemediationStatuses.Executed; break;
            case "PendingModel":
                await ExecutionQueueModelRegistration.RegisterNewAsync(db, new ExecutionQueueItem
                {
                    EntityType = nameof(Person), EntityId = seed.PersonId,
                    JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.UpdateAttributes,
                    Status = ExecutionQueueStatuses.Queued
                }, [seed.PersonId], null, "{}", default);
                break;
        }
        await db.SaveChangesAsync();
        Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
        db.ChangeTracker.Clear();
        Assert.False(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId)
            .Select(x => x.IsDeleted).SingleAsync());
    }

    [Fact]
    public async Task ClosureWaitsForConcurrentRegistrationAndPreservesNewNeed()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        Seed seed;
        await using (var setup = fixture.CreateContext()) seed = await SeedAsync(setup, false);
        await using var writer = fixture.CreateContext();
        await using var closer = fixture.CreateContext();
        await writer.Database.OpenConnectionAsync();
        // La reserva que usan las operaciones del modelo se mantiene mientras
        // otro contexto intenta cerrar. El lector debe esperar y ver la necesidad.
        await writer.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await writer.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(writer, default);
            await AddNeedAsync(writer, seed, DateTimeOffset.UtcNow.AddMinutes(-1));
            var closing = Service(closer).TryCloseUnusedRecipientAsync(seed.RecipientId);
            Assert.NotSame(closing, await Task.WhenAny(closing, Task.Delay(200)));
            await transaction.CommitAsync();
            Assert.False(await closing);
        });
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            .Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task WorkerRevokesLastSqlAccessAndAppliesRecipientRetention(bool role, bool keep)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE USER [cuenta_cierre] WITHOUT LOGIN; CREATE ROLE [rol_cierre]; ALTER ROLE [rol_cierre] ADD MEMBER [cuenta_cierre];");
        var seed = await SeedAsync(db, role, nativeSql: true);
        if (keep) db.SystemParameters.Add(new() { Key = AccountRecipientRetentionPolicy.ParameterKey, Value = "Keep" });
        var account = await db.Accounts.SingleAsync();
        var task = await db.AccessRemediationTasks.SingleAsync();
        task.Status = AccessRemediationStatuses.PendingExecution; task.VerifiedAt = null;
        task.IsAutomatic = true; task.RemediationType = role ? "GovernedRoleRevoke" : "GovernedPermissionRevoke";
        task.Justification = "Fin de la necesidad de esta Aplicación";
        db.RemoveRange(await db.PlatformAccessChangeEvidence.ToArrayAsync());
        var state = new TechnicalAccessAssignmentStateService(db);
        if (role)
        {
            var access = await db.TechnicalRoles.SingleAsync();
            db.Add(new TechnicalRoleOperation { TechnicalRoleId = access.Id, OperationType = "Revoke", ConfigurationSource = TechnicalRoleOperationConfigurationSources.Override, ExecutionMode = "Automatic" });
            await state.RecordVerifiedRoleStateAsync(account.Id, seed.RecipientId, access.Id, true, [], "Preparación SQL real");
        }
        else
        {
            var access = await db.TechnicalPermissions.SingleAsync();
            db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = access.Id, OperationType = "Revoke", ExecutionMode = "Automatic" });
            await state.RecordVerifiedPermissionStateAsync(account.Id, seed.RecipientId, access.Id, true, [], "Preparación SQL real");
        }
        await db.SaveChangesAsync();
        var executor = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!, Service(db));
        var result = await executor.ExecuteAccessRemediationTaskByInternalIdAsync(task.Id, new(IsDryRun: false));
        Assert.NotNull(result);
        Assert.True(result.Status == AccessRemediationStatuses.Verified, result.ErrorMessage + " " + result.ResultJson);
        db.ChangeTracker.Clear();
        Assert.Equal(!keep, await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId)
            .Select(x => x.IsDeleted).SingleAsync());
        await using var verify = new SqlConnection(db.Database.GetConnectionString()); await verify.OpenAsync();
        await using var count = new SqlCommand("SELECT COUNT(*) FROM sys.database_role_members m JOIN sys.database_principals r ON r.principal_id=m.role_principal_id WHERE r.name=N'rol_cierre'", verify);
        Assert.Equal(0, await count.ExecuteScalarAsync());
    }

    [Fact]
    public async Task FutureAgileContextKeepsPreparedRecipient()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, false);
        var starts = DateTimeOffset.UtcNow.AddDays(4);
        var tribe = new AgileTribe { Code = "TR-CIERRE", Name = "Tribe preparada", StartDate = starts };
        var role = new AgileRole { Code = "AR-CIERRE", Name = "Rol futuro" };
        db.AddRange(tribe, role); await db.SaveChangesAsync();
        var configuration = new AgileStructureRoleConfiguration { AgileRoleId = role.Id, StructureType = "Tribe", TribeId = tribe.Id };
        db.Add(configuration); await db.SaveChangesAsync();
        db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = configuration.Id, TechnicalPermissionId = seed.AccessId });
        db.Add(new PersonAgileRoleAssignment { PersonId = seed.PersonId, AgileRoleId = role.Id, StructureType = "Tribe",
            TribeId = tribe.Id, StartDate = DateTimeOffset.UtcNow.AddDays(-1) });
        await db.SaveChangesAsync();
        Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
        db.ChangeTracker.Clear();
        Assert.False(await db.ApplicationConnectorAccountRecipients.Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnverifiedSiblingPhysicalTargetKeepsRecipient(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, role);
        var target = await db.BusinessApplicationConnectors.SingleAsync(); var resource = await db.TechnicalAccessResources.SingleAsync();
        if (role) db.Add(new TechnicalPermission { Code = "P-HERMANO", Name = "Permiso todavía no verificado",
            BusinessApplicationId = target.BusinessApplicationId, ConnectorId = target.ConnectorId, TechnicalAccessResourceId = resource.Id });
        else db.Add(new TechnicalRole { Code = "R-HERMANO", Name = "Rol físico todavía no verificado",
            BusinessApplicationId = target.BusinessApplicationId, ConnectorId = target.ConnectorId, TechnicalAccessResourceId = resource.Id,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly });
        await db.SaveChangesAsync();
        var accountId = (await db.Accounts.SingleAsync()).Id;
        if (role) db.Add(new AccountTechnicalPermissionAssignment { AccountId = accountId,
            ApplicationConnectorAccountRecipientId = seed.RecipientId,
            TechnicalPermissionId = (await db.TechnicalPermissions.SingleAsync()).Id });
        else db.Add(new AccountTechnicalRoleAssignment { AccountId = accountId,
            ApplicationConnectorAccountRecipientId = seed.RecipientId,
            TechnicalRoleId = (await db.TechnicalRoles.SingleAsync()).Id });
        await db.SaveChangesAsync();
        Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
    }

    [Fact]
    public async Task OtherConnectorOnSamePlatformKeepsItsOwnSelectionAndFutureNeed()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, false);
        var original = await db.BusinessApplicationConnectors.SingleAsync();
        var relation = await db.AccountTechnicalConnections.SingleAsync(); var resource = await db.TechnicalAccessResources.SingleAsync();
        var connector = new Connector { Code = "OTRO-CON", Name = "Otro Conector de la misma Plataforma", TechnicalConnectionId = relation.TechnicalConnectionId };
        db.Add(connector); await db.SaveChangesAsync();
        var target = new BusinessApplicationConnector { BusinessApplicationId = original.BusinessApplicationId, ConnectorId = connector.Id };
        var otherRelation = new AccountTechnicalConnection { AccountId = relation.AccountId, ConnectorId = connector.Id,
            TechnicalConnectionId = relation.TechnicalConnectionId, ExternalAccountId = "otra-identidad", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
        var permission = new TechnicalPermission { Code = "P-OTRO-CON", Name = "Permiso de otro Conector",
            BusinessApplicationId = original.BusinessApplicationId, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
        db.AddRange(target, otherRelation, permission); await db.SaveChangesAsync();
        var selection = new ApplicationConnectorAccountRecipient { PersonId = seed.PersonId,
            BusinessApplicationConnectorId = target.Id, AccountTechnicalConnectionId = otherRelation.Id };
        db.Add(selection); await db.SaveChangesAsync();
        await new TechnicalAccessAssignmentStateService(db).RecordVerifiedPermissionStateAsync(relation.AccountId, selection.Id,
            permission.Id, true, [], "Observado sólo en el otro Conector");
        await db.SaveChangesAsync();
        await AddNeedAsync(db, seed with { AccessId = permission.Id }, DateTimeOffset.UtcNow.AddDays(3));
        Assert.True(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
        db.ChangeTracker.Clear();
        Assert.False(await db.ApplicationConnectorAccountRecipients.Where(x => x.Id == selection.Id).Select(x => x.IsDeleted).SingleAsync());
    }

    [Fact]
    public async Task RemovingOneOfTwoExpectedOriginsDoesNotCloseRecipient()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, false);
        await AddNeedAsync(db, seed, DateTimeOffset.UtcNow.AddDays(-2));
        await AddNeedAsync(db, seed, DateTimeOffset.UtcNow.AddDays(-1));
        var sources = await db.PersonAdditionalLaborRoleAssignments.OrderBy(x => x.Id).ToArrayAsync();
        sources[0].IsDeleted = true; await db.SaveChangesAsync();
        Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
        sources[1].IsDeleted = true; await db.SaveChangesAsync();
        await Service(db).ReconcilePolicyAccountsByInternalIdAsync(seed.PersonId, "Terminó el último origen esperado");
        db.ChangeTracker.Clear();
        Assert.True(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId)
            .Select(x => x.IsDeleted).SingleAsync());
        Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [Fact]
    public async Task IdentityPreparationDoesNotCloseEmptyRecipient()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, false);
        (await db.AccessRemediationTasks.SingleAsync()).RemediationType = "GovernedAccountResolveOrLink";
        await db.SaveChangesAsync();
        await Service(db).CompleteRetirementByInternalIdAsync(seed.TaskId);
        db.ChangeTracker.Clear();
        Assert.False(await db.ApplicationConnectorAccountRecipients.Where(x => x.Id == seed.RecipientId)
            .Select(x => x.IsDeleted).SingleAsync());
    }

    [Fact]
    public async Task AuditFailureRollsBackRecipientClosure()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, false);
        var audit = db.Model.FindEntityType(typeof(AuditLog))!;
        static string Quote(string name) => "[" + name.Replace("]", "]]") + "]";
        var schema = Quote(audit.GetSchema()!);
        var triggerSql = "CREATE TRIGGER " + schema + ".[FailNeedClosureAudit] ON " + schema + "." + Quote(audit.GetTableName()!)
            + " AFTER INSERT AS BEGIN THROW 51001, N'Fallo de auditoría simulado en base aislada.', 1; END;";
        await db.Database.ExecuteSqlRawAsync(triggerSql);
        await Assert.ThrowsAnyAsync<Exception>(() => Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            .Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
        Assert.Empty(await verify.AuditLogs.ToArrayAsync());
    }

    private static ApplicationConnectorAccountRecipientAccessService Service(SataxisDbContext db) => new(db,
        new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
        new ExecutionQueueService(db), modelTasks: new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()));

    private static async Task AddNeedAsync(SataxisDbContext db, Seed seed, DateTimeOffset starts)
    {
        var labor = new LaborRole { Code = "LR-" + Guid.NewGuid().ToString("N"), Name = "Necesidad de prueba" };
        db.Add(labor);
        await db.SaveChangesAsync();
        if (seed.Role) db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = seed.AccessId });
        else db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id, TechnicalPermissionId = seed.AccessId });
        db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = seed.PersonId, LaborRoleId = labor.Id, ValidFrom = starts });
        await db.SaveChangesAsync();
    }

    private static async Task<Seed> SeedAsync(SataxisDbContext db, bool role, bool nativeSql = false)
    {
        var suffix = Guid.NewGuid().ToString("N");
        var person = new Person { FirstName = "Persona", LastName = "Cierre de necesidad", EmployeeNumber = "CIERRE-" + suffix };
        var platform = new TechnicalPlatform { Code = "PL-" + suffix, Name = "Plataforma" };
        var application = new BusinessApplication { Code = "APP-" + suffix, Name = "Aplicación" };
        db.AddRange(person, platform, application);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "TC-" + suffix, Name = "Conexión", TechnicalPlatformId = platform.Id };
        if (nativeSql)
        {
            connection.Type = TechnicalConnectionTypes.SqlServer;
            connection.ConfigurationJson = JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString(), accountSource = "Native" });
        }
        var account = new Account { Username = nativeSql ? "cuenta_cierre" : "cuenta", PersonId = person.Id, TechnicalPlatformId = platform.Id };
        db.AddRange(connection, account);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "C-" + suffix, Name = "Conector exacto", TechnicalConnectionId = connection.Id };
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Rol SQL", Kind = "SqlDatabaseRole" };
        if (nativeSql)
        {
            connector.ReadOnlyMode = false; connector.SupportsRemediation = true;
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { mechanism }, accountSource = "Native" }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        var resource = new TechnicalAccessResource { Code = "R-" + suffix, BusinessApplicationId = application.Id,
            TechnicalConnectionId = connection.Id, ExternalReference = nativeSql ? "rol_cierre" : "destino",
            ExternalReferenceType = nativeSql ? "SqlDatabaseRole" : "" };
        db.AddRange(connector, resource);
        await db.SaveChangesAsync();
        var target = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
        var relation = new AccountTechnicalConnection { AccountId = account.Id, TechnicalConnectionId = connection.Id,
            ConnectorId = connector.Id, ExternalAccountId = "identidad-estable", ExternalAccountIdType = "Prueba",
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
        if (nativeSql)
        {
            await using var sql = new SqlConnection(db.Database.GetConnectionString()); await sql.OpenAsync();
            await using var command = new SqlCommand($"SELECT {SqlNativeAccessReader.PrincipalIdentitySql} FROM sys.database_principals WHERE name=N'cuenta_cierre'", sql);
            relation.ExternalAccountId = (string)(await command.ExecuteScalarAsync())!;
            relation.ExternalAccountIdType = "SqlDatabasePrincipal"; relation.ObservedAccountName = account.Username;
            relation.ExternalScope = ConnectorAccountIdentification.From(connector, application.Id).ExternalAccountScope;
        }
        db.AddRange(target, relation);
        long accessId;
        if (role)
        {
            var access = new TechnicalRole { Code = "ROL-" + suffix, Name = "Rol físico", BusinessApplicationId = application.Id,
                ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
            if (nativeSql) { access.Action = "SqlDatabaseRole"; access.AccessMechanismId = mechanism.Id; }
            db.Add(access); await db.SaveChangesAsync(); accessId = access.Id;
        }
        else
        {
            var access = new TechnicalPermission { Code = "P-" + suffix, Name = "Permiso", BusinessApplicationId = application.Id,
                ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
            if (nativeSql) { access.Action = "SqlDatabaseRole"; access.AccessMechanismId = mechanism.Id; }
            db.Add(access); await db.SaveChangesAsync(); accessId = access.Id;
        }
        var recipient = new ApplicationConnectorAccountRecipient { PersonId = person.Id,
            BusinessApplicationConnectorId = target.Id, AccountTechnicalConnectionId = relation.Id };
        db.Add(recipient); await db.SaveChangesAsync();
        var at = DateTimeOffset.UtcNow;
        var task = new AccessRemediationTask { TaskNumber = "T-" + suffix, PersonId = person.Id, AccountId = account.Id,
            RemediationType = role ? "GovernedRoleRevoke" : "GovernedPermissionRevoke",
            AccountTechnicalConnectionId = relation.Id, ApplicationConnectorAccountRecipientId = recipient.Id,
            BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalPlatformId = platform.Id,
            TechnicalRoleId = role ? accessId : null, TechnicalPermissionId = role ? null : accessId,
            Status = AccessRemediationStatuses.Verified, VerifiedAt = at, IsDryRunOnly = false, RecommendedAction = "Revoke" };
        db.Add(task); await db.SaveChangesAsync();
        var state = new TechnicalAccessAssignmentStateService(db);
        if (role) await state.RecordVerifiedRoleStateAsync(account.Id, recipient.Id, accessId, false, [], "Evidencia controlada del fixture SQL");
        else await state.RecordVerifiedPermissionStateAsync(account.Id, recipient.Id, accessId, false, [], "Evidencia controlada del fixture SQL");
        task.VerifiedAt = DateTimeOffset.UtcNow;
        db.Add(new PlatformAccessChangeEvidence
        {
            AccessRemediationTaskId = task.Id, ConnectorId = connector.Id, PersonId = person.Id, AccountId = account.Id,
            TechnicalRoleId = role ? accessId : null, TechnicalPermissionId = role ? null : accessId,
            Operation = TechnicalPermissionOperationTypes.Query, StartedAt = at, FinishedAt = at,
            Status = AccessRemediationStatuses.Verified, VerificationJson = JsonSerializer.Serialize(new { Verified = true }),
            ResultJson = JsonSerializer.Serialize(new { Executed = true, StructuredOutputJson = "{\"accessPresent\":false}" }),
            RequestJson = JsonSerializer.Serialize(new { account = new { externalAccountId = relation.ExternalAccountId,
                externalAccountIdType = relation.ExternalAccountIdType, externalAccountScope = relation.ExternalScope },
                technicalAccessResource = new { id = resource.Id, externalReference = resource.ExternalReference,
                    externalReferenceType = resource.ExternalReferenceType, externalScope = resource.ExternalScope,
                    resourcePath = resource.ResourcePath, resolvedExternalReference = resource.ResolvedExternalReference,
                    resolvedExternalReferenceType = resource.ResolvedExternalReferenceType, resolvedResourcePath = resource.ResolvedResourcePath } })
        });
        await db.SaveChangesAsync();
        return new(person.Id, recipient.Id, relation.Id, task.Id, accessId, role);
    }

    private sealed record Seed(long PersonId, long RecipientId, long RelationId, long TaskId, long AccessId, bool Role);
}
