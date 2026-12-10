using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed class AccountRecipientPhysicalEvents194SqlTests(ITestOutputHelper output)
{
    private const string WorkerName = "worker-cuenta-fisica194";

    public static IEnumerable<object[]> PhysicalVariants194()
    {
        foreach (var activating in new[] { false, true })
            foreach (var governed in new[] { false, true })
                foreach (var role in new[] { false, true })
                    foreach (var targetCount in new[] { 1, 2 })
                        foreach (var outcome in new[] { "Success", "AlreadyCorrect", "WriteFailure", "VerifyFailure" })
                            yield return [activating, governed, role, targetCount, outcome];
    }

    [LiveSqlServerTheory, MemberData(nameof(PhysicalVariants194)), Trait("Category", "LiveConnector")]
    public async Task AccountRecipientPhysicalEvents194KeepOneFinalAcrossRealSqlOutcomes(
        bool activating, bool governed, bool role, int targetCount, string outcome)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var data = await SeedPhysicalAsync(fixture, activating, governed, role, targetCount, outcome);
        var actor = new Actor(data.Requester);
        await using (var db = new SataxisDbContext(fixture.Options, actor))
        {
            var queue = new ExecutionQueueService(db, actor); var actions = new AccessChangeTaskApplicationService(db, actor);
            var accounts = Accounts(db, queue, actions);
            var account = await db.Accounts.SingleAsync(x => x.Id == data.Account.Id);
            var response = await accounts.SaveModelAsync(data.Person.PublicId, account.PublicId, new()
            {
                RowVersion = account.RowVersion.ToArray(), Username = account.Username, Domain = account.Domain,
                IsPrivileged = account.IsPrivileged, Notes = account.Notes, Status = activating ? "Active" : "Inactive",
                MainAccountChange = null, AddedConnectorIds = [], RemovedRecipients = [], OperationReason = "Motivo privado físico 194"
            });
            Assert.True(response.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(response.Value));
        }
        Guid rootId;
        await using (var db = fixture.CreateContext())
        {
            rootId = await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(Account) && x.EntityId == data.Account.Id).Select(x => x.PublicId).SingleAsync();
            Assert.False(await db.NotificationOccurrences.AnyAsync(x => x.SourceId == rootId && x.Kind == "ProcessResult"));
            // Observación posterior a la captura: no puede ampliar el retiro/otorgamiento autorizado.
            var late = new TechnicalPermission { Code = "TARDIO194", Name = "Observado después de solicitar", BusinessApplicationId = data.Application.Id,
                ConnectorId = data.Connector.Id, TechnicalAccessResourceId = data.LateResource.Id,
                Action = "SqlEntitlementTable", AccessMechanismId = data.MechanismId };
            db.Add(late); await db.SaveChangesAsync();
            await new TechnicalAccessAssignmentStateService(db).RecordVerifiedPermissionStateAsync(data.Account.Id, data.Recipient.Id, late.Id, true, [], "Observación posterior aislada");
            await db.Database.ExecuteSqlRawAsync("INSERT dbo.EventAccess194(AccountName,AccessCode) VALUES(N'cuenta_evento194',N'tardio194');");
        }

        long? readCopy = null; var dispatched = new List<object>();
        for (var step = 0; step < 24; step++)
        {
            await using var db = new SataxisDbContext(fixture.Options, actor);
            if (await db.NotificationOccurrences.AnyAsync(x => x.SourceId == rootId && x.Kind == "ProcessResult")) break;
            var queue = new ExecutionQueueService(db, actor); var actions = new AccessChangeTaskApplicationService(db, actor);
            var root = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.PublicId == rootId);
            if ((await actions.GetByIdAsync(rootId))?.WorkerDispatch?.Status == WorkerDispatchStatuses.WaitingManual)
                Assert.Equal(UseCaseHttpStatus.Ok, (await actions.ApplyNowAsync(new([rootId]))).Status);
            var primaryTasks = await db.AccessRemediationTasks.Where(x => role ? x.TechnicalRoleId == data.Targets[0].Id : x.TechnicalPermissionId == data.Targets[0].Id)
                .Select(x => x.Id).ToArrayAsync();
            foreach (var pending in await db.ExecutionQueueItems.Where(x => x.Attempts == 0 && x.EntityType == nameof(AccessRemediationTask)).ToArrayAsync())
            {
                pending.MaxAttempts = 1;
                if (pending.EntityId.HasValue && primaryTasks.Contains(pending.EntityId.Value)) pending.Priority = "High";
            }
            await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            var item = await queue.ClaimNextAsync(WorkerName, TimeSpan.FromMinutes(5));
            if (item is null)
            {
                var pending = await db.ExecutionQueueItems.Select(x => new { x.JobType, x.Status, x.WaitingReasonCode, x.AvailableAt }).ToArrayAsync();
                var tasks = await db.AccessRemediationTasks.Select(x => new { x.RemediationType, x.Status, x.Comment }).ToArrayAsync();
                Assert.Fail("La cola física no pudo avanzar: " + JsonSerializer.Serialize(new { pending, tasks }));
            }
            Assert.NotNull(item);
            var accounts = Accounts(db, queue, actions);
            var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!, accounts, modelTasks: actions);
            var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!,
                executionQueue: queue, accountModels: accounts, observation: impact, sodActivationGuard: new SoDActivationGuard(db));
            var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
            var result = await dispatcher.ProcessAsync(item, new Runtime(fixture, item.Id), default);
            dispatched.Add(new { item.PublicId, item.JobType, result.Success, result.ErrorCode, result.Retryable });
            if (item.EntityType == nameof(Account)) Assert.True(result.Success, result.ErrorMessage + " " + result.TechnicalDetails);
            await using (var completion = fixture.CreateContext())
                Assert.NotNull(await new ExecutionQueueService(completion).CompleteOwnedByInternalIdAsync(item.Id, WorkerName, result));
            await using var inspect = fixture.CreateContext();
            var start = await inspect.NotificationOccurrences.SingleOrDefaultAsync(x => x.SourceId == rootId && x.Kind == "ProcessStarted");
            if (start is not null && readCopy is null)
            {
                var copy = await inspect.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == start.Id);
                copy.IsRead = true; copy.ReadAt = DateTimeOffset.UtcNow; copy.IsArchived = true; await inspect.SaveChangesAsync(); readCopy = copy.Id;
            }
            if (await inspect.ExecutionQueueItems.AnyAsync(x => x.EntityType == nameof(AccessRemediationTask)
                && x.Status != ExecutionQueueStatuses.Completed && x.Status != ExecutionQueueStatuses.Failed && x.Status != ExecutionQueueStatuses.Cancelled))
                Assert.False(await inspect.NotificationOccurrences.AnyAsync(x => x.SourceId == rootId && x.Kind == "ProcessResult"));
        }
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.ToArrayAsync();
        Assert.Equal(2, facts.Length); Assert.All(facts, x => Assert.Equal(rootId, x.SourceId));
        Assert.Single(facts, x => x.Kind == "ProcessStarted");
        var final = Assert.Single(facts, x => x.Kind == "ProcessResult");
        Assert.Equal(outcome is "WriteFailure" or "VerifyFailure" ? "Error" : "Success", final.Severity);
        Assert.All(facts, x => Assert.DoesNotContain("Motivo privado", x.Summary));
        var copies = await verify.UserNotifications.ToArrayAsync(); Assert.Equal(2, copies.Length);
        Assert.All(copies, x => Assert.Equal(data.Requester.Id, x.RecipientSysUserId));
        Assert.NotNull(readCopy); var read = await verify.UserNotifications.SingleAsync(x => x.Id == readCopy);
        Assert.True(read.IsRead); Assert.True(read.IsArchived);
        Assert.Equal(activating ? "Active" : "Inactive", (await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id)).Status);
        Assert.Equal(data.OtherAccountVersion, (await verify.Accounts.SingleAsync(x => x.Id == data.OtherAccount.Id)).RowVersion);
        var tasksDone = await verify.AccessRemediationTasks.ToArrayAsync(); Assert.Equal(targetCount, tasksDone.Length);
        Assert.All(tasksDone, task => Assert.Equal(data.Account.Id, task.AccountId));
        var primary = Assert.Single(tasksDone, task => role ? task.TechnicalRoleId == data.Targets[0].Id : task.TechnicalPermissionId == data.Targets[0].Id);
        if (outcome is "Success" or "AlreadyCorrect") Assert.Equal(AccessRemediationStatuses.Verified, primary.Status);
        else Assert.NotEqual(AccessRemediationStatuses.Verified, primary.Status);
        foreach (var task in tasksDone.Where(x => x.Id != primary.Id)) Assert.Equal(AccessRemediationStatuses.Verified, task.Status);
        var rows = await ReadPhysicalAsync(verify);
        for (var index = 0; index < targetCount; index++)
        {
            var expected = index == 0 && outcome is "WriteFailure" or "VerifyFailure" ? !activating : activating;
            Assert.Equal(expected, rows.Any(x => x.AccountName == "cuenta_evento194" && x.AccessCode == data.Targets[index].Code));
            Assert.Contains(rows, x => x.AccountName == "otra_cuenta194" && x.AccessCode == data.Targets[index].Code);
        }
        Assert.Contains(rows, x => x.AccountName == "cuenta_evento194" && x.AccessCode == "tardio194");
        var jobs = await verify.ExecutionQueueItems.ToArrayAsync();
        Assert.All(jobs, x => { Assert.Contains(x.Status, new[] { ExecutionQueueStatuses.Completed, ExecutionQueueStatuses.Failed }); Assert.InRange(x.Attempts, 0, 1); });
        Assert.DoesNotContain(jobs, x => x.Status == ExecutionQueueStatuses.Retry);
        var writes = await verify.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.EventAccessWrites194 WHERE AccountName=N'cuenta_evento194' AND AccessCode<>N'tardio194'").SingleAsync();
        if (outcome == "AlreadyCorrect") Assert.Equal(0, writes);
        if (outcome == "Success") Assert.Equal(targetCount, writes);
        output.WriteLine(JsonSerializer.Serialize(new { activating, governed, role, targetCount, outcome, root = rootId,
            facts = facts.Select(x => new { x.Id, x.PublicId, x.SourceId, x.Kind, x.Title, x.Severity }),
            copies = copies.Select(x => new { x.NotificationOccurrenceId, x.RecipientSysUserId, x.IsRead, x.IsArchived }),
            jobs = jobs.Select(x => new { x.Id, x.PublicId, x.ParentExecutionQueueItemId, x.JobType, x.EntityId, x.Status, x.Attempts, x.MaxAttempts }),
            tasks = tasksDone.Select(x => new { x.PublicId, x.Status, x.TechnicalRoleId, x.TechnicalPermissionId, x.ErrorMessage }),
            rows, writes, dispatched,
            evidence = await verify.Set<PlatformAccessChangeEvidence>().Select(x => new { x.Id, x.Operation, x.VerificationJson }).ToArrayAsync() }));
    }

    private static ApplicationConnectorAccountRecipientAccessService Accounts(SataxisDbContext db, ExecutionQueueService queue, AccessChangeTaskApplicationService actions)
        => new(db, new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), queue, modelTasks: actions);

    private sealed record Target(long Id, string Code);
    private sealed record Scenario(SysUser Requester, Person Person, Account Account, Account OtherAccount, byte[] OtherAccountVersion,
        BusinessApplication Application, Connector Connector, ApplicationConnectorAccountRecipient Recipient,
        Guid MechanismId, TechnicalAccessResource LateResource, Target[] Targets);

    private static async Task<Scenario> SeedPhysicalAsync(PartialUpdateSqlFixture fixture, bool activating, bool governed, bool role, int count, string outcome)
    {
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE USER [cuenta_evento194] WITHOUT LOGIN;
            CREATE USER [otra_cuenta194] WITHOUT LOGIN;
            CREATE TABLE dbo.EventAccess194(AccountName nvarchar(128) NOT NULL,AccessCode nvarchar(128) NOT NULL,PRIMARY KEY(AccountName,AccessCode));
            CREATE TABLE dbo.EventAccessWrites194(Id bigint IDENTITY PRIMARY KEY,AccountName nvarchar(128),AccessCode nvarchar(128),Operation nvarchar(16));
            """);
        var person = new Person { EmployeeNumber = "FISICA194", FirstName = "Cuenta", LastName = "Alcanzada", Email = "alcanzada194@example.invalid" };
        var other = new Person { EmployeeNumber = "OTRA194", FirstName = "Cuenta", LastName = "Ajena", Email = "ajena194@example.invalid" };
        var requester = new SysUser { Username = "solicita194", Email = "solicita194@example.invalid", IsActive = true };
        var systemRole = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var platform = new TechnicalPlatform { Code = "SQL194", Name = "Plataforma SQL física temporal" };
        var app = new BusinessApplication { Code = "FISICA194", Name = "Aplicación SQL temporal" };
        var labor = new LaborRole { Code = "ASIGNADO194", Name = "Rol Laboral con acceso SQL" };
        db.AddRange(person, other, requester, systemRole, platform, app, labor,
            new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" },
            new SystemParameter { Key = WorkerDispatchParameterKeys.ForGroup(WorkerDispatchGroups.TechnicalAccessChange), Value = WorkerDispatchModes.AutomaticAfterApproval });
        await db.SaveChangesAsync();
        app.TechnicalOwnerPersonId = other.Id;
        var users = new[] { requester, new SysUser { Username = "titular194", PersonId = person.Id, Email = person.Email, IsActive = true },
            new SysUser { Username = "responsable194", PersonId = other.Id, Email = other.Email, IsActive = true } };
        db.AddRange(users.Skip(1)); await db.SaveChangesAsync();
        db.AddRange(users.Select(u => new SysUserRole { SysUserId = u.Id, SysRoleId = systemRole.Id }));
        var connection = new TechnicalConnection { Code = "SQL194", Name = "SQL temporal local", Type = TechnicalConnectionTypes.SqlServer,
            TechnicalPlatformId = platform.Id, ConfigurationJson = JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString(), accountSource = "Native" }) };
        db.Add(connection); await db.SaveChangesAsync();
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Membresías de prueba", Kind = "SqlEntitlementTable",
            Schema = "dbo", Table = "EventAccess194", AccountColumn = "AccountName", AccessColumn = "AccessCode" };
        var connector = new Connector { Code = "SQL194", Name = "Conector SQL temporal", TechnicalConnectionId = connection.Id,
            ReadOnlyMode = false, SupportsRemediation = true,
            OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { mechanism }, accountSource = "Native" }, new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "cuenta_evento194", Status = activating ? "Inactive" : "Active" };
        var otherAccount = new Account { PersonId = other.Id, TechnicalPlatformId = platform.Id, Username = "otra_cuenta194", Status = "Active" };
        db.AddRange(connector, account, otherAccount); await db.SaveChangesAsync();
        var relation = new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id };
        db.Add(relation); await db.SaveChangesAsync();
        var recipients = new List<ApplicationConnectorAccountRecipient>();
        foreach (var pair in new[] { (person, account), (other, otherAccount) })
        {
            await using var sql = new SqlConnection(db.Database.GetConnectionString()); await sql.OpenAsync();
            await using var identityQuery = new SqlCommand($"SELECT {SqlNativeAccessReader.PrincipalIdentitySql} FROM sys.database_principals WHERE name=@name", sql);
            identityQuery.Parameters.AddWithValue("@name", pair.Item2.Username);
            var externalId = Assert.IsType<string>(await identityQuery.ExecuteScalarAsync());
            var identity = new AccountTechnicalConnection { AccountId = pair.Item2.Id, ConnectorId = connector.Id, TechnicalConnectionId = connection.Id,
                ExternalAccountId = externalId, ExternalAccountIdType = "SqlDatabasePrincipal", ObservedAccountName = pair.Item2.Username,
                ExternalScope = ConnectorAccountIdentification.From(connector, app.Id).ExternalAccountScope,
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
            db.Add(identity); await db.SaveChangesAsync();
            var recipient = new ApplicationConnectorAccountRecipient { PersonId = pair.Item1.Id, BusinessApplicationConnectorId = relation.Id, AccountTechnicalConnectionId = identity.Id };
            db.Add(recipient); await db.SaveChangesAsync(); recipients.Add(recipient);
            db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = pair.Item1.Id, LaborRoleId = labor.Id, ValidFrom = DateTimeOffset.UtcNow.AddYears(-1) });
        }
        var targets = new List<Target>();
        for (var index = 0; index < count; index++)
        {
            var code = "acceso194_" + index;
            var resource = new TechnicalAccessResource { Code = code, BusinessApplicationId = app.Id, TechnicalConnectionId = connection.Id,
                ExternalReference = code, ExternalReferenceType = "SqlEntitlementTable" };
            db.Add(resource); await db.SaveChangesAsync();
            long id;
            if (role)
            {
                var target = new TechnicalRole { Code = code, Name = "Rol físico " + index, BusinessApplicationId = app.Id, ConnectorId = connector.Id,
                    TechnicalAccessResourceId = resource.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                    DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly, Action = "SqlEntitlementTable", AccessMechanismId = mechanism.Id };
                db.Add(target); await db.SaveChangesAsync(); id = target.Id;
                db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = id });
                foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
                    db.Add(new TechnicalRoleOperation { TechnicalRoleId = id, OperationType = operation,
                        ConfigurationSource = TechnicalRoleOperationConfigurationSources.Override, ExecutionMode = "Automatic", MaxRetries = 0, TimeoutSeconds = 5 });
                await new TechnicalAccessAssignmentStateService(db).RecordVerifiedRoleStateAsync(account.Id, recipients[0].Id, id, !activating, [], "Observación inicial del fixture");
                await new TechnicalAccessAssignmentStateService(db).RecordVerifiedRoleStateAsync(otherAccount.Id, recipients[1].Id, id, true, [], "Cuenta ajena");
            }
            else
            {
                var target = new TechnicalPermission { Code = code, Name = "Permiso físico " + index, BusinessApplicationId = app.Id, ConnectorId = connector.Id,
                    TechnicalAccessResourceId = resource.Id, Action = "SqlEntitlementTable", AccessMechanismId = mechanism.Id };
                db.Add(target); await db.SaveChangesAsync(); id = target.Id;
                db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id, TechnicalPermissionId = id });
                foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
                    db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = id, OperationType = operation, ExecutionMode = "Automatic", MaxRetries = 0, TimeoutSeconds = 5 });
                await new TechnicalAccessAssignmentStateService(db).RecordVerifiedPermissionStateAsync(account.Id, recipients[0].Id, id, !activating, [], "Observación inicial del fixture");
                await new TechnicalAccessAssignmentStateService(db).RecordVerifiedPermissionStateAsync(otherAccount.Id, recipients[1].Id, id, true, [], "Cuenta ajena");
            }
            targets.Add(new(id, code));
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.EventAccess194(AccountName,AccessCode) VALUES(N'otra_cuenta194',{code});");
            var present = outcome == "AlreadyCorrect" ? activating : !activating;
            if (present) await db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.EventAccess194(AccountName,AccessCode) VALUES(N'cuenta_evento194',{code});");
        }
        var lateResource = new TechnicalAccessResource { Code = "TARDIO194", BusinessApplicationId = app.Id, TechnicalConnectionId = connection.Id,
            ExternalReference = "tardio194", ExternalReferenceType = "SqlEntitlementTable" };
        db.Add(lateResource); await db.SaveChangesAsync();
        var fail = outcome == "WriteFailure" ? "IF EXISTS(SELECT 1 FROM inserted WHERE AccountName=N'cuenta_evento194' AND AccessCode=N'acceso194_0') OR EXISTS(SELECT 1 FROM deleted WHERE AccountName=N'cuenta_evento194' AND AccessCode=N'acceso194_0') THROW 51040,N'Fallo SQL controlado de ejecución 194',1;" : "";
        var reverse = outcome == "VerifyFailure" ? activating
            ? "DELETE a FROM dbo.EventAccess194 a JOIN inserted i ON a.AccountName=i.AccountName AND a.AccessCode=i.AccessCode WHERE i.AccountName=N'cuenta_evento194' AND i.AccessCode=N'acceso194_0';"
            : "INSERT dbo.EventAccess194(AccountName,AccessCode) SELECT AccountName,AccessCode FROM deleted WHERE AccountName=N'cuenta_evento194' AND AccessCode=N'acceso194_0';" : "";
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER dbo.EventAccess194_Trace ON dbo.EventAccess194 AFTER INSERT,DELETE AS BEGIN SET NOCOUNT ON; IF TRIGGER_NESTLEVEL()>1 RETURN; " + fail
            + " INSERT dbo.EventAccessWrites194(AccountName,AccessCode,Operation) SELECT AccountName,AccessCode,N'Grant' FROM inserted UNION ALL SELECT AccountName,AccessCode,N'Revoke' FROM deleted; " + reverse + " END;");
        await AssignedCatalogEvent194Sql.PoliciesAsync(db, nameof(Account), governed);
        return new(requester, person, account, otherAccount, otherAccount.RowVersion.ToArray(), app, connector, recipients[0], mechanism.Id, lateResource, targets.ToArray());
    }

    private sealed record PhysicalRow(string AccountName, string AccessCode);
    private static async Task<PhysicalRow[]> ReadPhysicalAsync(SataxisDbContext db)
    {
        await using var sql = new SqlConnection(db.Database.GetConnectionString()); await sql.OpenAsync();
        await using var command = new SqlCommand("SELECT AccountName,AccessCode FROM dbo.EventAccess194 ORDER BY AccountName,AccessCode", sql);
        await using var reader = await command.ExecuteReaderAsync(); var rows = new List<PhysicalRow>();
        while (await reader.ReadAsync()) rows.Add(new(reader.GetString(0), reader.GetString(1))); return rows.ToArray();
    }

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba física SQL de eventos de Cuenta"; public string CorrelationId => "cuenta-fisica194";
        public string RequestPath => "/api/accesschangetasks"; public string HttpMethod => "POST";
    }

    private sealed class Runtime(PartialUpdateSqlFixture fixture, long taskId) : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => default;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); return Task.CompletedTask; }
        public async Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken, string? checkpointToken = null)
        {
            await using var db = fixture.CreateContext();
            await new ExecutionQueueService(db).UpdateOwnedProgressByInternalIdAsync(taskId, WorkerName, TimeSpan.FromMinutes(5),
                new(percent, current, total, message, checkpointToken), cancellationToken);
        }
    }
}
