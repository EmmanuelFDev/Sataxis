using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class GovernedProfileUpdateSqlTests
{
    private const string Prefix = "SATAxisGovernedUpdateTest_";

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ChangingAUnitOwnerPreservesAnIndependentlySubmittedDescription()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var type = new OrganizationUnitType { Code = "U188", Name = "Unidad", Status = "Active" };
        var successor = new Person { EmployeeNumber = "U188", FirstName = "María", LastName = "Vera", EmploymentStatus = "Active" };
        db.AddRange(type, successor);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "U188", Name = "Tesorería", Description = "Original", Status = "Active", OrganizationUnitTypeId = type.Id };
        db.Add(unit);
        await db.SaveChangesAsync();
        var service = UnitService(db);
        var before = (await service.GetUpdateAsync(unit.PublicId))!.ToCommand();

        var attributes = await service.UpdateAsync("unit", unit.PublicId, before with { Description = "Descripción aprobada" });
        Assert.Equal(UseCaseHttpStatus.Accepted, attributes.Status);
        var replacement = await service.UpdateAsync("unit", unit.PublicId, before with { ResponsiblePersonId = successor.PublicId });
        Assert.Equal(UseCaseHttpStatus.Accepted, replacement.Status);
        var ownerTaskId = Assert.IsType<OrganizationUnitSaveResponse>(replacement.Value).ReconciliationTaskId;
        var metadataTaskId = Assert.IsType<OrganizationUnitSaveResponse>(attributes.Value).ReconciliationTaskId;
        var metadata = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == metadataTaskId);
        var owner = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == ownerTaskId);
        Assert.Equal(metadata.Id, owner.PredecessorExecutionQueueItemId);
        metadata.Status = ExecutionQueueStatuses.Paused;
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        foreach (var id in new[] { ownerTaskId, metadataTaskId })
        {
            var job = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == id);
            job.Status = ExecutionQueueStatuses.Queued;
            await db.SaveChangesAsync();
            var claim = await queue.ClaimNextAsync("prueba-responsable-unidad", TimeSpan.FromMinutes(5));
            Assert.Equal(id, Assert.IsType<ExecutionQueueItemDto>(claim).PublicId);
            await service.ApplyModelByInternalTaskIdAsync(job.Id);
            await queue.CompleteOwnedByInternalIdAsync(job.Id, "prueba-responsable-unidad", new(true));
            if (id == ownerTaskId)
                Assert.Equal("Original", (await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == unit.Id)).Description);
        }

        var applied = await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == unit.Id);
        Assert.Equal("Descripción aprobada", applied.Description);
        Assert.Equal(successor.Id, applied.ResponsiblePersonId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerSuspendsTheLinkedUserAndRestoresItWhenTheIdentityReturns()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "L188", FirstName = "Ana", LastName = "Vera", Email = "ana@example.invalid", EmploymentStatus = "Active" };
        db.Persons.Add(person);
        await db.SaveChangesAsync();
        var user = new SysUser { Username = "ana", DisplayName = person.FullName, Email = person.Email, PersonId = person.Id, IsActive = true };
        db.SysUsers.Add(user);
        await db.SaveChangesAsync();

        var input = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == person.Id);
        input.EmploymentStatus = "Suspended";
        var suspension = await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, input, canManageLinkedUser: true);
        Assert.Equal(UseCaseHttpStatus.Accepted, suspension.Status);
        Assert.True((await db.SysUsers.AsNoTracking().SingleAsync(x => x.Id == user.Id)).IsActive);
        var first = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == Assert.IsType<GovernedUpdateReceipt>(suspension.Value).ReconciliationTaskId);
        await Impact(db).ApplyPersonAgileLifecycleByInternalIdAsync(person.Id, "Deactivate", first.Id);
        Assert.False((await db.SysUsers.AsNoTracking().SingleAsync(x => x.Id == user.Id)).IsActive);
        Assert.Equal("Suspended", (await db.Persons.AsNoTracking().SingleAsync(x => x.Id == person.Id)).EmploymentStatus);
        first.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();

        input = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == person.Id);
        input.EmploymentStatus = "Active";
        var requestedReturn = await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, input, canManageLinkedUser: true);
        Assert.Equal(UseCaseHttpStatus.Accepted, requestedReturn.Status);
        var completed = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == Assert.IsType<GovernedUpdateReceipt>(requestedReturn.Value).ReconciliationTaskId);
        var proposal = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == completed.Id);
        var applied = await Formal(db).ApplyPersonStateChangeByInternalIdAsync(person.Id, proposal.AfterJson, completed.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        Assert.True((await db.SysUsers.AsNoTracking().SingleAsync(x => x.Id == user.Id)).IsActive);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkerTerminatesTheIdentityAndRemovesTheLinkedUserInOneRequest()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "B188", FirstName = "Ana", LastName = "Vera", Email = "ana@example.invalid", EmploymentStatus = "Leave" };
        db.Persons.Add(person);
        await db.SaveChangesAsync();
        var user = new SysUser { Username = "ana", DisplayName = person.FullName, Email = person.Email, PersonId = person.Id, IsActive = false };
        db.SysUsers.Add(user);
        await db.SaveChangesAsync();
        var input = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == person.Id);
        input.EmploymentStatus = "Terminated";
        input.TerminationDate = DateTimeOffset.UtcNow.AddDays(-1);
        var result = await Tasks(db).UpdatePersonByInternalIdAsync(person.Id, input,
            linkedUserAction: ExecutionOperationTypes.Delete, canManageLinkedUser: true);
        Assert.Equal(UseCaseHttpStatus.Accepted, result.Status);
        Assert.False((await db.SysUsers.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == user.Id)).IsDeleted);
        var receipt = Assert.IsType<GovernedUpdateReceipt>(result.Value);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.ReconciliationTaskId);
        Assert.Equal(ExecutionOperationTypes.Deactivate, task.OperationType);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await Formal(db).ApplyPersonProfileByInternalTaskIdAsync(task.Id);
        Assert.True((await db.SysUsers.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == user.Id)).IsDeleted);
        Assert.Equal("Terminated", (await db.Persons.AsNoTracking().SingleAsync(x => x.Id == person.Id)).EmploymentStatus);
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task FullProposalsAreDeferredAtomicVersionedAndAppliedOnce()
    {
        var database = Prefix + Guid.NewGuid().ToString("N");
        var created = false;
        try
        {
            await MasterAsync(database, $"CREATE DATABASE [{database}]");
            created = true;
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(ConnectionString(database), sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            await using (var db = new SataxisDbContext(options))
            {
                await new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(),
                    NullLogger<DatabaseLifecycleService>.Instance).EnsureSchemaAsync();
                db.SystemParameters.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC", ValueType = "String", Group = "General" });
                db.Persons.Add(new Person { EmployeeNumber = "D1", FirstName = "Original", LastName = "Prueba", Email = "prueba@example.invalid", EmploymentStatus = "Active" });
                db.OrganizationUnitTypes.Add(new OrganizationUnitType { Code = "D1", Name = "Tipo de prueba", Status = "Active" });
                await db.SaveChangesAsync();
                var type = await db.OrganizationUnitTypes.SingleAsync(x => x.Code == "D1");
                Assert.True(type.Id > 0);
                db.OrganizationUnits.Add(new OrganizationUnit { Code = "D1", Name = "Original", Status = "Active", OrganizationUnitTypeId = type.Id });
                await db.SaveChangesAsync();
            }
            await VerifyPersonAsync(options);
            await VerifyUnitAsync(options);
            await VerifyHttpAsync(options);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            if (created) await MasterAsync(database, $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]");
        }
    }

    private static async Task VerifyPersonAsync(DbContextOptions<SataxisDbContext> options)
    {
        long personId;
        long taskId;
        string approvedPayload;
        byte[] version;
        await using (var db = new SataxisDbContext(options))
        {
            var person = await db.Persons.AsNoTracking().SingleAsync();
            personId = person.Id;
            version = person.RowVersion.ToArray();
            person.FirstName = "Propuesta";
            person.Notes = "Cambio mixto";
            person.EmploymentStatus = "Inactive";
            var result = await Tasks(db).UpdatePersonByInternalIdAsync(personId, person);
            Assert.Equal(UseCaseHttpStatus.Accepted, result.Status);
            Assert.False(Assert.IsType<GovernedUpdateReceipt>(result.Value).Saved);
            db.ChangeTracker.Clear();
            var current = await db.Persons.SingleAsync();
            Assert.Equal("Original", current.FirstName);
            Assert.Equal("Active", current.EmploymentStatus);
            Assert.Equal(version, current.RowVersion);
            var task = await db.ExecutionQueueItems.SingleAsync();
            taskId = task.Id;
            approvedPayload = task.PayloadJson;
        }

        await using (var db = new SataxisDbContext(options))
            await Assert.ThrowsAsync<InvalidOperationException>(() => Impact(db, new FailingAudit()).ApplyPersonAgileLifecycleByInternalIdAsync(personId, "Deactivate", taskId));
        await using (var db = new SataxisDbContext(options))
        {
            Assert.Equal("Original", (await db.Persons.SingleAsync()).FirstName);
            Assert.Equal(version, (await db.Persons.SingleAsync()).RowVersion);
            Assert.Null((await db.Set<AccessChangeEntitySnapshot>().SingleAsync()).AppliedAt);
            await Impact(db).ApplyPersonAgileLifecycleByInternalIdAsync(personId, "Deactivate", taskId);
        }
        await using (var db = new SataxisDbContext(options))
        {
            var current = await db.Persons.SingleAsync();
            Assert.Equal("Propuesta", current.FirstName);
            Assert.Equal("Cambio mixto", current.Notes);
            Assert.Equal("Inactive", current.EmploymentStatus);
            Assert.NotNull((await db.Set<AccessChangeEntitySnapshot>().SingleAsync()).AppliedAt);
            Assert.Equal(approvedPayload, (await db.ExecutionQueueItems.SingleAsync()).PayloadJson);
            current.FirstName = "Edición posterior";
            await db.SaveChangesAsync();
        }
        await using (var db = new SataxisDbContext(options))
            await Impact(db).ApplyPersonAgileLifecycleByInternalIdAsync(personId, "Deactivate", taskId);
        await using (var db = new SataxisDbContext(options))
        {
            Assert.Equal("Edición posterior", (await db.Persons.SingleAsync()).FirstName);
            Assert.Single(await db.AuditLogs.Where(x => x.Action == "Deactivate").ToListAsync());
            var task = await db.ExecutionQueueItems.SingleAsync();
            task.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            var input = await db.Persons.AsNoTracking().SingleAsync();
            input.FirstName = "Reactivada";
            input.EmploymentStatus = "Active";
            Assert.Equal(UseCaseHttpStatus.Accepted, (await Tasks(db).UpdatePersonByInternalIdAsync(personId, input)).Status);
            db.ChangeTracker.Clear();
            var snapshot = await db.Set<AccessChangeEntitySnapshot>().SingleAsync(x => x.ExecutionQueueItemId != taskId);
            Assert.Equal("Edición posterior", (await db.Persons.SingleAsync()).FirstName);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Formal(db).ApplyPersonStateChangeByInternalIdAsync(personId, snapshot.AfterJson, snapshot.ExecutionQueueItemId)).Status);
            db.ChangeTracker.Clear();
            Assert.Equal("Reactivada", (await db.Persons.SingleAsync()).FirstName);
            Assert.Equal("Active", (await db.Persons.SingleAsync()).EmploymentStatus);
            var activation = await db.ExecutionQueueItems.SingleAsync(x => x.Id == snapshot.ExecutionQueueItemId);
            activation.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }
        await using (var db = new SataxisDbContext(options))
        {
            var input = await db.Persons.AsNoTracking().SingleAsync();
            input.FirstName = "Propuesta obsoleta";
            input.EmploymentStatus = "Inactive";
            var receipt = Assert.IsType<GovernedUpdateReceipt>((await Tasks(db).UpdatePersonByInternalIdAsync(personId, input)).Value);
            taskId = (await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.ReconciliationTaskId)).Id;
            var current = await db.Persons.SingleAsync();
            current.Notes = "Cambio concurrente";
            await db.SaveChangesAsync();
        }
        await using (var db = new SataxisDbContext(options))
        {
            var conflict = await Assert.ThrowsAsync<SataxisExecutionException>(() => Impact(db).ApplyPersonAgileLifecycleByInternalIdAsync(personId, "Deactivate", taskId));
            Assert.False(conflict.Retryable);
        }
        await using (var db = new SataxisDbContext(options))
        {
            var current = await db.Persons.SingleAsync();
            Assert.Equal("Reactivada", current.FirstName);
            Assert.Equal("Active", current.EmploymentStatus);
            Assert.Equal("Cambio concurrente", current.Notes);
            Assert.Null((await db.Set<AccessChangeEntitySnapshot>().SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
        }
    }

    private static async Task VerifyUnitAsync(DbContextOptions<SataxisDbContext> options)
    {
        long taskId;
        byte[] version;
        await using (var db = new SataxisDbContext(options))
        {
            var unit = await db.OrganizationUnits.AsNoTracking().SingleAsync();
            version = unit.RowVersion.ToArray();
            var type = await db.OrganizationUnitTypes.SingleAsync(x => x.Id == unit.OrganizationUnitTypeId);
            var administration = UnitService(db);
            // La ruta alternativa del árbol también debe pasar por la propuesta completa.
            var result = await new OrganizationTreeApplicationService(db, administration).UpdateNodeAsync(new OrganizationNodeCommand
            {
                Id = unit.PublicId, Type = "unit", Code = unit.Code, Name = "Propuesta", Description = "Cambio mixto",
                Status = "Inactive", OrganizationUnitTypeId = type.PublicId, RowVersion = unit.RowVersion
            });
            Assert.Equal(UseCaseHttpStatus.Accepted, result.Status);
            var receipt = Assert.IsType<OrganizationUnitSaveResponse>(result.Value);
            db.ChangeTracker.Clear();
            var current = await db.OrganizationUnits.SingleAsync();
            Assert.Equal("Original", current.Name);
            Assert.Equal("Active", current.Status);
            Assert.Equal(version, current.RowVersion);
            taskId = (await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.ReconciliationTaskId)).Id;
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
        }
        await using (var db = new SataxisDbContext(options))
            await Assert.ThrowsAsync<InvalidOperationException>(() => UnitService(db, new FailingAudit()).ApplyModelByInternalTaskIdAsync(taskId));
        await using (var db = new SataxisDbContext(options))
        {
            Assert.Equal(version, (await db.OrganizationUnits.SingleAsync()).RowVersion);
            Assert.Null((await db.Set<AccessChangeEntitySnapshot>().SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            Assert.Empty(await UnitService(db).ApplyModelByInternalTaskIdAsync(taskId));
        }
        await using (var db = new SataxisDbContext(options))
        {
            var current = await db.OrganizationUnits.SingleAsync();
            Assert.Equal("Propuesta", current.Name);
            Assert.Equal("Cambio mixto", current.Description);
            Assert.Equal("Inactive", current.Status);
            current.Name = "Edición posterior";
            await db.SaveChangesAsync();
        }
        await using (var db = new SataxisDbContext(options))
            await UnitService(db).ApplyModelByInternalTaskIdAsync(taskId);
        await using (var db = new SataxisDbContext(options))
        {
            Assert.Equal("Edición posterior", (await db.OrganizationUnits.SingleAsync()).Name);
            Assert.NotNull((await db.Set<AccessChangeEntitySnapshot>().SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            var completed = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
            completed.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
            var administration = UnitService(db);
            var input = (await administration.GetUpdateAsync((await db.OrganizationUnits.SingleAsync()).PublicId))!;
            var proposal = input.ToCommand() with { Status = "Active", Name = "Propuesta obsoleta" };
            var receipt = Assert.IsType<OrganizationUnitSaveResponse>((await administration.UpdateAsync("unit", (await db.OrganizationUnits.SingleAsync()).PublicId, proposal)).Value);
            taskId = (await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.ReconciliationTaskId)).Id;
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var changed = await db.OrganizationUnits.SingleAsync();
            changed.Description = "Cambio concurrente";
            await db.SaveChangesAsync();
        }
        await using (var db = new SataxisDbContext(options))
        {
            await Assert.ThrowsAsync<SATAxis.Application.Common.ResourceVersionConflictException>(() =>
                UnitService(db).ApplyModelByInternalTaskIdAsync(taskId));
        }
        await using (var db = new SataxisDbContext(options))
        {
            var current = await db.OrganizationUnits.SingleAsync();
            Assert.Equal("Edición posterior", current.Name);
            Assert.Equal("Inactive", current.Status);
            Assert.Equal("Cambio concurrente", current.Description);
            Assert.Null((await db.Set<AccessChangeEntitySnapshot>().SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            var rejected = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
            rejected.Status = ExecutionQueueStatuses.Cancelled;
            await db.SaveChangesAsync();
            var administration = UnitService(db);
            var input = (await administration.GetUpdateAsync(current.PublicId))!;
            var receipt = Assert.IsType<OrganizationUnitSaveResponse>((await administration.UpdateAsync("unit", current.PublicId,
                input.ToCommand() with { Status = "Active", Name = "Tipo que dejó de estar vigente" })).Value);
            taskId = (await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == receipt.ReconciliationTaskId)).Id;
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            var type = await db.OrganizationUnitTypes.SingleAsync(x => x.Id == current.OrganizationUnitTypeId);
            type.Status = "Inactive";
            await db.SaveChangesAsync();
        }
        await using (var db = new SataxisDbContext(options))
            await Assert.ThrowsAsync<InvalidOperationException>(() => UnitService(db).ApplyModelByInternalTaskIdAsync(taskId));
        await using (var db = new SataxisDbContext(options))
        {
            var current = await db.OrganizationUnits.SingleAsync();
            Assert.Equal("Edición posterior", current.Name);
            Assert.Equal("Inactive", current.Status);
            Assert.Null((await db.Set<AccessChangeEntitySnapshot>().SingleAsync(x => x.ExecutionQueueItemId == taskId)).AppliedAt);
            // Limpiar sólo el dato creado en esta base temporal para los casos HTTP posteriores.
            var type = await db.OrganizationUnitTypes.SingleAsync(x => x.Id == current.OrganizationUnitTypeId);
            type.Status = "Active";
            var rejected = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
            rejected.Status = ExecutionQueueStatuses.Cancelled;
            await db.SaveChangesAsync();
        }
    }

    private static OrganizationTreeAdministrationService UnitService(SataxisDbContext db, IAuditWriter? audit = null)
        => new(db, Formal(db), Tasks(db), audit ?? Audit(db));

    private static AccessChangeTaskApplicationService Tasks(SataxisDbContext db) => new(db, new Actor(), executionQueue: new ExecutionQueueService(db), audit: Audit(db));
    private static IAuditWriter Audit(SataxisDbContext db) => new AuditWriter(db, new Actor(), NullLogger<AuditWriter>.Instance);
    private static AccessImpactService Impact(SataxisDbContext db, IAuditWriter? audit = null) => new(db, audit ?? Audit(db), null!, null!);
    private static FormalOrganizationLifecycleService Formal(SataxisDbContext db, IAuditWriter? audit = null) => new(db, audit ?? Audit(db), new RelationshipPublicBoundaryService(db), Tasks(db));

    private static string ConnectionString(string database) => new SqlConnectionStringBuilder
    { DataSource = "localhost", InitialCatalog = database, IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10 }.ConnectionString;

    private static async Task MasterAsync(string database, string sql)
    {
        if (!database.StartsWith(Prefix, StringComparison.Ordinal) || !Guid.TryParseExact(database[Prefix.Length..], "N", out _))
            throw new InvalidOperationException("La prueba sólo puede operar sobre su base temporal identificada.");
        await using var connection = new SqlConnection(ConnectionString("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }

    private sealed class Actor : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "prueba-propuesta";
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL aislada";
        public string CorrelationId => "prueba-propuesta";
        public string RequestPath => "/api/persons";
        public string HttpMethod => "PUT";
    }

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
