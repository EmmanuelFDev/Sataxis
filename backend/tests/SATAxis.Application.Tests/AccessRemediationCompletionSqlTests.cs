using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public async Task GovernedSqlRevokeExecutesOnceAcrossCompletionConflicts(bool role, int conflicts)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        var writes = 0;
        var interceptor = new CompletionConflictInterceptor(conflicts, async ct =>
        {
            await using var writer = fixture.CreateContext();
            var task = await writer.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId, ct);
            task.Comment = $"Escritura concurrente posterior a la plataforma: {++writes}.";
            await writer.SaveChangesAsync(ct);
        });
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(interceptor).Options);
        var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!);
        if (conflicts == 1)
        {
            var result = await service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
            Assert.NotNull(result);
            Assert.True(result.Status == AccessRemediationStatuses.Verified, result.ResultJson + " | " + result.ErrorMessage);
        }
        else
        {
            var failure = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
                service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed)));
            Assert.Equal("ACCESS_REMEDIATION_CONCURRENCY_AFTER_PLATFORM", failure.ErrorCode);
            Assert.False(failure.Retryable);
            using var diagnostic = JsonDocument.Parse(failure.ResultJson);
            Assert.Equal(AccessRemediationStatuses.Running, diagnostic.RootElement.GetProperty("reloadedStatus").GetString());
            Assert.Equal(AccessRemediationStatuses.Verified, diagnostic.RootElement.GetProperty("attemptedStatus").GetString());
        }
        Assert.Equal(conflicts, interceptor.Conflicts);
        await using var check = fixture.CreateContext();
        var evidence = await check.Set<PlatformAccessChangeEvidence>().Where(x => x.AccessRemediationTaskId == seed.TaskId && x.Operation == "Revoke").ToArrayAsync();
        Assert.Single(evidence);
        using var verification = JsonDocument.Parse(evidence[0].VerificationJson);
        Assert.True(verification.RootElement.GetProperty("Verified").GetBoolean());
        Assert.Equal(conflicts == 1 ? TechnicalAccessAssignmentStates.Absent : TechnicalAccessAssignmentStates.Present, await ObservedAsync(check, seed));
        Assert.Equal(conflicts == 1 ? 1 : 0, await check.AutomatedRemediationRuns.CountAsync(x => x.AccessRemediationTaskId == seed.TaskId));
        var saved = await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(conflicts == 1 ? AccessRemediationStatuses.Verified : AccessRemediationStatuses.Failed, saved.Status);
        Assert.Equal($"Escritura concurrente posterior a la plataforma: {conflicts}.", saved.Comment);
        await using var external = new SqlConnection(check.Database.GetConnectionString());
        await external.OpenAsync();
        await using var membership = new SqlCommand("SELECT COUNT(*) FROM sys.database_role_members WHERE role_principal_id=DATABASE_PRINCIPAL_ID(N'rol_retorno') AND member_principal_id=DATABASE_PRINCIPAL_ID(N'cuenta_retorno')", external);
        Assert.Equal(0, (int)(await membership.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task VerifiedCompletionRetriesOnlyInternalPersistenceAndPreservesUnrelatedAccess()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        foreach (var role in new[] { false, true })
        {
            var seed = await SeedAsync(fixture, role);
            await using var db = fixture.CreateContext();
            var original = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            var service = Service(db);
            var writes = 0;
            var verifiedAt = DateTimeOffset.UtcNow;
            var completion = new AccessImpactService.AccessRemediationCompletion(
                AccessImpactService.CompletionAuthority(original), seed.AccountId, async (current, ct) =>
                {
                    writes++;
                    await ApplyVerifiedAsync(db, current, seed, verifiedAt, ct);
                    if (writes == 1)
                    {
                        // Otro contexto gana el UPDATE real después de leer la tarea y
                        // antes de guardar el resultado. El primer SaveChanges debe fallar.
                        await using var writer = fixture.CreateContext();
                        var concurrent = await writer.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId, ct);
                        concurrent.Comment = "Nota concurrente que debe conservarse.";
                        await writer.SaveChangesAsync(ct);
                    }
                    await PartialUpdateSqlFixture.Audit(db).WriteAsync("TechnicalAccessVerified",
                        nameof(AccessRemediationTask), current.PublicId, cancellationToken: ct);
                });

            var result = await service.PersistAccessRemediationCompletionAsync(seed.TaskId, completion,
                Request(seed), Owner(seed), CreateRun);

            var repeated = await service.PersistAccessRemediationCompletionAsync(seed.TaskId, completion,
                Request(seed), Owner(seed), CreateRun);
            Assert.Equal(result.Run.Id, repeated.Run.Id);

            Assert.Equal(2, writes);
            await using var check = fixture.CreateContext();
            var persisted = await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            Assert.Equal(AccessRemediationStatuses.Verified, persisted.Status);
            Assert.Equal("Nota concurrente que debe conservarse.", persisted.Comment);
            Assert.Equal(verifiedAt, persisted.VerifiedAt);
            Assert.Single(await check.AutomatedRemediationRuns.Where(x => x.AccessRemediationTaskId == seed.TaskId).ToArrayAsync());
            Assert.Single(await check.AuditLogs.Where(x => x.TargetEntityPublicId == original.PublicId && x.Action == "TechnicalAccessVerified").ToArrayAsync());
            Assert.Equal(AccessRemediationStatuses.Verified, result.Run.Status);
            Assert.Equal(TechnicalAccessAssignmentStates.Absent, await ObservedAsync(check, seed));
            var unrelated = await check.AccountTechnicalPermissionAssignments.SingleAsync(x => x.Id == seed.UnrelatedAssignmentId);
            Assert.Equal(TechnicalAccessAssignmentStates.Present, unrelated.ObservedState);
            Assert.Equal(seed.UnrelatedVersion, unrelated.RowVersion);
        }
    }

    [Fact]
    public async Task CompletionPreservesConcurrentDecisionsAndRejectsLostOwnership()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        foreach (var change in new[] { "Estado", "Operacion", "Gobierno", "Motivo", "Propietario", "Intento" })
        {
            var seed = await SeedAsync(fixture, false);
            await using var db = fixture.CreateContext();
            var original = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            var authority = AccessImpactService.CompletionAuthority(original);
            await using (var writer = fixture.CreateContext())
            {
                var current = await writer.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
                if (change == "Estado") current.Status = AccessRemediationStatuses.Cancelled;
                if (change == "Operacion") current.RecommendedAction = "Grant";
                if (change == "Gobierno") current.RequiredApprovalCount = 2;
                if (change == "Motivo") current.Justification = "Otro cambio autorizado.";
                var queue = await writer.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
                if (change == "Propietario") queue.LockedByWorkerName = "otro-worker";
                if (change == "Intento") queue.Attempts++;
                await writer.SaveChangesAsync();
            }
            var writes = 0;
            var completion = new AccessImpactService.AccessRemediationCompletion(authority, seed.AccountId,
                (current, ct) => { writes++; return ApplyVerifiedAsync(db, current, seed, DateTimeOffset.UtcNow, ct); });
            var failure = await Record.ExceptionAsync(() => Service(db).PersistAccessRemediationCompletionAsync(
                seed.TaskId, completion, Request(seed), Owner(seed), CreateRun));

            Assert.NotNull(failure);
            if (change is "Operacion" or "Gobierno" or "Motivo")
            {
                var diagnostic = Assert.IsType<SataxisExecutionException>(failure);
                var field = change == "Operacion" ? "RecommendedAction" : change == "Gobierno" ? "RequiredApprovalCount" : "Justification";
                Assert.Contains(field, diagnostic.ResultJson);
                Assert.DoesNotContain("Otro cambio autorizado.", diagnostic.ResultJson);
                Assert.Contains("cierre interno", diagnostic.Message);
            }
            Assert.Equal(0, writes);
            await using var check = fixture.CreateContext();
            var task = await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            Assert.Equal(change == "Estado" ? AccessRemediationStatuses.Cancelled : AccessRemediationStatuses.Running, task.Status);
            Assert.Empty(await check.AutomatedRemediationRuns.Where(x => x.AccessRemediationTaskId == seed.TaskId).ToArrayAsync());
            Assert.Equal(TechnicalAccessAssignmentStates.Present, await ObservedAsync(check, seed));
        }
    }

    [Fact]
    public async Task CompletionRollsBackTaskProjectionAndAuditTogether()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        await using var db = fixture.CreateContext();
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var completion = new AccessImpactService.AccessRemediationCompletion(
            AccessImpactService.CompletionAuthority(task), seed.AccountId, async (current, ct) =>
            {
                await ApplyVerifiedAsync(db, current, seed, DateTimeOffset.UtcNow, ct);
                await PartialUpdateSqlFixture.Audit(db).WriteAsync("TechnicalAccessVerified",
                    nameof(AccessRemediationTask), current.PublicId, cancellationToken: ct);
            });
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db).PersistAccessRemediationCompletionAsync(
            seed.TaskId, completion, Request(seed), Owner(seed), _ => throw new InvalidOperationException("Fallo al guardar la ejecución.")));

        await using var check = fixture.CreateContext();
        Assert.Equal(AccessRemediationStatuses.Running, (await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).Status);
        Assert.Equal(TechnicalAccessAssignmentStates.Present, await ObservedAsync(check, seed));
        Assert.Empty(await check.AuditLogs.Where(x => x.TargetEntityPublicId == task.PublicId).ToArrayAsync());
        Assert.Empty(await check.AutomatedRemediationRuns.Where(x => x.AccessRemediationTaskId == seed.TaskId).ToArrayAsync());
    }

    [Fact]
    public async Task OlderCompletionPreservesNewerRoleAndPermissionObservations()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        foreach (var role in new[] { false, true })
        {
            var seed = await SeedAsync(fixture, role);
            var verifiedAt = DateTimeOffset.UtcNow.AddMinutes(-2);
            await using var db = fixture.CreateContext();
            var original = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            var completion = new AccessImpactService.AccessRemediationCompletion(
                AccessImpactService.CompletionAuthority(original), seed.AccountId,
                (current, ct) => ApplyVerifiedAsync(db, current, seed, verifiedAt, ct));
            await Service(db).PersistAccessRemediationCompletionAsync(seed.TaskId, completion, Request(seed), Owner(seed), CreateRun);

            await using var check = fixture.CreateContext();
            Assert.Equal(TechnicalAccessAssignmentStates.Present, await ObservedAsync(check, seed));
            Assert.Equal(verifiedAt, (await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).VerifiedAt);
        }
    }

    [Fact]
    public async Task AuditPropagatesOriginalBusinessConflictAndDiagnosticReadsPersistedStatus()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        await using var db = fixture.CreateContext();
        var stale = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        await using (var writer = fixture.CreateContext())
        {
            var task = await writer.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            task.Comment = "Cambió la versión persistida.";
            await writer.SaveChangesAsync();
        }
        stale.Status = AccessRemediationStatuses.Verified;
        var conflict = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            PartialUpdateSqlFixture.Audit(db).WriteAsync("TechnicalAccessVerified", nameof(AccessRemediationTask), stale.PublicId));
        Assert.IsType<AccessRemediationTask>(Assert.Single(conflict.Entries).Entity);
        Assert.True(PersistenceConcurrencyDiagnostic.TryRead(conflict, out var diagnostic));
        Assert.Equal(nameof(AccessRemediationTask), Assert.Single(diagnostic.Entries).EntityType);
        var classified = await Service(db).CreateAccessRemediationConcurrencyExceptionAsync(stale, true, conflict);
        using var json = JsonDocument.Parse(classified.ResultJson);
        Assert.Equal(AccessRemediationStatuses.Running, json.RootElement.GetProperty("reloadedStatus").GetString());
        Assert.Equal(AccessRemediationStatuses.Verified, json.RootElement.GetProperty("attemptedStatus").GetString());
        Assert.False(classified.Retryable);
        await using var check = fixture.CreateContext();
        Assert.Empty(await check.AuditLogs.Where(x => x.TargetEntityPublicId == stale.PublicId).ToArrayAsync());
    }

    private static async Task ConfigureExecutableSqlTaskAsync(PartialUpdateSqlFixture fixture, Seed seed)
    {
        await using (var setup = fixture.CreateContext())
        {
            await setup.Database.ExecuteSqlRawAsync("IF USER_ID(N'cuenta_retorno') IS NULL BEGIN CREATE USER [cuenta_retorno] WITHOUT LOGIN; CREATE ROLE [rol_retorno]; ALTER ROLE [rol_retorno] ADD MEMBER [cuenta_retorno]; END");
            await using var sql = new SqlConnection(setup.Database.GetConnectionString());
            await sql.OpenAsync();
            await using var command = new SqlCommand($"SELECT {SqlNativeAccessReader.PrincipalIdentitySql} FROM sys.database_principals WHERE name=N'cuenta_retorno'", sql);
            var identity = (string)(await command.ExecuteScalarAsync())!;
            var task = await setup.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            var permission = await setup.TechnicalPermissions.SingleAsync(x => x.BusinessApplicationId == task.BusinessApplicationId && x.Code.StartsWith("P-"));
            var technicalRole = await setup.TechnicalRoles.SingleAsync(x => x.BusinessApplicationId == task.BusinessApplicationId);
            var connector = await setup.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == task.ConnectorId);
            connector.ReadOnlyMode = false;
            connector.SupportsRemediation = true;
            connector.TechnicalConnection.Type = TechnicalConnectionTypes.SqlServer;
            connector.TechnicalConnection.ConfigurationJson = JsonSerializer.Serialize(new { connectionString = setup.Database.GetConnectionString(), accountSource = "Native" });
            var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Rol SQL", Kind = "SqlDatabaseRole" };
            connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { mechanism }, accountSource = "Native" }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            permission.Action = "SqlDatabaseRole";
            permission.AccessMechanismId = mechanism.Id;
            technicalRole.MaterializationMode = "PlatformEntitlement";
            technicalRole.DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly;
            technicalRole.Action = "SqlDatabaseRole";
            technicalRole.AccessMechanismId = mechanism.Id;
            var resource = await setup.TechnicalAccessResources.SingleAsync(x => x.Id == permission.TechnicalAccessResourceId);
            resource.ExternalReference = "rol_retorno";
            resource.ExternalReferenceType = "SqlDatabaseRole";
            var person = new Person { EmployeeNumber = $"RET-{seed.TaskId}", FirstName = "Persona", LastName = "Retorno de prueba" };
            setup.Add(person);
            await setup.SaveChangesAsync();
            var account = await setup.Accounts.SingleAsync(x => x.Id == seed.AccountId);
            account.PersonId = person.Id;
            account.Username = "cuenta_retorno";
            var link = new BusinessApplicationConnector { BusinessApplicationId = permission.BusinessApplicationId, ConnectorId = connector.Id };
            var relation = new AccountTechnicalConnection
            {
                AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId,
                ExternalAccountId = identity, ExternalAccountIdType = "SqlDatabasePrincipal", ObservedAccountName = account.Username,
                ExternalScope = ConnectorAccountIdentification.From(connector, permission.BusinessApplicationId).ExternalAccountScope,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified
            };
            setup.AddRange(link, relation);
            await setup.SaveChangesAsync();
            var recipient = new ApplicationConnectorAccountRecipient
            {
                PersonId = person.Id, BusinessApplicationConnectorId = link.Id, AccountTechnicalConnectionId = relation.Id
            };
            setup.Add(recipient);
            setup.Add(new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = "Revoke", ExecutionMode = "Automatic" });
            setup.Add(new TechnicalRoleOperation { TechnicalRoleId = technicalRole.Id, OperationType = "Revoke", ConfigurationSource = TechnicalRoleOperationConfigurationSources.Override, ExecutionMode = "Automatic" });
            await setup.SaveChangesAsync();
            task.PersonId = person.Id;
            task.TechnicalPlatformId = account.TechnicalPlatformId;
            task.AccountTechnicalConnectionId = relation.Id;
            task.ApplicationConnectorAccountRecipientId = recipient.Id;
            task.Status = AccessRemediationStatuses.PendingExecution;
            await setup.SaveChangesAsync();
        }
    }

    private static AccessImpactService Service(SataxisDbContext db) => new(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
    private static AutomatedRemediationRequest Request(Seed seed) => new(IsDryRun: false,
        InternalExecutionQueueItemId: seed.QueueId, ExecutionQueueWorkerName: "worker-prueba");
    private static ExecutionQueueEvidenceContext Owner(Seed seed) => new(seed.QueueId, seed.QueuePublicId, 1, "prueba");
    private static AutomatedRemediationRun CreateRun(AccessRemediationTask task) => new()
    {
        AccessRemediationTaskId = task.Id, ConnectorId = task.ConnectorId, Operation = "Revoke",
        IsDryRun = false, Status = task.Status, ExecutedAt = task.ExecutedAt ?? DateTimeOffset.UtcNow, ResultJson = "{\"Verified\":true}"
    };

    private static async Task ApplyVerifiedAsync(SataxisDbContext db, AccessRemediationTask task, Seed seed,
        DateTimeOffset verifiedAt, CancellationToken ct)
    {
        var state = new TechnicalAccessAssignmentStateService(db);
        if (seed.Role)
            await state.RecordVerifiedRoleStateAsync(seed.AccountId, null, seed.AccessId, false, null, "evidencia-externa", ct, verifiedAt);
        else
            await state.RecordVerifiedPermissionStateAsync(seed.AccountId, null, seed.AccessId, false, null, "evidencia-externa", ct, verifiedAt);
        task.Status = AccessRemediationStatuses.Verified;
        task.ExecutedAt = verifiedAt;
        task.VerifiedAt = verifiedAt;
        task.EvidenceReference = "evidencia-externa";
    }

    private static async Task<string> ObservedAsync(SataxisDbContext db, Seed seed) => seed.Role
        ? await db.AccountTechnicalRoleAssignments.Where(x => x.AccountId == seed.AccountId && x.TechnicalRoleId == seed.AccessId).Select(x => x.ObservedState).SingleAsync()
        : await db.AccountTechnicalPermissionAssignments.Where(x => x.AccountId == seed.AccountId && x.TechnicalPermissionId == seed.AccessId).Select(x => x.ObservedState).SingleAsync();

    private static async Task<Seed> SeedAsync(PartialUpdateSqlFixture fixture, bool role, bool reserveQueue = true)
    {
        await using var db = fixture.CreateContext();
        var suffix = Guid.NewGuid().ToString("N");
        var platform = new TechnicalPlatform { Code = "PL-" + suffix, Name = "Plataforma de prueba" };
        var application = new BusinessApplication { Code = "APP-" + suffix, Name = "Aplicación de prueba" };
        db.AddRange(platform, application);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "TC-" + suffix, Name = "Conexión de prueba", TechnicalPlatformId = platform.Id };
        var account = new Account { TechnicalPlatformId = platform.Id, Username = "cuenta-" + suffix };
        db.AddRange(connection, account);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "C-" + suffix, Name = "Conector de prueba", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "R-" + suffix, BusinessApplicationId = application.Id, TechnicalConnectionId = connection.Id };
        db.AddRange(connector, resource);
        await db.SaveChangesAsync();
        var technicalRole = new TechnicalRole { MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Code = "ROL-" + suffix, Name = "Rol de prueba", BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
        var permission = new TechnicalPermission { Code = "P-" + suffix, Name = "Permiso de prueba", BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
        var unrelated = new TechnicalPermission { Code = "AJENO-" + suffix, Name = "Permiso ajeno", BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
        db.AddRange(technicalRole, permission, unrelated);
        await db.SaveChangesAsync();
        var state = new TechnicalAccessAssignmentStateService(db);
        await state.RecordVerifiedRoleStateAsync(account.Id, null, technicalRole.Id, true, null, "observacion-previa");
        await state.RecordVerifiedPermissionStateAsync(account.Id, null, permission.Id, true, null, "observacion-previa");
        var unrelatedAssignment = await state.RecordVerifiedPermissionStateAsync(account.Id, null, unrelated.Id, true, null, "ajeno");
        var task = new AccessRemediationTask
        {
            TaskNumber = "T-" + suffix, RemediationType = role ? "GovernedRoleRevoke" : "GovernedPermissionRevoke",
            RecommendedAction = "Revoke", Status = AccessRemediationStatuses.Running, IsAutomatic = true, IsDryRunOnly = false,
            AccountId = account.Id, ConnectorId = connector.Id, BusinessApplicationId = application.Id,
            TechnicalRoleId = role ? technicalRole.Id : null, TechnicalPermissionId = role ? null : permission.Id,
            Justification = "Retorno de posición."
        };
        db.Add(task);
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = ExecutionQueueStatuses.Running,
            LockedByWorkerName = "worker-prueba", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10), Attempts = 1, CorrelationId = "prueba"
        };
        if (reserveQueue)
        {
            db.Add(queue);
            await db.SaveChangesAsync();
        }
        return new(task.Id, account.Id, role ? technicalRole.Id : permission.Id, role,
            queue.Id, queue.PublicId, unrelatedAssignment.Id, unrelatedAssignment.RowVersion.ToArray());
    }

    private sealed record Seed(long TaskId, long AccountId, long AccessId, bool Role,
        long QueueId, Guid QueuePublicId, long UnrelatedAssignmentId, byte[] UnrelatedVersion);

    private sealed class CompletionConflictInterceptor(int maxConflicts, Func<CancellationToken, Task> write) : SaveChangesInterceptor
    {
        public int Conflicts { get; private set; }
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Conflicts < maxConflicts && eventData.Context!.ChangeTracker.Entries<AccessRemediationTask>()
                .Any(x => x.State == EntityState.Modified && x.Entity.Status == AccessRemediationStatuses.Verified))
            {
                Conflicts++;
                await write(cancellationToken);
            }
            return result;
        }
    }
}
