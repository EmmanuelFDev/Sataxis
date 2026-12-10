using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using System.Text.Json;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using SATAxis.Api.Controllers;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationObservationTests
{
    [Theory]
    [InlineData(null, 1, true)]
    [InlineData(1, 1, true)]
    [InlineData(2, 1, false)]
    [InlineData(null, 2, false)]
    public async Task ObservationAllowsSharedResourcesOnlyOnTheOriginalConnection(int? applicationId, int connectionId, bool allowed)
    {
        await using var db = await CreateDatabaseAsync();
        var resource = await db.TechnicalAccessResources.SingleAsync();
        resource.BusinessApplicationId = applicationId;
        resource.TechnicalConnectionId = connectionId;
        await db.SaveChangesAsync();
        var original = await db.ExecutionQueueItems.SingleAsync();
        if (allowed)
        {
            var observation = await CreateService(db).QueueForExecutionAsync(original.PublicId, "Consultar el recurso compartido original");
            Assert.Equal(ExecutionQueueTypes.AccessRemediationObservation, observation!.JobType);
            await AssertHistoryAsync(db);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(db).QueueForExecutionAsync(original.PublicId, "Consulta fuera de alcance"));
            Assert.Single(await db.ExecutionQueueItems.ToListAsync());
        }
    }

    [Theory]
    [InlineData("Verified")]
    [InlineData("Failed")]
    public async Task WorkerRoutesObservationSeparatelyAndPreservesItsFailureResult(string status)
    {
        await using var db = await CreateDatabaseAsync();
        var task = await db.AccessRemediationTasks.SingleAsync();
        var queued = (await CreateService(db).QueueAsync(task.PublicId, "Consulta"))!;
        var executor = new ObservationExecutor(new(task.PublicId, DateTimeOffset.UtcNow, status, "Resultado de consulta", []));
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, observation: executor);
        Assert.True(handler.CanHandle(ExecutionQueueTypes.AccessRemediationObservation));
        var context = new ExecutionQueueJobContext(queued with { Status = "Running", LockedByWorkerName = "worker" },
            QueuePayload.Parse(queued.PayloadJson), new PassiveRuntime());
        if (status == "Verified") Assert.IsType<AccessRemediationObservationResult>(await handler.HandleAsync(context, default));
        else
        {
            var error = await Assert.ThrowsAsync<SataxisExecutionException>(() => handler.HandleAsync(context, default));
            Assert.Equal("ACCESS_REMEDIATION_OBSERVATION_FAILED", error.ErrorCode);
            Assert.Contains("ObservationOnly", error.ResultJson);
            Assert.False(error.Retryable);
        }
        Assert.Equal(queued.Id, executor.ExecutionId);
        await AssertHistoryAsync(db);
    }

    [Fact]
    public void PublicEndpointsRequireOperationalAuthorizationAndAcceptOnlyAReason()
    {
        foreach (var controller in new[] { typeof(AccessRemediationTasksController), typeof(ExecutionQueueController) })
        {
            var method = controller.GetMethod("Observe")!;
            Assert.Equal("{id}/observe", method.GetCustomAttribute<HttpPostAttribute>()!.Template);
            var authorization = method.GetCustomAttribute<ResourcePermissionAttribute>()!;
            var requirement = Assert.IsType<ResourcePermissionRequirement>(Assert.Single(authorization.GetRequirements()));
            var expected = controller == typeof(ExecutionQueueController) ? WorkerPermissions.Observe : AccessOperationPermissions.Execute;
            Assert.Equal([expected], requirement.AnyOf);
            Assert.NotNull(method.GetParameters().Single(x => x.ParameterType == typeof(IAccessRemediationObservationService)).GetCustomAttribute<FromServicesAttribute>());
        }
        Assert.Equal(new[] { "Comment" }, typeof(ObserveAccessRemediationRequest).GetProperties().Select(x => x.Name).ToArray());
    }

    [Fact]
    public async Task ConsultationHasItsOwnJobAndDoesNotRewriteHistoryOrDuplicateActiveWork()
    {
        await using var db = await CreateDatabaseAsync();
        var task = await db.AccessRemediationTasks.SingleAsync();
        var original = await db.ExecutionQueueItems.SingleAsync();
        var service = CreateService(db);
        var consultation = (await service.QueueForExecutionAsync(original.PublicId, "Comprobar efecto desconocido"))!;
        Assert.Equal(ExecutionQueueTypes.AccessRemediationObservation, consultation.JobType);
        Assert.Equal(ExecutionQueueNames.IamAccess, consultation.QueueName);
        Assert.Equal(original.CorrelationId, consultation.CorrelationId);
        Assert.Equal(original.Id, (await db.ExecutionQueueItems.FindAsync(consultation.Id))!.ParentExecutionQueueItemId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.QueueAsync(task.PublicId, "Segunda consulta"));
        await AssertHistoryAsync(db);
        var rows = new AccessRemediationTaskService(db, new NullAuditWriter(), null!, null!, new ExecutionQueueService(db));
        var row = (await rows.GetOperationalAsync(task.PublicId))!;
        Assert.Equal(original.PublicId, row.ExecutionQueueItemId);
        Assert.Equal(consultation.PublicId, row.Observation!.ExecutionQueueItemId);
        Assert.NotNull(row.RetryBlockReason);
    }

    [Theory]
    [InlineData("Verified", false, false)]
    [InlineData("Running", false, false)]
    [InlineData("Failed", true, false)]
    [InlineData("Failed", false, true)]
    public async Task InvalidOriginalTargetIsRejectedWithoutQueueing(string status, bool dryRun, bool ambiguous)
    {
        await using var db = await CreateDatabaseAsync();
        var task = await db.AccessRemediationTasks.SingleAsync();
        task.Status = status; task.IsDryRunOnly = dryRun;
        if (ambiguous) task.TechnicalRoleId = 2;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(db).QueueAsync(task.PublicId, "Consulta"));
        Assert.Single(await db.ExecutionQueueItems.ToListAsync());
    }

    [Fact]
    public async Task AChangedExternalIdentityCannotRetargetAQueuedConsultation()
    {
        await using var db = await CreateDatabaseAsync();
        var task = await db.AccessRemediationTasks.SingleAsync();
        var queued = (await CreateService(db).QueueAsync(task.PublicId, "Consulta"))!;
        var item = (await db.ExecutionQueueItems.FindAsync(queued.Id))!;
        item.Status = ExecutionQueueStatuses.Running; item.LockedByWorkerName = "worker";
        (await db.AccountTechnicalConnections.SingleAsync()).ExternalAccountId = "OTRA-IDENTIDAD";
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new AccessImpactService(db, null!, null!, null!).ObserveAsync(item.Id, "worker"));
        Assert.Contains("cambiaron", error.Message);
        await AssertHistoryAsync(db);
    }

    [Fact]
    public async Task ATechnicalCorrectionDoesNotInvalidateAQueuedConsultation()
    {
        await using var db = await CreateDatabaseAsync();
        var task = await db.AccessRemediationTasks.SingleAsync();
        var before = await AccessRemediationObservationTarget.FingerprintAsync(db, task, default);
        var queued = (await CreateService(db).QueueAsync(task.PublicId, "Consultar después de corregir la configuración"))!;
        var connector = await db.Connectors.SingleAsync();
        connector.OperationalConfigurationJson = "{\"lookupByNameCommandTemplate\":\"consulta corregida\"}";
        connector.TechnicalConnection.ConfigurationJson = "{\"server\":\"dirección corregida\"}";
        await db.SaveChangesAsync();
        Assert.Equal(before, await AccessRemediationObservationTarget.FingerprintAsync(db, task, default));
        var item = (await db.ExecutionQueueItems.FindAsync(queued.Id))!;
        item.Status = "Running"; item.LockedByWorkerName = "worker";
        await db.SaveChangesAsync();
        // El fixture no tiene lector productivo: puede fallar la consulta, pero no por cambiar su objetivo.
        var result = await new AccessImpactService(db, null!, null!, null!).ObserveAsync(item.Id, "worker");
        Assert.Equal("Failed", result.Status);
        Assert.Contains("no confirmó presencia ni ausencia", result.Message);
        await AssertHistoryAsync(db);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompletingOrFailingAConsultationKeepsOriginalFailure(bool success)
    {
        await using var db = await CreateDatabaseAsync();
        var task = await db.AccessRemediationTasks.SingleAsync();
        var queued = (await CreateService(db).QueueAsync(task.PublicId, "Consulta"))!;
        var item = (await db.ExecutionQueueItems.FindAsync(queued.Id))!;
        item.Status = ExecutionQueueStatuses.Running; item.LockedByWorkerName = "worker";
        item.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync();
        await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(item.Id, "worker",
            new CompleteExecutionQueueItemRequest(success, ResultJson: "{\"mode\":\"ObservationOnly\"}", ErrorMessage: success ? "" : "Falló la consulta", Retryable: false));
        await AssertHistoryAsync(db);
    }

    [Fact]
    public async Task MissingProductiveQueryIsNotReportedAsConfirmedAbsence()
    {
        await using var db = await CreateDatabaseAsync();
        var task = await db.AccessRemediationTasks.SingleAsync();
        var queued = (await CreateService(db).QueueAsync(task.PublicId, "Consulta"))!;
        var item = (await db.ExecutionQueueItems.FindAsync(queued.Id))!;
        item.Status = ExecutionQueueStatuses.Running; item.LockedByWorkerName = "worker";
        await db.SaveChangesAsync();
        var result = await new AccessImpactService(db, null!, null!, null!).ObserveAsync(item.Id, "worker");
        Assert.Equal("Failed", result.Status);
        Assert.Equal("ObservationOnly", result.Mode);
        Assert.False(Assert.Single(result.Operations).Verified);
        Assert.False(Assert.Single(result.Operations).Executed);
        Assert.Contains("no confirmó presencia ni ausencia", result.Message);
        await AssertHistoryAsync(db);
    }

    [Fact]
    public async Task ObservationExecutorRejectsMutationJobsEvenWhenWorkerOwnsThem()
    {
        await using var db = await CreateDatabaseAsync();
        var item = await db.ExecutionQueueItems.SingleAsync();
        item.Status = ExecutionQueueStatuses.Running; item.LockedByWorkerName = "worker";
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ExecutionQueueLeaseLostException>(() => new AccessImpactService(db, null!, null!, null!).ObserveAsync(item.Id, "worker"));
    }

    private static AccessRemediationObservationService CreateService(SataxisDbContext db)
        => new(db, new ExecutionQueueService(db), new NullAuditWriter());

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ConsultationAndMutationUsingTheSameExternalIdentityCannotRunTogether(bool observationFirst, bool uncertain)
    {
        await using var db = await CreateDatabaseAsync();
        var original = await db.ExecutionQueueItems.SingleAsync();
        // Para probar ambos órdenes sin un tercer titular, el fallo previo debe acreditar que no hubo envío.
        if (!uncertain)
        {
            original.ResultJson = """{"externalMutationStarted":false}""";
            await db.SaveChangesAsync();
        }
        var task = await db.AccessRemediationTasks.SingleAsync();
        var queued = (await CreateService(db).QueueAsync(task.PublicId, "Consulta"))!;
        var mutationTask = new AccessRemediationTask { TaskNumber = "CAMBIO-NUEVO", Status = "PendingExecution",
            AccountId = task.AccountId, ConnectorId = task.ConnectorId, AccountTechnicalConnectionId = task.AccountTechnicalConnectionId,
            TechnicalPermissionId = task.TechnicalPermissionId };
        db.AccessRemediationTasks.Add(mutationTask);
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        var mutation = await queue.EnqueueAsync(new EnqueueExecutionRequest(ExecutionQueueTypes.AccessRemediationExecution,
            Priority: "Critical", PriorityWeight: 999, EntityType: nameof(AccessRemediationTask), InternalEntityId: mutationTask.Id));
        var observationItem = (await db.ExecutionQueueItems.FindAsync(queued.Id))!;
        if (!observationFirst) { observationItem.AvailableAt = DateTimeOffset.UtcNow.AddHours(1); await db.SaveChangesAsync(); }
        var first = await queue.ClaimNextAsync("first-worker", TimeSpan.FromMinutes(10));
        if (uncertain)
        {
            Assert.Null(first);
            var blocked = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == mutation.Id);
            Assert.Equal(original.Id, blocked.WaitingForExecutionQueueItemId);
            Assert.Equal(0, blocked.Attempts);
            observationItem.AvailableAt = DateTimeOffset.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
            var observation = await queue.ClaimNextAsync("observer", TimeSpan.FromMinutes(10));
            Assert.Equal(queued.Id, observation?.Id);
            Assert.Null(await queue.ClaimNextAsync("second-worker", TimeSpan.FromMinutes(10)));
            Assert.Equal(0, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == mutation.Id)).Attempts);
            return;
        }
        Assert.NotNull(first);
        Assert.Equal(observationFirst ? queued.Id : mutation.Id, first.Id);
        observationItem.AvailableAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        Assert.Null(await queue.ClaimNextAsync("second-worker", TimeSpan.FromMinutes(10)));
        var waiting = (await db.ExecutionQueueItems.FindAsync(observationFirst ? mutation.Id : queued.Id))!;
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(first.Id, waiting.WaitingForExecutionQueueItemId);
    }

    [Fact]
    public async Task AChangedResourceCannotRetargetAQueuedConsultation()
    {
        await using var db = await CreateDatabaseAsync();
        var task = await db.AccessRemediationTasks.SingleAsync();
        var queued = (await CreateService(db).QueueAsync(task.PublicId, "Consulta"))!;
        var item = (await db.ExecutionQueueItems.FindAsync(queued.Id))!;
        item.Status = "Running"; item.LockedByWorkerName = "worker";
        (await db.TechnicalAccessResources.SingleAsync()).ExternalReference = "otro-recurso";
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new AccessImpactService(db, null!, null!, null!).ObserveAsync(item.Id, "worker"));
        Assert.Contains("cambiaron", error.Message);
        await AssertHistoryAsync(db);
    }

    [Fact]
    public async Task InactiveOrDeletedRecipientAndUnverifiedIdentityCannotBeQueried()
    {
        await using var db = await CreateDatabaseAsync();
        var task = await db.AccessRemediationTasks.SingleAsync();
        var recipient = await db.ApplicationConnectorAccountRecipients.SingleAsync();
        recipient.Status = "Inactive";
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(db).QueueAsync(task.PublicId, "Consulta"));
        recipient.Status = "Active"; recipient.IsDeleted = true;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(db).QueueAsync(task.PublicId, "Consulta"));
        recipient.IsDeleted = false; // Sólo fixture: reconstruye el caso, no es una operación de producto.
        (await db.AccountTechnicalConnections.SingleAsync()).ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(db).QueueAsync(task.PublicId, "Consulta"));
        Assert.Single(await db.ExecutionQueueItems.ToListAsync());
    }

    [Fact]
    public async Task QueueRowsExposeWhetherTheFailedOperationCanBeObserved()
    {
        await using var db = await CreateDatabaseAsync();
        var service = new ExecutionQueueService(db);
        var request = new PagedRequest(1, 20, null, null, null);

        var eligible = Assert.Single((await service.ListAsync(request)).Items);
        Assert.Null(eligible.ObserveBlockReason);

        (await db.AccountTechnicalConnections.SingleAsync()).ResolutionStatus =
            AccountTechnicalConnectionResolutionStatuses.PendingResolution;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var blocked = Assert.Single((await service.ListAsync(request)).Items);
        Assert.Contains("identidad externa debe estar verificada", blocked.ObserveBlockReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OperationalRowsExposePackagePreflightBeforeOfferingExecution()
    {
        await using var db = await CreateDatabaseAsync();
        var task = await db.AccessRemediationTasks.SingleAsync();
        task.Status = AccessRemediationStatuses.PendingExecution;
        task.IsAutomatic = true;
        task.RemediationType = "GovernedPermissionGrant";
        var root = new TechnicalRole
        {
            Id = 2,
            Code = "CONTENEDOR",
            Name = "Contenedor lógico",
            Status = "Active",
            MaterializationMode = TechnicalRoleMaterializationModes.LogicalContainer
        };
        task.EffectiveOperationSnapshotJson = JsonSerializer.Serialize(new
        {
            RoleResolution = new { RequestedRoleIds = new[] { root.Id } }
        });
        db.Add(root);
        db.Add(new TechnicalRolePermission { TechnicalRoleId = root.Id, TechnicalPermissionId = 1 });
        var recipient = await db.ApplicationConnectorAccountRecipients.SingleAsync();
        recipient.IsDeleted = true;
        recipient.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new AccessRemediationTaskService(db, new NullAuditWriter(), null!, null!, new ExecutionQueueService(db));
        var row = (await service.GetOperationalAsync(task.PublicId))!;

        Assert.Contains("Cuenta receptora", row.QueueBlockReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BulkObservationErrorIdentifiesThePublicJobId()
    {
        await using var db = await CreateDatabaseAsync();
        var original = await db.ExecutionQueueItems.SingleAsync();
        (await db.AccountTechnicalConnections.SingleAsync()).ResolutionStatus =
            AccountTechnicalConnectionResolutionStatuses.PendingResolution;
        await db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateService(db).QueueForExecutionsAsync([original.PublicId], "Consultar estado externo"));

        Assert.Contains($"ID público: {original.PublicId}", error.Message, StringComparison.Ordinal);
        Assert.Contains("identidad externa debe estar verificada", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task AssertHistoryAsync(SataxisDbContext db)
    {
        db.ChangeTracker.Clear();
        var task = Assert.Single(await db.AccessRemediationTasks.ToListAsync());
        Assert.Equal("Failed", task.Status);
        Assert.Equal("Error histórico", task.ErrorMessage);
        Assert.Equal("{}", task.ResultSummary);
        Assert.Null(task.VerifiedAt);
        var original = await db.ExecutionQueueItems.SingleAsync(x => x.JobType == ExecutionQueueTypes.AccessRemediationExecution);
        Assert.Equal("Failed", original.Status);
        Assert.Equal("Error original", original.ErrorMessage);
        Assert.Equal(2, original.Attempts);
        Assert.Equal(DateTimeOffset.Parse("2026-09-01T12:00:00Z"), original.FinishedAt);
    }

    private static async Task<SataxisDbContext> CreateDatabaseAsync(bool includeOriginalExecution = true)
    {
        var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("observation-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        db.AddRange(new TechnicalPlatform { Id = 1, Code = "PLT", Name = "Plataforma" },
            new TechnicalConnection { Id = 1, Code = "CON", Name = "Conexión", TechnicalPlatformId = 1 },
            new Connector { Id = 1, Code = "C", Name = "Conector", TechnicalConnectionId = 1, Status = "Active" },
            new BusinessApplication { Id = 1, Code = "APP", Name = "Aplicación" },
            new TechnicalAccessResource { Id = 1, Code = "RES", TechnicalConnectionId = 1, BusinessApplicationId = 1,
                ExternalReference = "recurso-externo" },
            new TechnicalPermission { Id = 1, Code = "PERM", Name = "Permiso", BusinessApplicationId = 1, ConnectorId = 1,
                TechnicalAccessResourceId = 1, Status = "Active" },
            new Person { Id = 1, EmployeeNumber = "PERSONA", FirstName = "Persona", LastName = "Prueba" },
            new Account { Id = 1, PersonId = 1, TechnicalPlatformId = 1, Username = "cuenta", NormalizedUsername = "CUENTA" },
            new BusinessApplicationConnector { Id = 1, BusinessApplicationId = 1, ConnectorId = 1 },
            new AccountTechnicalConnection { ConnectorId = 1, Id = 1, AccountId = 1, TechnicalConnectionId = 1, ExternalAccountId = "IDENTIDAD",
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified },
            new ApplicationConnectorAccountRecipient { Id = 1, PersonId = 1, AccountTechnicalConnectionId = 1, BusinessApplicationConnectorId = 1 },
            new AccessRemediationTask { Id = 1, TaskNumber = "FALLO", Status = "Failed", ErrorMessage = "Error histórico", ResultSummary = "{}",
                IsDryRunOnly = false, PersonId = 1, AccountId = 1, AccountTechnicalConnectionId = 1, ConnectorId = 1,
                BusinessApplicationId = 1, ApplicationConnectorAccountRecipientId = 1, TechnicalPermissionId = 1 });
        if (includeOriginalExecution)
            db.Add(new ExecutionQueueItem { Id = 1, JobType = ExecutionQueueTypes.AccessRemediationExecution, EntityType = nameof(AccessRemediationTask),
                EntityId = 1, Status = "Failed", ErrorMessage = "Error original", Attempts = 2,
                FinishedAt = DateTimeOffset.Parse("2026-09-01T12:00:00Z"), CorrelationId = "correlación-original" });
        await db.SaveChangesAsync();
        return db;
    }

    private sealed class NullAuditWriter : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => Task.CompletedTask;
    }

    private sealed class ObservationExecutor(AccessRemediationObservationResult result) : IAccessRemediationObservationExecutor
    {
        public long ExecutionId { get; private set; }
        public Task<AccessRemediationObservationResult> ObserveAsync(long executionId, string workerName, CancellationToken cancellationToken = default)
        { ExecutionId = executionId; return Task.FromResult(result); }
    }

    private sealed class PassiveRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken,
            string? checkpointToken = null) => Task.CompletedTask;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
