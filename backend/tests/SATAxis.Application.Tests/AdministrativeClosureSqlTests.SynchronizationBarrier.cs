using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AdministrativeClosureSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Legacy", true)]
    [InlineData("Typed", true)]
    [InlineData("Unknown", false)]
    [InlineData("EarlierMutation", false)]
    [InlineData("ForeignConsultation", false)]
    [InlineData("ShadowedConsultation", false)]
    public async Task SynchronizationFollowUpIncludesDetachedRetriesAndKeepsHistoryAndReservations(string mode, bool allowed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "SEGUIMIENTO", FirstName = "Persona", LastName = "Prueba" };
        var other = new Person { EmployeeNumber = "OTRO-SEGUIMIENTO", FirstName = "Otra", LastName = "Persona" };
        db.AddRange(person, other); await db.SaveChangesAsync();
        var graph = await AssignedCatalogEvent194Sql.SeedAccessAsync(db, person, other);
        var actor = new SysUser { Username = "seguimiento-admin" }; var role = new SysRole { Code = SysRoleCodes.IamAdministrator };
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = nameof(Person),
            EntityId = person.Id, EntitySequence = 1, Status = ExecutionQueueStatuses.Completed, FinishedAt = DateTimeOffset.UtcNow,
            WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode };
        var account = await db.Accounts.SingleAsync(row => row.PersonId == person.Id);
        var query = new AccessRemediationTask { TaskNumber = "CONSULTA-SEGUIMIENTO", PersonId = person.Id,
            RemediationType = "GovernedApplicationConnectorAccountRecipientSynchronization", Status = AccessRemediationStatuses.Failed,
            IsDryRunOnly = false, IsAutomatic = true };
        var grant = new AccessRemediationTask { TaskNumber = "ACCESO-SEGUIMIENTO", PersonId = person.Id, AccountId = account.Id,
            BusinessApplicationId = graph.Shared.BusinessApplicationId, ConnectorId = graph.Shared.ConnectorId,
            TechnicalPermissionId = graph.Shared.Id, RemediationType = "GovernedPermissionGrant", Status = AccessRemediationStatuses.Failed,
            IsAutomatic = true, IsDryRunOnly = false };
        db.AddRange(actor, role, root, query, grant); await db.SaveChangesAsync();
        db.AddInitialRoleGrants(role);
        db.Add(new SysUserRole { SysUserId = actor.Id, SysRoleId = role.Id });
        root.ResultJson = OperationalRecoveryMetadata.Record("{}", new(1, root.PublicId, actor.PublicId, DateTimeOffset.UtcNow,
            "Paquete revisado sin modificaciones externas", root.Status, true));
        var recordedConsultation = mode == "ForeignConsultation" ? Guid.NewGuid() : query.PublicId;
        if (mode == "ShadowedConsultation")
        {
            root.RequestSource = ApplicationConnectorAccountRecipientAccessService.ExplicitSynchronizationSource;
            var olderOrigin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
                EntityType = nameof(Person), EntityId = person.Id, Status = ExecutionQueueStatuses.Completed };
            var olderConsultation = new AccessRemediationTask { TaskNumber = "CONSULTA-ANTERIOR", PersonId = person.Id,
                RemediationType = query.RemediationType, Status = AccessRemediationStatuses.Verified };
            db.AddRange(olderOrigin, olderConsultation);
            await db.SaveChangesAsync();
            db.AddRange(
                new AccessRemediationTaskOrigin { AccessRemediationTaskId = olderConsultation.Id, ExecutionQueueItemId = olderOrigin.Id },
                new AccessRemediationTaskOrigin { AccessRemediationTaskId = grant.Id, ExecutionQueueItemId = olderOrigin.Id });
            recordedConsultation = olderConsultation.PublicId;
        }
        var noEffects = JsonSerializer.Serialize(new { externalMutationStarted = false, retryEvidence = new AccessRetryEvidence(1, false, false, false, null) });
        var barrier = JsonSerializer.Serialize(new { failureCode = mode == "Unknown" ? "DESCONOCIDO" : AccessRemediationFailureCodes.ObservationFailed,
            phase = "AntesDePlataforma", externalMutationStarted = false,
            synchronizationTaskIds = new[] { recordedConsultation } });
        if (mode == "Typed") barrier = noEffects;
        grant.ResultSummary = barrier; query.ResultSummary = noEffects;
        var initialQuery = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = query.Id, ParentExecutionQueueItemId = root.Id,
            Status = ExecutionQueueStatuses.Failed, Attempts = 1, ResultJson = noEffects, FinishedAt = DateTimeOffset.UtcNow };
        var detachedRetry = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = query.Id, Status = ExecutionQueueStatuses.Failed,
            Attempts = 1, ResultJson = noEffects, FinishedAt = DateTimeOffset.UtcNow };
        var failed = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = grant.Id, ParentExecutionQueueItemId = root.Id,
            Status = ExecutionQueueStatuses.Failed, ResultJson = barrier, ErrorMessage = "Consultas sin completar", FinishedAt = DateTimeOffset.UtcNow };
        db.AddRange(initialQuery, detachedRetry, failed,
            new AccessRemediationTaskOrigin { AccessRemediationTaskId = query.Id, ExecutionQueueItemId = root.Id },
            new AccessRemediationTaskOrigin { AccessRemediationTaskId = grant.Id, ExecutionQueueItemId = root.Id });
        await db.SaveChangesAsync();
        var reservation = new ExecutionQueueItemResource { ExecutionQueueItemId = failed.Id, ResourceKey = "account:" + account.Id };
        db.Add(reservation);
        if (mode == "EarlierMutation") db.Add(new AutomatedRemediationRun { AccessRemediationTaskId = grant.Id,
            IsDryRun = false, Status = AccessRemediationStatuses.Failed, ResultJson = "{\"externalMutationStarted\":true}" });
        await db.SaveChangesAsync();
        var reservationVersion = reservation.RowVersion.ToArray(); var taskVersion = grant.RowVersion.ToArray();
        var queue = new ExecutionQueueService(db, new Actor(actor.PublicId), PartialUpdateSqlFixture.Audit(db));
        var before = (await queue.GetAsync(root.PublicId))!;
        Assert.Equal(3, before.ChildSummary!.Total);
        var blocked = (await queue.GetAsync(failed.PublicId))!;
        Assert.False(blocked.ActionCapabilities!.CanRetry.Allowed);
        Assert.Equal(query.PublicId, Assert.Single(blocked.SynchronizationPrerequisites).TaskId);
        var plan = (await queue.GetDescendantRetryPlanAsync(root.PublicId))!;
        Assert.DoesNotContain(plan.Targets, target => target.Id == failed.PublicId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryAsync(failed.PublicId, "No repetir con consultas fallidas"));
        var taskService = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, new Actor(actor.PublicId), queue);
        await Assert.ThrowsAsync<InvalidOperationException>(() => taskService.QueueAsync(grant.PublicId, new("Consultas sin resolver")));
        Assert.Equal(allowed, before.ActionCapabilities!.CanCloseAdministrative.Allowed);
        Assert.True(before.ActionCapabilities.CanCloseAdministrative.Visible);
        var request = new CloseAdministrativeRequest(before.RowVersion, before.AdministrativeClosureScopeVersion, "Seguimiento revisado", true);
        if (!allowed)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => queue.CloseAdministrativeAsync(root.PublicId, request));
            return;
        }
        Assert.NotNull((await queue.CloseAdministrativeAsync(root.PublicId, request))!.AdministrativeClosure);
        db.ChangeTracker.Clear();
        Assert.Equal(3, (await queue.GetAsync(root.PublicId))!.AdministrativeClosure!.FailedJobs);
        Assert.NotNull((await queue.GetAsync(detachedRetry.PublicId))!.AdministrativeClosure);
        Assert.NotNull((await taskService.GetOperationalAsync(grant.PublicId))!.AdministrativeClosure);
        Assert.Empty((await TaskPendingOperationSummaryQuery.ModelAsync(db, [root.Id], default))[root.Id]);
        foreach (var (type, id) in new[] { (nameof(Person), person.Id), (nameof(Account), account.Id),
                     (nameof(BusinessApplication), graph.Shared.BusinessApplicationId), (nameof(TechnicalPermission), graph.Shared.Id),
                     (nameof(AccessRemediationTask), grant.Id) })
            Assert.Empty(await IndependentAccessOperationSummaryQuery.LoadAsync(db, type,
                new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> { [id] = [] }, default));
        Assert.Equal(taskVersion, (await db.AccessRemediationTasks.SingleAsync(row => row.Id == grant.Id)).RowVersion);
        var retained = await db.ExecutionQueueItemResources.IgnoreQueryFilters().SingleAsync(row => row.Id == reservation.Id);
        Assert.False(retained.IsDeleted); Assert.Equal(reservationVersion, retained.RowVersion);
        Assert.Equal(barrier, JsonDocument.Parse((await db.ExecutionQueueItemLogs.SingleAsync(row => row.ExecutionQueueItemId == failed.Id
                && row.Message == "Seguimiento cerrado administrativamente. Se conservan el fallo y la evidencia; no se repitieron accesos.")).DetailsJson)
            .RootElement.GetProperty("ResultBeforeClosure").GetString());
        var replay = (await taskService.QueueAsync(query.PublicId, new("Reintento autorizado de la consulta")))!;
        Assert.Equal(root.Id, (await db.ExecutionQueueItems.SingleAsync(row => row.PublicId == replay.PublicId)).ParentExecutionQueueItemId);
        db.ChangeTracker.Clear();
        Assert.Null((await queue.GetAsync(root.PublicId))!.AdministrativeClosure);
        Assert.NotEmpty((await TaskPendingOperationSummaryQuery.ModelAsync(db, [root.Id], default))[root.Id]);
    }
}
