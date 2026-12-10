using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class OperationalDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectModelChangeOperationalDefinitionsApplyAllHttpAliasesWithoutExecuting(bool job)
    {
        const string reason = "Prueba de las rutas de configuración";
        const string code = "QA-P200-HTTP-RUTAS";
        await using var fixture = new PartialUpdateSqlFixture
        {
            AdditionalControllers = [typeof(ScheduledJobsController)],
            ConfigureServices = services =>
            {
                services.AddHttpContextAccessor();
                services.AddTransient(provider =>
                {
                    var db = provider.GetRequiredService<SataxisDbContext>();
                    var audit = PartialUpdateSqlFixture.Audit(db);
                    var actor = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
                    var queue = new ExecutionQueueService(db);
                    var tasks = new AccessChangeTaskApplicationService(db, actor, audit: audit);
                    return new ScheduledJobsController(new CrudService<ScheduledJob>(db, audit), null!,
                        new ScheduledJobService(db, queue, tasks, audit), queue);
                });
            }
        };
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var data = await SeedAsync(setup);
        data.Requester.Username = "prueba-local";
        var entityType = job ? nameof(ScheduledJob) : nameof(ReportDefinition);
        foreach (var policy in await setup.ActionGovernancePolicies.Where(x => x.EntityType == entityType).ToArrayAsync())
        {
            policy.RequiredApprovalCount = 0;
            policy.ApprovalLevels = [];
        }
        await setup.SaveChangesAsync();
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var audit = PartialUpdateSqlFixture.Audit(db);
            var actor = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
            var tasks = new AccessChangeTaskApplicationService(db, actor, audit: audit);
            return new ReportsController(new CrudService<ReportDefinition>(db, audit),
                new ReportService(db, tasks: tasks, audit: audit, currentSysUser: actor), null!);
        });
        fixture.SetRole(SysRoleCodes.IamAdministrator);

        var collection = job ? "/api/scheduledjobs" : "/api/reports";
        object create = job ? new CreateScheduledJobRequest
        {
            Code = code, Name = "Definición de prueba", JobType = "Report", ScheduleType = "Manual",
            IsEnabled = true, ParametersJson = "{}", CronExpression = "", OperationReason = reason
        } : new CreateReportDefinitionRequest { Code = code, Name = "Definición de prueba", OperationReason = reason };
        await SendAsync(HttpMethod.Post, collection, create);
        var publicId = job ? (await ReadJobAsync()).PublicId : (await ReadReportAsync()).PublicId;
        var detail = $"{collection}/{publicId:D}";
        foreach (var method in new[] { HttpMethod.Put, HttpMethod.Post, HttpMethod.Patch })
        {
            var name = $"Definición por {method.Method}";
            if (method == HttpMethod.Patch)
            {
                var version = job ? (await ReadJobAsync()).RowVersion : (await ReadReportAsync()).RowVersion;
                await SendAsync(method, detail, new { rowVersion = Convert.ToBase64String(version), changes = new { name }, operationReason = reason });
            }
            else
            {
                object request = job ? Changed(PutScheduledJobRequest.From(await ReadJobAsync()), "name", name)
                    : Changed(PutReportDefinitionRequest.From(await ReadReportAsync()), "name", name);
                await SendAsync(method, method == HttpMethod.Post ? detail + "/update" : detail, request);
            }
            Assert.Equal(name, job ? (await ReadJobAsync()).Name : (await ReadReportAsync()).Name);
        }

        if (job)
        {
            await SendAsync(HttpMethod.Post, detail + "/disable", new { operationReason = reason });
            Assert.False((await ReadJobAsync()).IsEnabled);
            await SendAsync(HttpMethod.Post, detail + "/enable", new { operationReason = reason });
            Assert.True((await ReadJobAsync()).IsEnabled);
        }
        await SendAsync(HttpMethod.Delete, detail, new { operationReason = reason });
        Assert.True(job ? (await ReadJobAsync()).IsDeleted : (await ReadReportAsync()).IsDeleted);
        var expected = job ? 7 : 5;
        Assert.Equal(expected, await setup.ModelChangeRequests.CountAsync(x => x.EntityType == entityType
            && x.Status == ModelChangeRequestStatuses.Applied && x.ExecutionQueueItemId == null));
        Assert.Equal(expected, await setup.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));
        Assert.Equal(expected, await setup.ModelChangeSnapshots.CountAsync(x => x.EffectiveJson != null));
        Assert.False(await setup.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));

        async Task SendAsync(HttpMethod method, string route, object body)
        {
            var status = await fixture.SendAsync(method, route, JsonSerializer.Serialize(body, Json));
            Assert.True(status is HttpStatusCode.OK or HttpStatusCode.Created or HttpStatusCode.Accepted, fixture.LastResponseBody);
        }

        Task<ReportDefinition> ReadReportAsync() => setup.ReportDefinitions.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Code == code);
        Task<ScheduledJob> ReadJobAsync() => setup.ScheduledJobs.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Code == code);
    }
}
