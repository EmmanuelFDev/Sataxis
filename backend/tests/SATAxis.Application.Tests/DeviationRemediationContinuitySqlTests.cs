using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class DeviationRemediationContinuitySqlTests
{
    [Fact]
    public async Task SqlAdAndSapPhysicalRolesShareContinuityRulesWithoutCrossingConnectorBoundaries()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "MATRIX", Name = "Matriz conectores" };
        var app = new BusinessApplication { Code = "MATRIX", Name = "Prueba compartida" };
        db.AddRange(platform, app); await db.SaveChangesAsync();
        var account = new Account { Username = "cuenta", TechnicalPlatformId = platform.Id };
        db.Add(account); await db.SaveChangesAsync();
        var caseIds = new HashSet<long>();
        foreach (var kind in new[] { TechnicalConnectionTypes.SqlServer, TechnicalConnectionTypes.ActiveDirectoryLdap, TechnicalConnectionTypes.SapRoles })
        {
            var connection = new TechnicalConnection { Code = kind, Name = kind, Type = kind, TechnicalPlatformId = platform.Id };
            db.Add(connection); await db.SaveChangesAsync();
            var connector = new Connector { Code = kind, Name = kind, TechnicalConnectionId = connection.Id };
            var resource = new TechnicalAccessResource { Code = kind, TechnicalConnectionId = connection.Id, BusinessApplicationId = app.Id };
            db.AddRange(connector, resource); await db.SaveChangesAsync();
            var role = new TechnicalRole { Code = kind, Name = kind, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id,
                BusinessApplicationId = app.Id, MaterializationMode = "PlatformEntitlement", Action = kind == "SqlServer" ? "SqlDatabaseRole" : kind == TechnicalConnectionTypes.ActiveDirectoryLdap ? "AdGroupMembership" : "SapRoleProfile" };
            db.Add(role); await db.SaveChangesAsync();
            AccessDeviation DetectionFor(string suffix) => new() { DeviationNumber = kind + suffix, DeviationType = "MissingRequiredAccess",
                AccountId = account.Id, BusinessApplicationId = app.Id, ConnectorId = connector.Id, TechnicalRoleId = role.Id,
                SourceDetectedAt = DateTimeOffset.UtcNow, SourceEvidenceAt = DateTimeOffset.UtcNow };
            var prior = DetectionFor("-1"); db.Add(prior); await db.SaveChangesAsync();
            var task = new AccessRemediationTask { TaskNumber = kind, AccessDeviationId = prior.Id, ConnectorId = connector.Id,
                AccountId = account.Id, TechnicalRoleId = role.Id, Status = "PendingApproval", IsDryRunOnly = false };
            db.Add(task); prior.Status = "PendingRemediation"; await db.SaveChangesAsync();
            var current = DetectionFor("-2"); db.Add(current); await db.SaveChangesAsync();
            Assert.Equal(prior.AccessDeviationCaseId, current.AccessDeviationCaseId);
            Assert.True(caseIds.Add(current.AccessDeviationCaseId!.Value));
            var service = Service(db);
            var context = (await service.GetDeviationContextAsync(current.PublicId))!;
            Assert.Equal(task.PublicId, context.Task!.Id); Assert.False(context.CanStartNewDecision);
            Assert.Equal(task.Id, (await service.CreateAsync(Request(current))).Id);
            task.Status = "Failed"; task.ResultSummary = "{}"; await db.SaveChangesAsync();
            Assert.False((await service.GetDeviationContextAsync(current.PublicId))!.CanStartNewDecision);
            task.ResultSummary = "{\"externalMutationStarted\":false}"; await db.SaveChangesAsync();
            Assert.True((await service.GetDeviationContextAsync(current.PublicId))!.CanStartNewDecision);
            task.Status = "Verified"; task.VerifiedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
            Assert.True((await service.GetDeviationContextAsync(current.PublicId))!.CanStartNewDecision);
            Assert.Single((await service.ListOperationalPageAsync(new(AccessDeviationId: current.PublicId), 1, 20)).Items);
        }
    }

    [Fact]
    public async Task RecertifiedDetectionFindsPriorTaskAndKeepsRecoveredFailureHistory()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "CONT", Name = "Continuidad" };
        db.Add(platform); await db.SaveChangesAsync();
        var account = new Account { TechnicalPlatformId = platform.Id, Username = "continuidad" };
        db.Add(account); await db.SaveChangesAsync();
        var prior = Detection("ANTERIOR", account.Id);
        db.Add(prior); await db.SaveChangesAsync();
        var failed = new AccessRemediationTask { TaskNumber = "FALLO", AccessDeviationId = prior.Id, Status = "Failed",
            IsDryRunOnly = false, ResultSummary = "{\"externalMutationStarted\":true}", Justification = "Motivo anterior" };
        db.Add(failed); prior.Status = "PendingRemediation"; await db.SaveChangesAsync();
        var current = Detection("NUEVA", account.Id);
        var unrelated = new AccessDeviation { DeviationNumber = "AJENO", DeviationType = "ManualReviewRequired" };
        db.AddRange(current, unrelated); await db.SaveChangesAsync();
        Assert.Equal(prior.AccessDeviationCaseId, current.AccessDeviationCaseId);
        Assert.NotEqual(current.AccessDeviationCaseId, unrelated.AccessDeviationCaseId);
        // Una cancelación más nueva no puede ocultar un fallo incierto más antiguo.
        db.Add(new AccessRemediationTask { TaskNumber = "CANCELADA", AccessDeviationId = current.Id, Status = "Cancelled" });
        db.Add(new AccessRemediationTask { TaskNumber = "AJENA", AccessDeviationId = unrelated.Id, Status = "PendingApproval" });
        await db.SaveChangesAsync();
        var tasks = Service(db);
        var context = (await tasks.GetDeviationContextAsync(current.PublicId))!;
        Assert.False(context.CanStartNewDecision); Assert.Equal(failed.PublicId, context.Task!.Id);
        Assert.Equal(prior.PublicId, context.Task.AccessDeviationId);
        Assert.Equal(2, (await tasks.ListOperationalPageAsync(new(AccessDeviationId: current.PublicId), 1, 20)).Total);
        Assert.Null(await tasks.GetDeviationContextAsync(Guid.NewGuid()));
        Assert.Equal(failed.Id, (await tasks.CreateAsync(Request(current))).Id);
        var commands = new AccessReconciliationService(db, PartialUpdateSqlFixture.Audit(db));
        await Assert.ThrowsAsync<InvalidOperationException>(() => commands.AcceptRiskAsync(current.PublicId,
            new(Comment: "No ocultar tarea anterior") { RowVersion = current.RowVersion }));
        db.ChangeTracker.Clear();
        var attempt = new SapRoleWriteAttempt { AccessRemediationTaskId = failed.Id, SapClient = "000", AccountName = "PRUEBA", TargetFingerprint = "destino" };
        db.Add(attempt); await db.SaveChangesAsync();
        Assert.False((await tasks.GetDeviationContextAsync(current.PublicId))!.CanStartNewDecision);
        attempt.ResolvedAt = DateTimeOffset.UtcNow; attempt.ResolutionJson = "{\"evidencia\":\"lectura completa\"}";
        await db.SaveChangesAsync();
        Assert.True((await tasks.GetDeviationContextAsync(current.PublicId))!.CanStartNewDecision);
        var created = await tasks.CreateAsync(Request(current));
        Assert.NotEqual(failed.Id, created.Id); Assert.Equal(current.Id, created.AccessDeviationId);
        Assert.Equal("Motivo nuevo", created.Justification);
        db.ChangeTracker.Clear();
        var unchanged = await db.AccessRemediationTasks.SingleAsync(x => x.Id == failed.Id);
        Assert.Equal("Failed", unchanged.Status); Assert.Equal("Motivo anterior", unchanged.Justification);
        Assert.Equal("{\"externalMutationStarted\":true}", unchanged.ResultSummary);
        Assert.Equal(prior.Id, unchanged.AccessDeviationId);
        Assert.Equal(created.PublicId, (await tasks.GetDeviationContextAsync(current.PublicId))!.Task!.Id);
        Assert.False((await tasks.GetDeviationContextAsync(current.PublicId))!.CanStartNewDecision);
    }

    [Fact]
    public async Task ConcurrentCreationReusesOneTaskAndContinuityReadDoesNotBlockWorkerProgress()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var first = fixture.CreateContext();
        var deviation = new AccessDeviation { DeviationNumber = "CONCURRENTE" };
        first.Add(deviation); await first.SaveChangesAsync();
        await using var second = fixture.CreateContext();
        var creations = await Task.WhenAll(Service(first).CreateAsync(Request(deviation)), Service(second).CreateAsync(Request(deviation)));
        Assert.Equal(creations[0].Id, creations[1].Id);
        Assert.Equal(1, await first.AccessRemediationTasks.CountAsync());
        var task = await first.AccessRemediationTasks.SingleAsync();
        task.Status = "Cancelled";
        var queue = new ExecutionQueueItem { JobType = "AccessRemediationExecution", EntityType = nameof(AccessRemediationTask),
            EntityId = task.Id, Status = "Running", LockedByWorkerName = "Prueba", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5) };
        first.Add(queue); await first.SaveChangesAsync();
        // Usar opciones sin estrategia de reintento para conservar explícitamente la transacción de prueba.
        var options = new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer(first.Database.GetConnectionString()).Options;
        await using var business = new SataxisDbContext(options);
        await using var transaction = await business.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var context = (await Service(business).GetDeviationContextAsync(deviation.PublicId))!;
        Assert.False(context.CanStartNewDecision);
        await using var worker = new SataxisDbContext(options);
        worker.Database.SetCommandTimeout(5);
        Assert.Equal(1, await worker.ExecutionQueueItems.Where(q => q.Id == queue.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(q => q.ProgressPercent, 25).SetProperty(q => q.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(10))));
        await transaction.RollbackAsync();
    }

    private static AccessDeviation Detection(string number, long account) => new()
    { DeviationNumber = number, AccountId = account, DeviationType = "OrphanAccount", SourceDetectedAt = DateTimeOffset.UtcNow, SourceEvidenceAt = DateTimeOffset.UtcNow };
    private static CreateAccessRemediationRequest Request(AccessDeviation deviation) => new(deviation.PublicId, null, null, "ManualReview", "Revisar", Justification: "Motivo nuevo");
    private static AccessRemediationTaskService Service(SataxisDbContext db) => new(db, PartialUpdateSqlFixture.Audit(db), null!, PartialUpdateSqlFixture.CurrentUser());
}
