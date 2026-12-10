using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Worker.QueueProcessing;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SapRevocationPreservesRoleRequiredThroughAnotherConnector(bool aliasIsRole)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget();
        var seed = await ConfigureSapTaskAsync(fixture, target, false);
        await using var db = fixture.CreateContext();
        await AddSapAliasAsync(db, seed, aliasIsRole);
        Assert.False((await new TechnicalAccessAssignmentStateService(db)
            .EvaluatePermissionRevocationAsync(seed.AccountId, seed.AccessId, [])).PhysicalRevokeRequired);
        var result = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.NotNull(result); Assert.Equal("Failed", result.Status); Assert.Equal(0, target.Attempts);
        Assert.Contains("otro origen", result.ErrorMessage);
        // Un mandante distinto no representa la misma Cuenta física.
        db.ChangeTracker.Clear();
        var otherIdentity = await db.AccountTechnicalConnections.SingleAsync(x => x.Connector!.Code == "SAP-ALIAS");
        otherIdentity.ExternalAccountId = "002:ZSAXRFC01"; await db.SaveChangesAsync();
        Assert.True((await new TechnicalAccessAssignmentStateService(db)
            .EvaluatePermissionRevocationAsync(seed.AccountId, seed.AccessId, [])).PhysicalRevokeRequired);
    }

    private static async Task AddSapAliasAsync(SATAxis.Infrastructure.Data.SataxisDbContext db, Seed seed, bool aliasIsRole)
    {
        var original = await db.TechnicalPermissions.Include(x => x.Connector).ThenInclude(x => x!.TechnicalConnection)
            .SingleAsync(x => x.Id == seed.AccessId);
        Assert.NotNull(original.Connector);
        var other = new Connector { Code = "SAP-ALIAS", Name = "Otra representación SAP",
            TechnicalConnectionId = original.Connector.TechnicalConnectionId };
        db.Add(other); await db.SaveChangesAsync();
        var identity = new AccountTechnicalConnection { AccountId = seed.AccountId, ConnectorId = other.Id,
            TechnicalConnectionId = other.TechnicalConnectionId, ExternalAccountId = "001:ZSAXRFC01",
            ExternalAccountIdType = "SapClientUserName", ExternalScope = ConnectorAccountIdentification.From(other, 0).ExternalAccountScope,
            ResolutionStatus = "NaturalKeyVerified" };
        db.Add(identity);
        if (aliasIsRole)
        {
            var alias = new TechnicalRole { Code = "SAP-ALIAS", Name = "Rol requerido",
                BusinessApplicationId = original.BusinessApplicationId, ConnectorId = other.Id,
                TechnicalAccessResourceId = original.TechnicalAccessResourceId, Action = "SapRoleProfile",
                MaterializationMode = "PlatformEntitlement", AccessRight = "Texto que no cambia el rol PFCG" };
            db.Add(alias); await db.SaveChangesAsync();
            var assignment = new AccountTechnicalRoleAssignment { AccountId = seed.AccountId, TechnicalRoleId = alias.Id, DesiredState = "Present" };
            db.Add(assignment); await db.SaveChangesAsync();
            db.Add(new AccountTechnicalRoleAssignmentSource { AccountTechnicalRoleAssignmentId = assignment.Id,
                SourceName = "Otro origen SAP", SourceReference = "sap-alias", ValidFrom = DateTimeOffset.UtcNow.AddMinutes(-1) });
        }
        else
        {
            var alias = new TechnicalPermission { Code = "SAP-ALIAS", Name = "Permiso requerido",
                BusinessApplicationId = original.BusinessApplicationId, ConnectorId = other.Id,
                TechnicalAccessResourceId = original.TechnicalAccessResourceId, Action = "SapRoleProfile",
                AccessRight = "Texto que no cambia el rol PFCG" };
            db.Add(alias); await db.SaveChangesAsync();
            var assignment = new AccountTechnicalPermissionAssignment { AccountId = seed.AccountId, TechnicalPermissionId = alias.Id, DesiredState = "Present" };
            db.Add(assignment); await db.SaveChangesAsync();
            db.Add(new AccountTechnicalPermissionAssignmentSource { AccountTechnicalPermissionAssignmentId = assignment.Id,
                SourceName = "Otro origen SAP", SourceReference = "sap-alias", ValidFrom = DateTimeOffset.UtcNow.AddMinutes(-1) });
        }
        await db.SaveChangesAsync();
        Assert.NotEqual(identity.ExternalScope, (await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == seed.AccountId
            && x.ConnectorId == original.ConnectorId)).ExternalScope);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SapQueueDispatcherCompletesOrBlocksUncertainOperation(bool uncertain)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget();
        var seed = await ConfigureSapTaskAsync(fixture, target, false, uncertain ? "sapwritecrash" : "sapwrite");
        await using var db = fixture.CreateContext();
        var row = await db.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
        row.Status = ExecutionQueueStatuses.Queued; row.LockedByWorkerName = ""; row.LockedUntil = null; row.Attempts = 0;
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        var claimed = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(10)));
        var dispatcher = new ExecutionQueueJobDispatcher([new AccessImpactQueueJobHandler(SapService(db), null!, null!, null!, null!, null!, null!)],
            new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var completion = await dispatcher.ProcessAsync(claimed, new SapSqlRuntime(fixture, seed.QueueId), CancellationToken.None);
        Assert.Equal(!uncertain, completion.Success);
        Assert.False(completion.Retryable);
        await queue.CompleteOwnedByInternalIdAsync(claimed.Id, "worker-prueba", completion);
        await using var check = fixture.CreateContext();
        var saved = await check.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
        Assert.Equal(uncertain ? "Failed" : "Completed", saved.Status);
        Assert.Equal(1, target.Attempts);
        Assert.Null(await new ExecutionQueueService(check).ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(10)));
        if (uncertain) await Assert.ThrowsAsync<InvalidOperationException>(() => new ExecutionQueueService(check).RetryByInternalIdAsync(saved.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SapGrantRequiresCurrentJustificationAndRevocationPreservesIt(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget(); target.RemoveTarget();
        target.SetRoles(target.Roles.Concat(new SapRoleAssignment[] {
            new() { RoleName = "Z_OBJETIVO", ValidFrom = "20200101", ValidTo = "20201231" },
            new() { RoleName = "Z_OBJETIVO", ValidFrom = "20900101", ValidTo = "20901231" }
        }).ToArray());
        var seed = await ConfigureSapTaskAsync(fixture, target, role);
        await using var db = fixture.CreateContext();
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var source = TechnicalAccessAssignmentSourceContext.Justification("Manual", "sap-prueba", "Asignación SAP autorizada");
        var state = new TechnicalAccessAssignmentStateService(db);
        if (role) await state.SynchronizeRoleJustificationsAsync(seed.AccountId, task.ApplicationConnectorAccountRecipientId, seed.AccessId, [source], "Prueba");
        else await state.SynchronizePermissionJustificationsAsync(seed.AccountId, task.ApplicationConnectorAccountRecipientId, seed.AccessId, [source], "Prueba");
        task.RemediationType = role ? "GovernedRoleGrant" : "GovernedPermissionGrant";
        task.RecommendedAction = "Grant"; task.AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(new[] { source });
        if (!role) db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = seed.AccessId, OperationType = "Grant", ExecutionMode = "InheritConnector" });
        await db.SaveChangesAsync();
        var result = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.NotNull(result); Assert.True(result.Status == "Verified", result.ResultJson + " | " + result.ErrorMessage);
        Assert.Equal(1, target.Attempts); Assert.Equal(3, target.Roles.Length);
        Assert.Contains(target.Roles, x => x.RoleName == "Z_OBJETIVO" && x.ValidFrom == "20200101" && x.ValidTo == "20201231");
        Assert.DoesNotContain(target.Roles, x => x.RoleName == "Z_OBJETIVO" && x.ValidFrom == "20900101");
        Assert.Contains(target.Roles, x => x.RoleName == "Z_OBJETIVO" && x.ValidTo == "99991231");
        // Una nueva revocación no puede retirar un acceso que sigue justificado.
        var revoke = await AddSapTaskAsync(db, seed, "Revoke");
        var blocked = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(revoke.TaskId, Request(revoke));
        Assert.NotNull(blocked); Assert.Equal("Cancelled", blocked.Status); Assert.Equal(1, target.Attempts);
    }

    [Fact]
    public async Task SapSubmissionIsDurableWhileWorkerHeartbeatAndProgressContinue()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget();
        var seed = await ConfigureSapTaskAsync(fixture, target, false, "sapwritehold");
        await using var db = fixture.CreateContext();
        var running = SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        try
        {
            await target.WaitUntilEnteredAsync();
            await using var check = fixture.CreateContext();
            Assert.Contains("\"sapSubmissionRecorded\":true", (await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).ResultSummary);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await new SapSqlRuntime(fixture, seed.QueueId).UpdateProgressAsync(50, 0, 1, "Comprobando progreso durante SAP", timeout.Token);
            await check.ExecutionQueueItems.Where(x => x.Id == seed.QueueId).ExecuteUpdateAsync(
                update => update.SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(10))
                    .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow), timeout.Token);
            var sameTarget = await check.TechnicalPermissions.AsNoTracking().SingleAsync(x => x.Id == seed.AccessId);
            var otherPermission = new TechnicalPermission { Code = "SAP-OTRO", Name = "Otra representación del rol",
                BusinessApplicationId = sameTarget.BusinessApplicationId, ConnectorId = sameTarget.ConnectorId,
                TechnicalAccessResourceId = sameTarget.TechnicalAccessResourceId, Action = sameTarget.Action,
                AccessMechanismId = sameTarget.AccessMechanismId };
            check.Add(otherPermission); await check.SaveChangesAsync();
            check.Add(new TechnicalPermissionOperation { TechnicalPermissionId = otherPermission.Id, OperationType = "Revoke", ExecutionMode = "InheritConnector" });
            await check.SaveChangesAsync();
            var other = await AddSapTaskAsync(check, seed with { AccessId = otherPermission.Id }, "Revoke");
            var blocked = await SapService(check).ExecuteAccessRemediationTaskByInternalIdAsync(other.TaskId, Request(other));
            Assert.NotNull(blocked); Assert.Equal("Failed", blocked.Status); Assert.Equal(1, target.Attempts);
            await AssertSapEvidenceCodeAsync(check, other.TaskId, "AccountBusy");
        }
        finally { target.Release(); }
        Assert.Equal("Verified", (await running)!.Status);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task SapGovernedWorkerRevokePersistsIdentityEvidenceAndOnlyTargetObservation(bool role, bool shared)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget();
        target.SetRoles(target.Roles.Where(x => x.RoleName != "Z_OBJETIVO").Concat(new SapRoleAssignment[] {
            new() { RoleName = "Z_OBJETIVO", ValidFrom = "20200101", ValidTo = "20201231" },
            new() { RoleName = "Z_OBJETIVO", ValidFrom = DateTime.Today.ToString("yyyyMMdd"), ValidTo = DateTime.Today.ToString("yyyyMMdd") },
            new() { RoleName = "Z_OBJETIVO", ValidFrom = "20900101", ValidTo = "20901231" }
        }).ToArray());
        var seed = await ConfigureSapTaskAsync(fixture, target, role);
        await using var db = fixture.CreateContext();
        if (shared)
        {
            (await db.TechnicalAccessResources.SingleAsync(x => x.ExternalReference == "Z_OBJETIVO")).BusinessApplicationId = null;
            await db.SaveChangesAsync();
        }
        var result = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.NotNull(result);
        Assert.True(result.Status == "Verified", result.ResultJson + " | " + result.ErrorMessage);
        Assert.Equal(1, target.Attempts);
        Assert.Equal("Z_AJENO", Assert.Single(target.Roles).RoleName);
        await using var check = fixture.CreateContext();
        Assert.Equal("Absent", await ObservedAsync(check, seed));
        var identity = await check.AccountTechnicalConnections.SingleAsync(x => x.AccountId == seed.AccountId);
        Assert.Equal("NaturalKeyVerified", identity.ResolutionStatus);
        Assert.Equal("001:ZSAXRFC01", identity.ExternalAccountId);
        Assert.Contains("\"accountRecreationDetected\":false", identity.ResolutionEvidenceJson);
        var unrelated = await check.AccountTechnicalPermissionAssignments.SingleAsync(x => x.Id == seed.UnrelatedAssignmentId);
        Assert.Equal(seed.UnrelatedVersion, unrelated.RowVersion);
        var evidence = await check.Set<PlatformAccessChangeEvidence>().Where(x => x.AccessRemediationTaskId == seed.TaskId).ToArrayAsync();
        Assert.Contains(evidence, x => x.Operation == "Revoke" && x.VerificationJson.Contains("\"Verified\":true"));
        Assert.DoesNotContain("Clave ficticia", JsonSerializer.Serialize(evidence));
        await SapService(check).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        Assert.Equal(1, target.Attempts);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task LostReplyWithoutAnEffectStillRequiresObservation()
        => CheckLostSapReplyAsync("sapwritecrashbefore");

    [Theory]
    [InlineData("sapwritecrash")]
    [InlineData("sapwritewarning")]
    public Task SapUncertainWorkerResultSurvivesContextAndRejectsReplay(string mode)
        => CheckLostSapReplyAsync(mode);

    private static async Task CheckLostSapReplyAsync(string mode)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget();
        var seed = await ConfigureSapTaskAsync(fixture, target, false, mode);
        await using (var db = fixture.CreateContext())
        {
            var result = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
            Assert.NotNull(result); Assert.Equal("Failed", result.Status);
        }
        Assert.Equal(1, target.Attempts);
        Assert.Equal(mode == "sapwritecrashbefore", target.Roles.Any(x => x.RoleName == "Z_OBJETIVO"));
        await using var check = fixture.CreateContext();
        var task = await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        Assert.Contains("\"externalMutationStarted\":true", task.ResultSummary);
        Assert.Equal("Present", await ObservedAsync(check, seed));
        var error = await Assert.ThrowsAsync<SataxisExecutionException>(() =>
            SapService(check).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed)));
        Assert.False(error.Retryable); Assert.Equal("ACCESS_REMEDIATION_REQUIRES_VERIFICATION", error.ErrorCode);
        Assert.Equal(1, target.Attempts);
        if (mode != "sapwritecrashbefore") target.RestoreTarget(); // Una corrección ajena tampoco acredita el resultado.
        var next = await AddSapTaskAsync(check, seed, "Revoke");
        var nextResult = await SapService(check).ExecuteAccessRemediationTaskByInternalIdAsync(next.TaskId, Request(next));
        Assert.NotNull(nextResult); Assert.Equal("Failed", nextResult.Status);
        await AssertSapEvidenceCodeAsync(check, next.TaskId, "PreviousOutcomeUncertain");
        Assert.Equal(1, target.Attempts);
    }

    [Theory]
    [InlineData("approval")]
    [InlineData("readOnly")]
    [InlineData("sourceChanged")]
    [InlineData("expiredLease")]
    [InlineData("otherApplication")]
    public async Task SapWorkerDoesNotWriteWithoutUnambiguousIdentityAndGovernance(string guard)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget();
        var seed = await ConfigureSapTaskAsync(fixture, target, false);
        await using var db = fixture.CreateContext();
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var connector = await db.Connectors.SingleAsync(x => x.Id == task.ConnectorId);
        if (guard == "approval") task.RequiredApprovalCount = 1;
        if (guard == "readOnly") connector.ReadOnlyMode = true;
        if (guard == "otherApplication")
        {
            var other = new BusinessApplication { Code = "OTHER_SAP_APP", Name = "Otra aplicación" };
            db.Add(other); await db.SaveChangesAsync();
            (await db.TechnicalAccessResources.SingleAsync(x => x.ExternalReference == "Z_OBJETIVO")).BusinessApplicationId = other.Id;
        }
        if (guard == "sourceChanged")
        {
            var config = target.Configuration("sapwrite"); config["client"] = "002";
            connector.TechnicalConnection.ConfigurationJson = JsonSerializer.Serialize(config);
        }
        if (guard == "expiredLease")
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId)).LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        if (guard == "approval")
            await Assert.ThrowsAsync<InvalidOperationException>(() => SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed)));
        else if (guard == "expiredLease")
            await Assert.ThrowsAsync<ExecutionQueueLeaseLostException>(() => SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed)));
        else
        {
            var result = await SapService(db).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
            Assert.NotNull(result); Assert.NotEqual("Verified", result.Status);
        }
        Assert.Equal(0, target.Attempts);
    }

    private static AccessImpactService SapService(SATAxis.Infrastructure.Data.SataxisDbContext db) =>
        new(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            sapRoleClient: new(SapRoleClientTests.AdapterPath, Path.GetTempPath()));

    private static async Task AssertSapEvidenceCodeAsync(SATAxis.Infrastructure.Data.SataxisDbContext db, long taskId, string code)
    {
        var evidence = await db.Set<PlatformAccessChangeEvidence>().AsNoTracking()
            .Where(x => x.AccessRemediationTaskId == taskId).ToArrayAsync();
        Assert.Contains(evidence, x => x.ResultJson.Contains(code, StringComparison.Ordinal));
    }

    private static async Task<Seed> AddSapTaskAsync(SATAxis.Infrastructure.Data.SataxisDbContext db, Seed seed, string operation)
    {
        var original = await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId);
        var task = new AccessRemediationTask { TaskNumber = "SAP-" + Guid.NewGuid().ToString("N"),
            RemediationType = (seed.Role ? "GovernedRole" : "GovernedPermission") + operation, RecommendedAction = operation,
            AccountId = original.AccountId, PersonId = original.PersonId, ConnectorId = original.ConnectorId,
            BusinessApplicationId = original.BusinessApplicationId, TechnicalPlatformId = original.TechnicalPlatformId,
            TechnicalPermissionId = seed.Role ? null : seed.AccessId, TechnicalRoleId = seed.Role ? seed.AccessId : null,
            ApplicationConnectorAccountRecipientId = original.ApplicationConnectorAccountRecipientId,
            AccountTechnicalConnectionId = original.AccountTechnicalConnectionId, Status = "PendingExecution", IsAutomatic = true,
            IsDryRunOnly = false, Justification = "Prueba SAP gobernada" };
        db.Add(task); await db.SaveChangesAsync();
        var queue = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution, QueueName = ExecutionQueueNames.IamAccess,
            EntityType = nameof(AccessRemediationTask), EntityId = task.Id, Status = "Running", Attempts = 1,
            LockedByWorkerName = "worker-prueba", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10) };
        db.Add(queue); await db.SaveChangesAsync();
        return seed with { TaskId = task.Id, QueueId = queue.Id, QueuePublicId = queue.PublicId };
    }

    private sealed class SapSqlRuntime(PartialUpdateSqlFixture fixture, long queueId, string workerName = "worker-prueba") : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public async Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        {
            await using var db = fixture.CreateContext();
            Assert.True(await db.ExecutionQueueItems.AnyAsync(x => x.Id == queueId && x.Status == "Running"
                && x.LockedByWorkerName == workerName && x.LockedUntil > DateTimeOffset.UtcNow, cancellationToken));
        }
        public async Task UpdateProgressAsync(int? percent, long? current, long? total, string message,
            CancellationToken cancellationToken, string? checkpointToken = null)
        {
            await using var db = fixture.CreateContext();
            await new ExecutionQueueService(db).UpdateProgressByInternalIdAsync(queueId,
                new(percent, current, total, message, checkpointToken), cancellationToken);
        }
    }

    private static async Task<Seed> ConfigureSapTaskAsync(PartialUpdateSqlFixture fixture, SapTarget target, bool role, string mode = "sapwrite",
        string username = "ZSAXRFC01")
    {
        var seed = await SeedAsync(fixture, role);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == task.ConnectorId);
        connector.TechnicalConnection.Type = TechnicalConnectionTypes.SapRoles;
        connector.TechnicalConnection.ConfigurationJson = JsonSerializer.Serialize(target.Configuration(mode));
        var mechanism = new ConnectorAccessMechanismConfiguration { Id = Guid.NewGuid(), Name = "Roles SAP", Kind = "SapRoleProfile" };
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(new { mechanisms = new[] { mechanism } }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var permission = await db.TechnicalPermissions.SingleAsync(x => x.Code.StartsWith("P-") && x.BusinessApplicationId == task.BusinessApplicationId);
        var technicalRole = await db.TechnicalRoles.SingleAsync(x => x.BusinessApplicationId == task.BusinessApplicationId);
        permission.Action = technicalRole.Action = "SapRoleProfile";
        permission.AccessMechanismId = technicalRole.AccessMechanismId = mechanism.Id;
        var resource = await db.TechnicalAccessResources.SingleAsync(x => x.Id == permission.TechnicalAccessResourceId);
        resource.ResourceType = TechnicalAccessResourceTypes.PlatformRole;
        resource.ExternalReference = "Z_OBJETIVO"; resource.ExternalReferenceType = "SapRole";
        var account = await db.Accounts.SingleAsync(x => x.Id == seed.AccountId);
        account.Username = username;
        var relation = await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == seed.AccountId);
        relation.ExternalAccountId = "001:" + username; relation.ExternalAccountIdType = "SapClientUserName";
        relation.ResolutionStatus = "NaturalKeyVerified"; relation.ObservedAccountName = account.Username;
        relation.ExternalScope = ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope;
        await db.SaveChangesAsync();
        // La revisión del origen cambia al guardar la configuración; capturar el ámbito resultante.
        relation.ExternalScope = ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope;
        await db.SaveChangesAsync();
        return seed;
    }

    private sealed class SapTarget : IDisposable
    {
        private readonly string id = Guid.NewGuid().ToString("N");
        private string PathName => Path.Combine(Path.GetTempPath(), "SATAxisSapWriteTest_" + id + ".json");
        public SapTarget() => File.WriteAllText(PathName, JsonSerializer.Serialize(new[]
        {
            new SapRoleAssignment { RoleName = "Z_OBJETIVO", ValidFrom = "20000101", ValidTo = "99991231" },
            new SapRoleAssignment { RoleName = "Z_AJENO", ValidFrom = "20000101", ValidTo = "99991231", OriginFlag = "X" }
        }));
        public SapRoleAssignment[] Roles => JsonSerializer.Deserialize<SapRoleAssignment[]>(File.ReadAllText(PathName))!;
        public void SetRoles(SapRoleAssignment[] roles) => File.WriteAllText(PathName, JsonSerializer.Serialize(roles));
        public int Attempts => File.Exists(PathName + ".attempts") ? File.ReadAllLines(PathName + ".attempts").Length : 0;
        public Dictionary<string, string> Configuration(string mode)
        { var config = SapRoleClientTests.Configuration(mode); config["username"] = id; return config; }
        public void RemoveTarget() => File.WriteAllText(PathName, JsonSerializer.Serialize(Roles.Where(x => x.RoleName != "Z_OBJETIVO")));
        public void RestoreTarget() => File.WriteAllText(PathName, JsonSerializer.Serialize(Roles.Append(
            new SapRoleAssignment { RoleName = "Z_OBJETIVO", ValidFrom = "20000101", ValidTo = "99991231" })));
        public void Release() => File.WriteAllText(PathName + ".release", "Continuar");
        public void HoldRead() => File.WriteAllText(PathName + ".holdread", "Esperar lectura");
        public void FailRead() => File.WriteAllText(PathName + ".failread", "Lectura incompleta");
        public async Task WaitUntilEnteredAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            while (!File.Exists(PathName + ".entered")) await Task.Delay(20, timeout.Token);
        }
        public void Dispose()
        { foreach (var suffix in new[] { "", ".attempts", ".entered", ".release", ".holdread", ".failread" }) File.Delete(PathName + suffix); }
    }
}
