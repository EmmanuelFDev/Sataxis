using System.Data;
using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class OperationalDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task ApplicationAllowsHeartbeatAndProgressWhileBusinessTransactionRemainsOpen(bool job)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Seed seed; long id; const string worker = "Worker de definiciones";
        await using (var setup = fixture.CreateContext())
        {
            seed = await SeedAsync(setup);
            if (job) await Jobs(setup, seed).UpdateConfigurationAsync(seed.Job.PublicId, Changed(PutScheduledJobRequest.From(seed.Job), "name", "Nuevo"));
            else await Reports(setup, seed).SaveDefinitionAsync(seed.Report.PublicId, Changed(PutReportDefinitionRequest.From(seed.Report), "name", "Nuevo"));
            var task = await setup.ExecutionQueueItems.SingleAsync(); await ApproveAsync(setup, seed, task);
            task.LockedByWorkerName = worker; task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await setup.SaveChangesAsync(); id = task.Id;
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(business).AsNoTracking().SingleAsync(x => x.Id == id, ct);
            await ApplyAsync(business, seed, task, job);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(id, worker, TimeSpan.FromMinutes(10), deadline.Token);
            Assert.Equal(80, (await queue.UpdateOwnedProgressByInternalIdAsync(id, worker, TimeSpan.FromMinutes(10),
                new(80, 1, 1, "Definición aplicada"), deadline.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task PendingConfigurationBlocksReplacementAndDeletion(bool job)
    {
        await using var fixture = new PartialUpdateSqlFixture { ConfigureServices = services => services.AddHttpContextAccessor() };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        var first = job ? await Jobs(db, seed).UpdateConfigurationAsync(seed.Job.PublicId, Changed(PutScheduledJobRequest.From(seed.Job), "name", "Nuevo"))
            : await Reports(db, seed).SaveDefinitionAsync(seed.Report.PublicId, Changed(PutReportDefinitionRequest.From(seed.Report), "name", "Nuevo"));
        Assert.Equal(UseCaseHttpStatus.Ok, first.Status);
        var second = job ? await Jobs(db, seed).DisableAsync(seed.Job.PublicId, operationReason: "Pausa de proceso")
            : await Reports(db, seed).SaveDefinitionAsync(seed.Report.PublicId, Changed(PutReportDefinitionRequest.From(seed.Report), "isActive", false));
        Assert.Equal(UseCaseHttpStatus.Conflict, second.Status);
        if (job)
            Assert.Equal(UseCaseHttpStatus.Conflict, (await Jobs(db, seed).DeleteAsync(seed.Job.PublicId, operationReason: "Retiro de proceso solicitado")).Status);
        else
        {
            // La admisión del reporte eleva un conflicto que la API convierte en 409.
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Reports(db, seed)
                .DeleteDefinitionAsync(seed.Report.PublicId, operationReason: "Retiro de reporte solicitado"));
            await fixture.StartAsync(provider =>
            {
                var requestDb = provider.GetRequiredService<SataxisDbContext>();
                var actor = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
                var audit = PartialUpdateSqlFixture.Audit(requestDb);
                var tasks = new AccessChangeTaskApplicationService(requestDb, actor, audit: audit);
                return new ReportsController(null!, new ReportService(requestDb, tasks: tasks, audit: audit, currentSysUser: actor), null!);
            });
            fixture.SetRole(SysRoleCodes.IamAdministrator);
            var status = await fixture.SendAsync(HttpMethod.Delete, $"/api/reports/{seed.Report.PublicId}",
                """{"operationReason":"Retiro de reporte solicitado"}""");
            Assert.True(status == HttpStatusCode.Conflict, fixture.LastResponseBody);
        }
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.ModelChangeRequests.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task ConcurrentDefinitionChangePreventsApprovedApplication(bool job)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        if (job) await Jobs(db, seed).UpdateConfigurationAsync(seed.Job.PublicId, Changed(PutScheduledJobRequest.From(seed.Job), "name", "Nuevo"));
        else await Reports(db, seed).SaveDefinitionAsync(seed.Report.PublicId, Changed(PutReportDefinitionRequest.From(seed.Report), "name", "Nuevo"));
        var task = await db.ExecutionQueueItems.SingleAsync(); await ApproveAsync(db, seed, task);
        await using (var concurrent = fixture.CreateContext())
        {
            if (job) (await concurrent.ScheduledJobs.SingleAsync()).ParametersJson = "{\"cambio\":true}";
            else (await concurrent.ReportDefinitions.SingleAsync()).Description = "Cambio concurrente";
            await concurrent.SaveChangesAsync();
        }
        var error = await Record.ExceptionAsync(() => ApplyAsync(db, seed, task, job));
        if (job) Assert.IsType<InvalidOperationException>(error); else Assert.IsType<ResourceVersionConflictException>(error);
        Assert.Null((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ChangedNotificationRecipientPreventsApprovedJobApplication()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        await Jobs(db, seed).UpdateConfigurationAsync(seed.Job.PublicId, Changed(PutScheduledJobRequest.From(seed.Job), "notificationRecipientUserIds", new[] { seed.Approver.PublicId }));
        var task = await db.ExecutionQueueItems.SingleAsync(); await ApproveAsync(db, seed, task);
        await using (var other = fixture.CreateContext()) { (await other.SysUsers.SingleAsync(x => x.Id == seed.Approver.Id)).IsActive = false; await other.SaveChangesAsync(); }
        await Assert.ThrowsAsync<InvalidOperationException>(() => Jobs(db, seed).ApplyConfigurationByInternalTaskIdAsync(task.Id));
        Assert.Empty((await db.ScheduledJobs.AsNoTracking().SingleAsync()).NotificationRecipientUserIds);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EquivalentJobJsonAndUnchangedDefinitionsCreateNoTask()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        await Jobs(db, seed).UpdateConfigurationAsync(seed.Job.PublicId, Changed(PutScheduledJobRequest.From(seed.Job), "parametersJson", "{  }"));
        await Reports(db, seed).SaveDefinitionAsync(seed.Report.PublicId, PutReportDefinitionRequest.From(seed.Report));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync()); Assert.Equal(seed.Job.RowVersion, (await db.ScheduledJobs.AsNoTracking().SingleAsync()).RowVersion);
    }
}
