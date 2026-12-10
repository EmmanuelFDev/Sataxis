using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    [Theory]
    [InlineData("RequiresAttention", "Fallos pendientes")]
    [InlineData("DerivedWorkRunning", "Trabajos derivados en curso")]
    [InlineData("PendingVerification", "Verificación pendiente")]
    public void RecoveredWorkKeepsItsOperationNameInThePendingLabel(string state, string label)
    {
        var row = new ExecutionQueueItem { EntityType = nameof(Person), JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Completed, WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode };
        row.ResultJson = OperationalRecoveryMetadata.Record("{}", new(1, row.PublicId, Guid.NewGuid(), DateTimeOffset.UtcNow,
            "Revisado", row.Status, true));
        var summary = GovernedOperationSummaryFactory.Create(row, Guid.NewGuid(), null, null, new(1, 0, 1, 0, 0))
            with { OperationLabel = "Sincronizar accesos", PresentationState = state };
        Assert.Equal($"Sincronizar accesos · {label}", GovernedOperationPresentation.Label(summary));
    }

    [Theory]
    [InlineData(nameof(Person), false, false, false)]
    [InlineData(nameof(AgileRole), false, true, false)]
    [InlineData(nameof(Account), true, false, false)]
    [InlineData(nameof(TechnicalRole), true, true, false)]
    [InlineData(nameof(BusinessApplication), false, false, false)]
    [InlineData(nameof(Person), false, false, true)]
    [InlineData(nameof(AgileRole), true, true, true)]
    public async Task ClosedUnstartedAccessKeepsItsClosureWhenTheExpectedAccessCancelsIt(string owner, bool legacy, bool revoke, bool oldFormat)
    {
        await using var db = CreateDatabase();
        var (queue, root, child, task) = await ClosedAccessForCancellationAsync(db, owner, legacy, revoke, oldFormat);
        var decision = (await queue.GetByInternalIdAsync(root.Id))!.AdministrativeClosure;
        var history = child.ResultJson;
        var logs = await db.ExecutionQueueItemLogs.CountAsync();
        task.Status = AccessRemediationStatuses.Cancelled;
        await queue.CancelByInternalIdAsync(child.Id, "Cancelada porque cambió el acceso esperado.");
        db.ChangeTracker.Clear();
        var after = (await queue.GetByInternalIdAsync(root.Id))!;
        Assert.Equal(decision, after.AdministrativeClosure);
        Assert.NotNull((await queue.GetByInternalIdAsync(child.Id))!.AdministrativeClosure);
        Assert.Empty((await TaskPendingOperationSummaryQuery.ModelAsync(db, [root.Id], default))[root.Id]);
        Assert.Empty(await GovernedOperationSummaryQuery.LatestByEntityAsync(db, owner,
            new Dictionary<long, Guid> { [root.EntityId!.Value] = Guid.NewGuid() }));
        var cancelled = await db.ExecutionQueueItems.SingleAsync(row => row.Id == child.Id);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, cancelled.Status);
        Assert.Equal(0, cancelled.Attempts);
        var preserved = JsonNode.Parse(cancelled.ResultJson)!.AsObject();
        preserved.Remove("administrativeClosureScopeAliases");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(history), preserved));
        Assert.Equal(1, JsonDocument.Parse(cancelled.ResultJson).RootElement.GetProperty("administrativeClosures").GetArrayLength());
        Assert.True(await db.ExecutionQueueItemResources.AnyAsync(row => row.ExecutionQueueItemId == child.Id && !row.IsDeleted));
        Assert.True(await db.ExecutionQueueItemLogs.CountAsync() > logs); // La cancelación conserva su propio registro.
        Assert.False(await db.PlatformAccessChangeEvidence.AnyAsync());
    }

    [Fact]
    public async Task UpgradingTheScopeNeverReclosesAnAlreadyInvalidHistoricalDecision()
    {
        await using var db = CreateDatabase();
        var (queue, root, child, task) = await ClosedAccessForCancellationAsync(db, nameof(Person), false, false, true);
        child.ErrorMessage = "Otro resultado posterior al cierre";
        await db.SaveChangesAsync();
        Assert.Null((await queue.GetByInternalIdAsync(root.Id))!.AdministrativeClosure);
        task.Status = AccessRemediationStatuses.Cancelled;
        await queue.CancelByInternalIdAsync(child.Id, "Acceso sustituido sin ejecutar");
        Assert.Null((await queue.GetByInternalIdAsync(root.Id))!.AdministrativeClosure);
        Assert.DoesNotContain("administrativeClosureScopeAliases", root.ResultJson);
    }

    [Theory]
    [InlineData("run")]
    [InlineData("execution")]
    [InlineData("platform")]
    public async Task AContradictoryWriteHistoryBlocksClosureEvenWhenTheUnstartedJobHasTypedNoEffectEvidence(string source)
    {
        await using var db = CreateDatabase();
        var (queue, root, _, task) = await ClosedAccessForCancellationAsync(db, nameof(Person), false, false);
        if (source == "run") db.Add(new AutomatedRemediationRun { AccessRemediationTaskId = task.Id,
            Status = AccessRemediationStatuses.Failed, IsDryRun = false, ResultJson = "{\"externalMutationStarted\":true}" });
        if (source == "execution") db.Add(new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
            JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = ExecutionQueueStatuses.Failed, Attempts = 1,
            ResultJson = "{\"externalMutationStarted\":true}" });
        if (source == "platform") db.Add(new PlatformAccessChangeEvidence { AccessRemediationTaskId = task.Id, Operation = "Grant" });
        await db.SaveChangesAsync();
        var after = (await queue.GetByInternalIdAsync(root.Id))!;
        Assert.Null(after.AdministrativeClosure);
        Assert.False(after.ActionCapabilities!.CanCloseAdministrative.Allowed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.CloseAdministrativeAsync(root.PublicId,
            new(after.RowVersion, after.AdministrativeClosureScopeVersion, "No ocultar la escritura anterior", true)));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SqlCancellationPreservesTheExistingDecisionAndReservationsButANewChildReopensIt()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "CIERRE-SQL", FirstName = "Persona", LastName = "Cierre SQL" };
        var other = new Person { EmployeeNumber = "OTRA-CIERRE-SQL", FirstName = "Otra", LastName = "Persona" };
        db.AddRange(person, other); await db.SaveChangesAsync();
        var graph = await AssignedCatalogEvent194Sql.SeedAccessAsync(db, person, other);
        var (queue, root, child, task) = await ClosedAccessForCancellationAsync(db, nameof(Person), false, false, true, person, graph.Shared.Id);
        var closure = (await queue.GetByInternalIdAsync(root.Id))!.AdministrativeClosure;
        var reservation = await db.ExecutionQueueItemResources.SingleAsync(row => row.ExecutionQueueItemId == child.Id);
        var reservationVersion = reservation.RowVersion.ToArray();
        var notices = await db.NotificationOccurrences.CountAsync();
        task.Status = AccessRemediationStatuses.Cancelled;
        await queue.CancelByInternalIdAsync(child.Id, "Cancelada porque cambió el acceso esperado.");
        db.ChangeTracker.Clear();
        Assert.Equal(closure, (await queue.GetByInternalIdAsync(root.Id))!.AdministrativeClosure);
        Assert.Empty((await TaskPendingOperationSummaryQuery.ModelAsync(db, [root.Id], default))[root.Id]);
        Assert.Equal(reservationVersion, (await db.ExecutionQueueItemResources.SingleAsync(row => row.Id == reservation.Id)).RowVersion);
        Assert.False(await db.PlatformAccessChangeEvidence.AnyAsync());
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync());
        db.Add(new ExecutionQueueItem { ParentExecutionQueueItemId = root.Id, JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Failed, FinishedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        Assert.Null((await queue.GetByInternalIdAsync(root.Id))!.AdministrativeClosure);
    }

    [Fact]
    public void ScopeAliasIsBoundToTheOriginalDecisionAndNeverAcceptsMalformedMetadata()
    {
        var id = Guid.NewGuid(); var actor = Guid.NewGuid();
        var decision = new AdministrativeClosureInfo(1, id, actor, DateTimeOffset.UtcNow, "Revisado", "FORMATO-ANTERIOR", 1);
        var original = AdministrativeClosureMetadata.Record("{}", decision);
        Assert.True(AdministrativeClosureMetadata.HasLegacyScope(original));
        var updated = AdministrativeClosureMetadata.AddScopeAlias(original, decision, "S2:ACTUAL");
        Assert.False(AdministrativeClosureMetadata.HasLegacyScope(updated));
        Assert.Equal(decision, AdministrativeClosureMetadata.Read(updated, id, "S2:ACTUAL"));
        Assert.Null(AdministrativeClosureMetadata.Read(updated, id, "S2:OTRO"));
        var nextDecision = AdministrativeClosureMetadata.Record(updated, decision with { ClosedAt = decision.ClosedAt.AddMinutes(1) });
        Assert.Null(AdministrativeClosureMetadata.Read(nextDecision, id, "S2:ACTUAL"));
        Assert.False(AdministrativeClosureMetadata.HasLegacyScope("{\"administrativeClosures\":[{\"version\":1}]}"));
    }

    [Theory]
    [InlineData("attempt")]
    [InlineData("payload")]
    [InlineData("error")]
    [InlineData("result")]
    [InlineData("task-result")]
    [InlineData("cycle")]
    [InlineData("approval")]
    [InlineData("definition")]
    [InlineData("verification")]
    [InlineData("effect")]
    [InlineData("child")]
    [InlineData("reservation")]
    public async Task CancellationNeverHidesANewAttemptDefinitionApprovalOrPhysicalEvidence(string change)
    {
        await using var db = CreateDatabase();
        var (queue, root, child, task) = await ClosedAccessForCancellationAsync(db, nameof(Person), false, false);
        task.Status = AccessRemediationStatuses.Cancelled;
        await queue.CancelByInternalIdAsync(child.Id, "Acceso sustituido sin ejecutar");
        Assert.NotNull((await queue.GetByInternalIdAsync(root.Id))!.AdministrativeClosure);
        switch (change)
        {
            case "attempt": child.Attempts++; break;
            case "payload": child.PayloadJson = "{\"destination\":\"otro\"}"; break;
            case "error": child.ErrorMessage = "Otra causa"; break;
            case "result": child.ResultJson = AdministrativeClosureMetadata.Record("{\"externalMutationStarted\":true}",
                (await queue.GetByInternalIdAsync(child.Id))!.AdministrativeClosure!); break;
            case "task-result": task.ResultSummary = "{\"externalMutationStarted\":true}"; break;
            case "cycle": task.NotificationCycleId = Guid.NewGuid(); break;
            case "approval": task.RequiredApprovalCount++; break;
            case "definition": task.EffectiveOperationHash = "OTRO-DESTINO"; break;
            case "verification": task.VerifiedAt = DateTimeOffset.UtcNow; break;
            case "effect": db.Add(new PlatformAccessChangeEvidence { AccessRemediationTaskId = task.Id, Operation = "Grant" }); break;
            case "child": db.Add(new ExecutionQueueItem { ParentExecutionQueueItemId = root.Id,
                JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Failed }); break;
            case "reservation": db.Add(new ExecutionQueueItemResource { ExecutionQueueItemId = child.Id, ResourceKey = "account:301" }); break;
        }
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Null((await queue.GetByInternalIdAsync(root.Id))!.AdministrativeClosure);
    }

    private static async Task<(ExecutionQueueService Queue, ExecutionQueueItem Root, ExecutionQueueItem Child, AccessRemediationTask Task)>
        ClosedAccessForCancellationAsync(SataxisDbContext db, string owner, bool legacy, bool revoke, bool oldFormat = false,
            Person? existingPerson = null, long? permissionId = null)
    {
        var actor = new SysUser { Username = "cierre-cancelacion", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator };
        var person = existingPerson ?? new Person { EmployeeNumber = "CIERRE", FirstName = "Persona", LastName = "Cierre" };
        if (existingPerson is null) { db.Add(person); await db.SaveChangesAsync(); }
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = owner,
            EntityId = person.Id, Status = ExecutionQueueStatuses.Completed, FinishedAt = DateTimeOffset.UtcNow };
        var query = new AccessRemediationTask { TaskNumber = "CONSULTA-CIERRE", PersonId = person.Id,
            RemediationType = "GovernedApplicationConnectorAccountRecipientSynchronization", Status = AccessRemediationStatuses.Failed,
            IsDryRunOnly = false, ResultSummary = "{\"externalMutationStarted\":false}" };
        var task = new AccessRemediationTask { TaskNumber = "ACCESO-CIERRE", PersonId = person.Id, TechnicalPermissionId = permissionId ?? 200,
            RemediationType = revoke ? "GovernedPermissionRevoke" : "GovernedPermissionGrant",
            Status = AccessRemediationStatuses.Failed, IsAutomatic = true, IsDryRunOnly = false };
        db.AddRange(actor, role, root, query, task);
        db.AddInitialRoleGrants(role);
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = actor.Id, SysRoleId = role.Id });
        task.ResultSummary = legacy ? JsonSerializer.Serialize(new { failureCode = AccessRemediationFailureCodes.ObservationFailed,
            phase = "AntesDePlataforma", externalMutationStarted = false, synchronizationTaskIds = new[] { query.PublicId } })
            : JsonSerializer.Serialize(new { externalMutationStarted = false, retryEvidence = new AccessRetryEvidence(1, false, false, false, null) });
        var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution, EntityType = nameof(AccessRemediationTask),
            EntityId = task.Id, ParentExecutionQueueItemId = root.Id, Status = ExecutionQueueStatuses.Failed,
            FinishedAt = DateTimeOffset.UtcNow, ResultJson = task.ResultSummary, ErrorMessage = "Barrera sin efectos" };
        db.AddRange(child, new AccessRemediationTaskOrigin { AccessRemediationTaskId = task.Id, ExecutionQueueItemId = root.Id },
            new AccessRemediationTaskOrigin { AccessRemediationTaskId = query.Id, ExecutionQueueItemId = root.Id });
        await db.SaveChangesAsync();
        db.Add(new ExecutionQueueItemResource { ExecutionQueueItemId = child.Id, ResourceKey = "account:300" });
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db, new TaskReferenceActor(actor), PartialUpdateSqlFixture.Audit(db));
        var before = (await queue.GetByInternalIdAsync(root.Id))!;
        await queue.CloseAdministrativeAsync(root.PublicId,
            new(before.RowVersion, before.AdministrativeClosureScopeVersion, "Fallos revisados", true));
        if (oldFormat)
        {
            // Formato anterior: sólo guardaba la huella exacta, sin la equivalencia terminal S2.
            var snapshots = await GovernedOperationSummaryQuery.ForTasksAsync(db, [root.Id, child.Id], false, default);
            foreach (var snapshot in snapshots)
            {
                var row = snapshot.Task.Id == root.Id ? root : child;
                var suffix = row.Id == root.Id ? $"{root.Id}:" + AdministrativeClosureMetadata.StateVersion(child) : "";
                var oldScope = AdministrativeClosureMetadata.Hash(snapshot.ResultVersion + "|" + AdministrativeClosureMetadata.StateVersion(row) + "|" + suffix);
                var json = JsonNode.Parse(row.ResultJson)!.AsObject();
                json[AdministrativeClosureMetadata.PropertyName] = JsonSerializer.SerializeToNode(new[] {
                    snapshot.Summary.AdministrativeClosure! with { ScopeVersion = oldScope } }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                row.ResultJson = json.ToJsonString();
            }
            await db.SaveChangesAsync();
        }
        Assert.NotNull((await queue.GetByInternalIdAsync(root.Id))!.AdministrativeClosure);
        return (queue, root, child, task);
    }
}
