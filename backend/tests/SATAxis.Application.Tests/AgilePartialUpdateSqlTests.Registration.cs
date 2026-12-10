using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Agile;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    private readonly ITestOutputHelper _registrationOutput;
    public AgilePartialUpdateSqlTests(ITestOutputHelper registrationOutput) => _registrationOutput = registrationOutput;

    public static IEnumerable<object[]> RegistrationOperations()
    {
        foreach (var kind in new[] { "Tribe", "Squad", "Chapter", "Guild", "Role", "Configuration", "Assignment" })
            foreach (var remove in new[] { false, true })
                foreach (var pending in new[] { false, true }) yield return [kind, remove, pending];
    }

    public static IEnumerable<object[]> RegistrationKinds() =>
        new[] { "Tribe", "Squad", "Chapter", "Guild", "Role", "Configuration", "Assignment" }.Select(kind => new object[] { kind });

    [LiveSqlServerTheory, MemberData(nameof(RegistrationOperations)), Trait("Category", "LiveConnector")]
    public async Task AgileRegistrationKeepsPendingGuardsAndWorkerProgressBeforeCommit(string kind, bool remove, bool pending)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var seed = await RegistrationSeedAsync(fixture, seeds, kind, remove);
        long queueId;
        await using (var prepare = fixture.CreateContext())
        {
            var queue = new ExecutionQueueItem
            {
                QueueName = ExecutionQueueNames.IamAccess, JobType = kind == "Role" ? ExecutionQueueTypes.AgileRoleModelApplication
                    : kind == "Assignment" ? ExecutionQueueTypes.FormalOrganizationLifecycle : ExecutionQueueTypes.AgileStructureModelApplication,
                EntityType = pending ? RegistrationEntityType(kind) : "PruebaProgresoWorker",
                EntityId = pending ? seed.Id : null, Status = ExecutionQueueStatuses.Running,
                OperationType = ExecutionOperationTypes.UpdateAttributes, LockedByWorkerName = "worker-prueba",
                LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10), Attempts = 1, PayloadJson = "{}", ResultJson = "{}"
            };
            prepare.Add(queue); await prepare.SaveChangesAsync(); queueId = queue.Id;
            if (pending && kind == "Configuration")
                (await prepare.AgileStructureRoleConfigurations.SingleAsync()).ExecutionQueueItemId = queueId;
            if (pending && kind == "Assignment")
                (await prepare.PersonAgileRoleAssignments.SingleAsync()).ExecutionQueueItemId = queueId;
            await prepare.SaveChangesAsync();
        }
        var operation = await RegistrationOperationAsync(fixture, seed, remove);
        byte[] originalVersion;
        await using (var initial = fixture.CreateContext()) originalVersion = await RegistrationVersionAsync(initial, seed);
        await using var db = fixture.CreateContext(); var elapsed = Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            if (pending && !(kind == "Assignment" && !remove))
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => operation(Service(db), ct));
                Assert.True(error.Message.Contains("tarea", StringComparison.OrdinalIgnoreCase)
                    || error.Message.Contains("pendiente", StringComparison.OrdinalIgnoreCase), error.Message);
            }
            else Assert.Equal(!pending, await operation(Service(db), ct));
            await using var progressDb = fixture.CreateContext(); progressDb.Database.SetCommandTimeout(5);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var queue = new ExecutionQueueService(progressDb);
            await queue.HeartbeatByInternalIdAsync(queueId, "worker-prueba", TimeSpan.FromMinutes(5), timeout.Token);
            Assert.NotNull(await queue.UpdateOwnedProgressByInternalIdAsync(queueId, "worker-prueba", TimeSpan.FromMinutes(5),
                new(47, 0, 1, "Registro Agile todavía sin commit", "registro"), timeout.Token));
            return true;
        }, isolationLevel: IsolationLevel.Serializable);
        _registrationOutput.WriteLine($"Registro {kind}, retirar={remove}, pendiente={pending}: heartbeat/progreso antes del commit en {elapsed.ElapsedMilliseconds} ms.");
        await using var verify = fixture.CreateContext();
        Assert.Equal(47, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == queueId)).ProgressPercent);
        Assert.Equal(pending ? 1 : 2, await verify.ExecutionQueueItems.CountAsync());
        if (pending)
        {
            Assert.Equal(originalVersion, await RegistrationVersionAsync(verify, seed));
            Assert.Empty(await verify.AccessChangeEntitySnapshots.ToArrayAsync());
        }
    }

    [LiveSqlServerTheory, MemberData(nameof(RegistrationKinds)), Trait("Category", "LiveConnector")]
    public async Task AgileConcurrentCommandsReadTheModelOnlyAfterRegistrationAndCreateOneProposal(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var seed = await RegistrationSeedAsync(fixture, seeds, kind, false);
        var operation = await RegistrationOperationAsync(fixture, seed, false);
        var firstProbe = new RegistrationProbe(); var secondProbe = new RegistrationProbe();
        await using var first = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(firstProbe).Options);
        await using var second = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(secondProbe).Options);
        await using var holder = fixture.CreateContext();
        Task<bool>? firstRequest = null, secondRequest = null;
        try
        {
            await SataxisEfTransaction.ExecuteAsync(holder, async ct =>
            {
                await holder.Database.ExecuteSqlRawAsync("""
DECLARE @result int;
EXEC @result = sys.sp_getapplock @Resource=N'SATAxis.ExecutionQueue.ModelRegistration', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=15000;
IF @result < 0 THROW 51000, N'No se pudo reservar el modelo para la prueba.', 1;
""", ct);
                firstRequest = AttemptAsync(first); secondRequest = AttemptAsync(second);
                await Task.WhenAll(firstProbe.Attempted.Task, secondProbe.Attempted.Task).WaitAsync(TimeSpan.FromSeconds(8));
                Assert.False(firstProbe.ReadBeforeRegistration);
                Assert.False(secondProbe.ReadBeforeRegistration);
                Assert.False(firstRequest.IsCompleted);
                Assert.False(secondRequest.IsCompleted);
                return true;
            }, isolationLevel: IsolationLevel.Serializable);
        }
        finally
        {
            // Si una aserción falla, liberar primero la transacción y recoger ambas solicitudes.
            if (firstRequest is not null && secondRequest is not null) await Task.WhenAll(firstRequest, secondRequest);
        }
        Assert.Equal(1, new[] { firstRequest!.Result, secondRequest!.Result }.Count(accepted => accepted));
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.ExecutionQueueItems.Where(x => x.EntityType == RegistrationEntityType(kind) && x.EntityId == seed.Id).ToArrayAsync());
        Assert.Single(await verify.AccessChangeEntitySnapshots.ToArrayAsync());

        async Task<bool> AttemptAsync(SataxisDbContext db)
        {
            try { return await operation(Service(db), CancellationToken.None); }
            catch (InvalidOperationException error) when (error.Message.Contains("tarea", StringComparison.OrdinalIgnoreCase)
                || error.Message.Contains("pendiente", StringComparison.OrdinalIgnoreCase)) { return false; }
            catch (ResourceVersionConflictException) { return false; }
        }
    }

    private static string RegistrationEntityType(string kind) => kind switch
    {
        "Configuration" => nameof(AgileStructureRoleConfiguration),
        "Assignment" => nameof(PersonAgileRoleAssignment),
        _ => "Agile" + kind
    };

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Squad"), InlineData("Role"), InlineData("Configuration")]
    public async Task AgileRemovalRejectsAnUnresolvedFailedProposal(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await RegistrationSeedAsync(fixture, await SeedAsync(fixture), kind, false);
        var update = await RegistrationOperationAsync(fixture, seed, false);
        await using (var db = fixture.CreateContext())
        {
            Assert.True(await update(Service(db), CancellationToken.None));
            var proposal = await db.ExecutionQueueItems.SingleAsync();
            proposal.Status = ExecutionQueueStatuses.Failed;
            await db.SaveChangesAsync();
        }

        var remove = await RegistrationOperationAsync(fixture, seed, true);
        await using var deletion = fixture.CreateContext();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => remove(Service(deletion), CancellationToken.None));
        Assert.Contains("pendiente", error.Message, StringComparison.OrdinalIgnoreCase);
        await using var verify = fixture.CreateContext();
        Assert.Equal(ExecutionQueueStatuses.Failed, (await verify.ExecutionQueueItems.SingleAsync()).Status);
        Assert.Single(await verify.AccessChangeEntitySnapshots.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(ExecutionQueueStatuses.Running)]
    [InlineData(ExecutionQueueStatuses.Queued)]
    [InlineData(ExecutionQueueStatuses.Paused)]
    [InlineData(ExecutionQueueStatuses.Scheduled)]
    [InlineData(ExecutionQueueStatuses.Retry)]
    [InlineData(ExecutionQueueStatuses.Failed)]
    [InlineData(ExecutionQueueStatuses.Cancelled)]
    [InlineData(ExecutionQueueStatuses.Rejected)]
    public async Task AgileManualRemovalPreservesAnUnresolvedRealAssignmentProposal(string status)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await RegistrationSeedAsync(fixture, await SeedAsync(fixture), "Assignment", false);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonAgileRoleAssignments.SingleAsync();
        var version = Convert.ToBase64String(assignment.RowVersion);
        Assert.True((int)(await Service(db).PlanAssignmentAsync(seed.PublicId, AgileAssignmentPlanOperations.Close,
            new(version, "Finalización ya solicitada", DateTimeOffset.UtcNow.AddMonths(1)))).Status < 400);
        var original = await db.ExecutionQueueItems.SingleAsync(); original.Status = status;
        await db.SaveChangesAsync();
        var payload = original.PayloadJson;
        var terminal = status is ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected;
        if (terminal) await Service(db).RemovePersonAgileRoleAssignmentAsync(seed.PublicId, "Nuevo retiro", rowVersion: version);
        else
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Service(db).RemovePersonAgileRoleAssignmentAsync(seed.PublicId, "No debe reemplazar el plan", rowVersion: version));
            Assert.Contains("pendiente", error.Message);
        }
        await using var verify = fixture.CreateContext();
        var persisted = await verify.PersonAgileRoleAssignments.SingleAsync();
        Assert.Equal(terminal ? "Pendiente de baja" : "Activo", persisted.Status);
        if (!terminal) Assert.Equal(version, Convert.ToBase64String(persisted.RowVersion));
        Assert.Equal(terminal ? 2 : 1, await verify.ExecutionQueueItems.CountAsync());
        var preserved = await verify.ExecutionQueueItems.SingleAsync(x => x.Id == original.Id);
        Assert.Equal(payload, preserved.PayloadJson); Assert.Equal(status, preserved.Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileFailedRemovalRetriesTheSameTaskWithoutReplacingItsReason()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await RegistrationSeedAsync(fixture, await SeedAsync(fixture), "Assignment", false);
        await using var db = fixture.CreateContext();
        var assignment = await db.PersonAgileRoleAssignments.SingleAsync();
        var version = Convert.ToBase64String(assignment.RowVersion);
        await Service(db).RemovePersonAgileRoleAssignmentAsync(seed.PublicId, "Retiro original", rowVersion: version);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == assignment.ExecutionQueueItemId);
        task.Status = ExecutionQueueStatuses.Failed;
        task.Attempts = 1;
        task.StartedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        task.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var originalPayload = task.PayloadJson;

        var table = await Service(db).SearchPersonAgileRoleAssignmentsAsync(null, null, null, null, 1, 30);
        var item = Assert.Single(table.Items);
        Assert.Equal(task.PublicId, item.ExecutionQueueItemId);
        Assert.Equal(ExecutionQueueStatuses.Failed, item.ExecutionQueueItemStatus);
        Assert.NotNull(item.RemovalRequestedAt);
        Assert.Null(item.RemovalCompletedAt);

        await StartQueueControllerAsync(fixture);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post,
            $"/api/executionqueue/{task.PublicId}/retry", """{"operationReason":"Nuevo motivo de despacho"}"""));
        await using var verify = fixture.CreateContext();
        var retried = await verify.ExecutionQueueItems.SingleAsync();
        Assert.Equal(task.PublicId, retried.PublicId);
        Assert.Equal(ExecutionQueueStatuses.Retry, retried.Status);
        Assert.Equal(originalPayload, retried.PayloadJson);
        Assert.Equal("Retiro original", (await verify.PersonAgileRoleAssignments.SingleAsync()).RemovalReason);
        Assert.True(await verify.AuditLogs.AnyAsync(x => x.TargetEntityPublicId == task.PublicId
            && x.Action == "ExecutionQueueManualRetried" && x.Justification == "Nuevo motivo de despacho"));
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellingAnUnstartedAgileRemovalReleasesOnlyItsReservationAndAllowsANewRequest(bool fromModelTask)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await RegistrationSeedAsync(fixture, await SeedAsync(fixture), "Assignment", false);
        Guid taskId;
        string originalPayload, reservedVersion;
        DateTimeOffset? from, until;
        await using (var db = fixture.CreateContext())
        {
            var assignment = await db.PersonAgileRoleAssignments.SingleAsync();
            from = assignment.StartDate; until = assignment.EndDate;
            await Service(db).RemovePersonAgileRoleAssignmentAsync(seed.PublicId, "Retiro original",
                rowVersion: Convert.ToBase64String(assignment.RowVersion));
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == assignment.ExecutionQueueItemId);
            taskId = task.PublicId; originalPayload = task.PayloadJson;
            reservedVersion = Convert.ToBase64String(assignment.RowVersion);
        }

        await StartQueueControllerAsync(fixture);
        if (fromModelTask)
        {
            await using var cancelDb = fixture.CreateContext();
            var tasks = new AccessChangeTaskApplicationService(cancelDb, PartialUpdateSqlFixture.CurrentUser(),
                audit: PartialUpdateSqlFixture.Audit(cancelDb));
            Assert.Equal(UseCaseHttpStatus.Ok, (await tasks.RevertAsync(taskId, "Descartar retiro")).Status);
        }
        else
            Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post,
                $"/api/executionqueue/{taskId}/cancel", """{"comment":"Cancelar retiro"}"""));

        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Post,
            $"/api/executionqueue/{taskId}/retry", """{"operationReason":"No reactivar trabajo cancelado"}"""));
        await using var verify = fixture.CreateContext();
        var cancelled = await verify.ExecutionQueueItems.SingleAsync();
        Assert.Equal(taskId, cancelled.PublicId);
        Assert.Equal(ExecutionQueueStatuses.Cancelled, cancelled.Status);
        Assert.Equal(0, cancelled.Attempts);
        Assert.Equal(originalPayload, cancelled.PayloadJson);
        var assignmentAfter = await verify.PersonAgileRoleAssignments.SingleAsync();
        Assert.Equal("Activo", assignmentAfter.Status);
        Assert.Equal(from, assignmentAfter.StartDate);
        Assert.Equal(until, assignmentAfter.EndDate);
        Assert.Null(assignmentAfter.ExecutionQueueItemId);
        Assert.Null(assignmentAfter.RemovalRequestedAt);
        Assert.Null(assignmentAfter.RemovalReason);
        var table = await Service(verify).SearchPersonAgileRoleAssignmentsAsync(null, null, null, null, 1, 30);
        Assert.Null(Assert.Single(table.Items).RemovalRequestedAt);
        var freshVersion = Convert.ToBase64String(assignmentAfter.RowVersion);
        Assert.NotEqual(reservedVersion, freshVersion);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Service(verify).RemovePersonAgileRoleAssignmentAsync(
            seed.PublicId, "Versión anterior", rowVersion: reservedVersion));
        await Service(verify).RemovePersonAgileRoleAssignmentAsync(seed.PublicId, "Nuevo retiro", rowVersion: freshVersion);
        var active = await verify.ExecutionQueueItems.SingleAsync(x => x.PublicId != taskId);
        Assert.NotEqual(cancelled.Id, active.Id);
        Assert.Equal(active.Id, (await verify.PersonAgileRoleAssignments.SingleAsync()).ExecutionQueueItemId);
        Assert.Contains("Nuevo retiro", active.PayloadJson);
        Assert.Equal(originalPayload, (await verify.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId)).PayloadJson);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellingAnAgileRemovalDoesNotRestoreAfterAnAttemptOrOverAnotherTask(bool attempted)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await RegistrationSeedAsync(fixture, await SeedAsync(fixture), "Assignment", false);
        Guid taskId;
        byte[] reservedVersion;
        long? reservationId;
        await using (var db = fixture.CreateContext())
        {
            var assignment = await db.PersonAgileRoleAssignments.SingleAsync();
            await Service(db).RemovePersonAgileRoleAssignmentAsync(seed.PublicId, "Retiro original",
                rowVersion: Convert.ToBase64String(assignment.RowVersion));
            var task = await db.ExecutionQueueItems.SingleAsync();
            taskId = task.PublicId;
            if (attempted)
            {
                task.Attempts = 1;
                task.StartedAt = DateTimeOffset.UtcNow;
                task.Status = ExecutionQueueStatuses.Failed;
            }
            else
            {
                var other = new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess,
                    EntityType = nameof(PersonAgileRoleAssignment), EntityId = assignment.Id,
                    JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, OperationType = ExecutionOperationTypes.UpdateAttributes,
                    Status = ExecutionQueueStatuses.Paused, PayloadJson = "{}", ResultJson = "{}" };
                db.Add(other);
                await db.SaveChangesAsync();
                assignment.ExecutionQueueItemId = other.Id;
            }
            await db.SaveChangesAsync();
            reservedVersion = assignment.RowVersion.ToArray();
            reservationId = assignment.ExecutionQueueItemId;
        }

        await StartQueueControllerAsync(fixture);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post,
            $"/api/executionqueue/{taskId}/cancel", """{"comment":"Cancelar trabajo anterior"}"""));
        await using var verify = fixture.CreateContext();
        var retained = await verify.PersonAgileRoleAssignments.SingleAsync();
        Assert.Equal(reservedVersion, retained.RowVersion);
        Assert.Equal(reservationId, retained.ExecutionQueueItemId);
        Assert.Equal("Pendiente de baja", retained.Status);
        Assert.NotNull(retained.RemovalRequestedAt);
        Assert.Equal("Retiro original", retained.RemovalReason);
        Assert.Equal(ExecutionQueueStatuses.Cancelled,
            (await verify.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId)).Status);
    }

    private static async Task StartQueueControllerAsync(PartialUpdateSqlFixture fixture)
    {
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var audit = PartialUpdateSqlFixture.Audit(db);
            return new ExecutionQueueController(new CrudService<ExecutionQueueItem>(db, audit), null!,
                new ExecutionQueueService(db, PartialUpdateSqlFixture.CurrentUser(), audit));
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
    }

    private static async Task<byte[]> RegistrationVersionAsync(SataxisDbContext db, Seed seed) => seed.Kind switch
    {
        "Configuration" => await db.AgileStructureRoleConfigurations.Where(x => x.Id == seed.Id).Select(x => x.RowVersion).SingleAsync(),
        "Assignment" => await db.PersonAgileRoleAssignments.Where(x => x.Id == seed.Id).Select(x => x.RowVersion).SingleAsync(),
        _ => (await EntityAsync(db, seed)).RowVersion
    };

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileDiscoveryDoesNotParseOrReplaceADamagedAttemptedReceipt()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        (await db.AgileRoles.SingleAsync()).ValidTo = DateTimeOffset.UtcNow.AddDays(2); await db.SaveChangesAsync();
        await new AgileExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow);
        var id = await db.ExecutionQueueItems.Where(x => x.EntityType.StartsWith("AgileExpiration:AgileRole:")).Select(x => x.Id).SingleAsync();
        var count = await db.ExecutionQueueItems.CountAsync();
        const string damaged = "{\"authorizingTaskPublicId\":7}";
        foreach (var status in new[] { ExecutionQueueStatuses.Completed, ExecutionQueueStatuses.Cancelled,
            ExecutionQueueStatuses.Rejected, ExecutionQueueStatuses.Failed, ExecutionQueueStatuses.Running,
            ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Paused })
        {
            db.ChangeTracker.Clear();
            var queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == id);
            queue.PayloadJson = damaged; queue.Attempts = 1; queue.Status = status;
            await db.SaveChangesAsync(); var version = queue.RowVersion.ToArray();
            Assert.Equal(0, await new AgileExpirationService(db).DiscoverDueAsync(DateTimeOffset.UtcNow));
            db.ChangeTracker.Clear(); queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == id);
            Assert.Equal(status, queue.Status); Assert.Equal(damaged, queue.PayloadJson);
            Assert.Equal(version, queue.RowVersion); Assert.Equal(count, await db.ExecutionQueueItems.CountAsync());
        }
    }

    private static async Task<Seed> RegistrationSeedAsync(PartialUpdateSqlFixture fixture, Seed[] seeds, string kind, bool remove)
    {
        await using var db = fixture.CreateContext();
        if (remove && kind == "Tribe")
        { db.AgileSquads.RemoveRange(await db.AgileSquads.ToArrayAsync()); await db.SaveChangesAsync(); }
        if (kind is not ("Configuration" or "Assignment")) return seeds.Single(x => x.Kind == kind);
        var chapter = seeds.Single(x => x.Kind == "Chapter"); var role = seeds.Single(x => x.Kind == "Role");
        var config = new AgileStructureRoleConfiguration
        {
            StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id, Status = "Activo",
            ValidFrom = DateTimeOffset.UtcNow.AddYears(-1), ValidTo = DateTimeOffset.UtcNow.AddYears(2)
        };
        db.Add(config); await db.SaveChangesAsync();
        if (kind == "Configuration") return new(kind, config.Id, config.PublicId);
        var assignment = new PersonAgileRoleAssignment
        {
            PersonId = await db.Persons.OrderBy(x => x.Id).Select(x => x.Id).FirstAsync(),
            StructureType = "Chapter", ChapterId = chapter.Id, AgileRoleId = role.Id, Status = "Activo",
            AssignmentMode = "Temporal", StartDate = DateTimeOffset.UtcNow.AddMonths(-1), EndDate = DateTimeOffset.UtcNow.AddYears(1)
        };
        db.Add(assignment); await db.SaveChangesAsync();
        return new(kind, assignment.Id, assignment.PublicId);
    }

    private static async Task<Func<AgileEnterpriseService, CancellationToken, Task<bool>>> RegistrationOperationAsync(
        PartialUpdateSqlFixture fixture, Seed seed, bool remove)
    {
        await using var db = fixture.CreateContext(); var service = Service(db);
        if (seed.Kind == "Configuration")
        {
            var config = await db.AgileStructureRoleConfigurations.SingleAsync();
            var chapterId = await db.AgileChapters.Select(x => x.PublicId).SingleAsync();
            var roleId = await db.AgileRoles.Select(x => x.PublicId).SingleAsync();
            var request = new SaveAgileStructureRoleConfigurationRequest("Chapter", chapterId, roleId,
                config.ValidFrom, config.ValidTo!.Value.AddDays(-1), null, null, "Registro de prueba")
                { RowVersion = Convert.ToBase64String(config.RowVersion) };
            return async (target, ct) =>
            {
                if (remove) await target.RemoveStructureRoleConfigurationAsync(seed.PublicId, "Retiro de prueba", ct, request.RowVersion);
                else await target.UpdateStructureRoleConfigurationAsync(seed.PublicId, request, ct);
                return true;
            };
        }
        if (seed.Kind == "Assignment")
        {
            var assignment = await db.PersonAgileRoleAssignments.SingleAsync();
            var version = Convert.ToBase64String(assignment.RowVersion);
            return async (target, ct) =>
            {
                if (remove) { await target.RemovePersonAgileRoleAssignmentAsync(seed.PublicId, "Retiro de prueba", ct, version); return true; }
                return (int)(await target.PlanAssignmentAsync(seed.PublicId, AgileAssignmentPlanOperations.Close,
                    new(version, "Programación de prueba", DateTimeOffset.UtcNow.AddMonths(1)), ct)).Status < 400;
            };
        }
        if (seed.Kind == "Role")
        {
            var role = await db.AgileRoles.SingleAsync();
            var request = new SaveAgileRoleModelRequest(role.Code, "Nombre propuesto", role.Description,
                role.Status, role.ValidFrom, role.ValidTo, "Registro de prueba") { RowVersion = Convert.ToBase64String(role.RowVersion) };
            return async (target, ct) =>
            {
                if (remove) await target.DeleteRoleModelAsync(seed.PublicId, "Retiro de prueba", ct);
                else await target.SaveRoleModelAsync(seed.PublicId, request, ct);
                return true;
            };
        }
        var current = (await service.GetStructureAsync(seed.Kind, seed.PublicId))!;
        var structure = AgileStructureUpdateContract.FromModel(current) with { Name = "Nombre propuesto", Reason = "Registro de prueba" };
        return async (target, ct) =>
        {
            if (remove) await target.DeleteStructureAsync(seed.Kind, seed.PublicId, "Retiro de prueba", ct);
            else await target.SaveStructureAsync(seed.Kind, seed.PublicId, structure, ct);
            return true;
        };
    }

    private sealed class RegistrationProbe : DbCommandInterceptor
    {
        public TaskCompletionSource<bool> Attempted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool ReadBeforeRegistration { get; private set; }
        private void Observe(DbCommand command)
        {
            if (command.CommandText.Contains("sp_getapplock", StringComparison.OrdinalIgnoreCase)
                && command.CommandText.Contains("SATAxis.ExecutionQueue.ModelRegistration", StringComparison.Ordinal))
                Attempted.TrySetResult(true);
            else if (!Attempted.Task.IsCompleted && command.CommandText.Contains("sataxis", StringComparison.OrdinalIgnoreCase)
                && (command.CommandText.Contains("SELECT", StringComparison.OrdinalIgnoreCase)
                    || command.CommandText.Contains("UPDATE", StringComparison.OrdinalIgnoreCase))) ReadBeforeRegistration = true;
        }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        { Observe(command); return ValueTask.FromResult(result); }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        { Observe(command); return ValueTask.FromResult(result); }
        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        { Observe(command); return ValueTask.FromResult(result); }
    }
}
