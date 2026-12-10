using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessProcessGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task DirectModelChangeHttpFollowsAllDispatchAndApprovalCombinations(bool manual, bool approval)
    {
        await using var fixture = new PartialUpdateSqlFixture
        {
            AdditionalControllers = [typeof(OrganizationTreeAdminController)],
            ConfigureServices = services =>
            {
                services.AddHttpContextAccessor();
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.Configure<MvcOptions>(options => options.Filters.Add<ModelSubmissionFilter>());
                services.AddScoped<ICurrentSysUserService, CurrentSysUserService>();
                services.AddScoped<IAuditWriter>(s => new AuditWriter(s.GetRequiredService<SataxisDbContext>(),
                    s.GetRequiredService<ICurrentSysUserService>(), NullLogger<AuditWriter>.Instance));
                services.AddScoped<IAccessChangeTaskApplicationService>(s => new AccessChangeTaskApplicationService(
                    s.GetRequiredService<SataxisDbContext>(), s.GetRequiredService<ICurrentSysUserService>(),
                    audit: s.GetRequiredService<IAuditWriter>()));
                services.AddTransient(s => new OrganizationTreeAdminController(new OrganizationTreeAdministrationService(
                    s.GetRequiredService<SataxisDbContext>(), null!, s.GetRequiredService<IAccessChangeTaskApplicationService>(),
                    s.GetRequiredService<IAuditWriter>())));
            },
            ApplyPublicIdentifierResponseFilter = true
        };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db, approval);
        data.Requester.Username = "prueba-local";
        var unitType = new OrganizationUnitType { Code = "UNIDAD", Name = "Unidad", Status = "Active" };
        if (!await db.Companies.AnyAsync(x => x.PublicId == DefaultCompanyDefinition.PublicId))
            db.Companies.Add(new Company { PublicId = DefaultCompanyDefinition.PublicId, Code = "DEFAULT-COMPANY",
                Name = "Empresa predeterminada", LegalName = "Empresa predeterminada" });
        db.AddRange(unitType, new SystemParameter { Key = WorkerDispatchParameterKeys.AccessModelChange,
            Value = manual ? WorkerDispatchModes.Manual : WorkerDispatchModes.AutomaticAfterApproval },
            new ActionGovernancePolicy { Code = "ALTA_UNIDAD", Name = "Alta Unidad", EntityType = nameof(OrganizationUnit),
                OperationType = ExecutionOperationTypes.Create,
                ExecutionMode = approval ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate,
                Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = approval ? 1 : 0,
                ApprovalLevels = approval ? [new() { UserId = data.Approver.PublicId }] : [] });
        await db.SaveChangesAsync();

        await fixture.StartAsync(s =>
        {
            var context = s.GetRequiredService<SataxisDbContext>();
            var audit = s.GetRequiredService<IAuditWriter>();
            var tasks = s.GetRequiredService<IAccessChangeTaskApplicationService>();
            var crud = new CrudService<BusinessProcess>(context, audit);
            var boundary = new RelationshipPublicBoundaryService(context);
            return new BusinessProcessesController(crud, null!, new FormalOrganizationLifecycleService(context, audit, boundary, tasks),
                boundary, null!, new BusinessProcessModelService(context, crud, boundary, tasks, audit));
        });
        fixture.SetRole(SysRoleCodes.IamAdministrator);
        using var post = new HttpRequestMessage(HttpMethod.Post, "/api/businessprocesses")
        {
            Content = JsonContent.Create(new SaveBusinessProcessRequest(null, "MATRIZ-API", "Proceso local", "", "Active",
                "Alta local de prueba"))
        };
        post.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
        using var localResponse = await fixture.Client.SendAsync(post);
        Assert.True(localResponse.IsSuccessStatusCode, await localResponse.Content.ReadAsStringAsync());
        using var workerResponse = await fixture.Client.PostAsJsonAsync("/api/organizationtree/admin/nodes",
            new OrganizationTreeNodeCommand("MATRIZ-WORKER", "Unidad por Worker", "", "Active", unitType.PublicId, null, null, null,
                OperationReason: "Alta por Worker de prueba"));
        Assert.True(workerResponse.IsSuccessStatusCode, await workerResponse.Content.ReadAsStringAsync());

        async Task<BusinessProcess> ReadProcessAsync() => await db.BusinessProcesses.AsNoTracking().SingleAsync(x => x.Code == "MATRIZ-API");
        async Task<OrganizationUnit> ReadUnitAsync() => await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Code == "MATRIZ-WORKER");
        var local = await db.ModelChangeRequests.AsNoTracking().SingleAsync();
        var job = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.JobType != ExecutionQueueTypes.Notification);
        Assert.Null(local.ExecutionQueueItemId);
        Assert.Equal(approval ? "Inactive" : "Active", (await ReadProcessAsync()).Status);
        Assert.True((await ReadUnitAsync()).CreationPending);
        Assert.Equal(ExecutionOperationTypes.Create, job.OperationType);
        var queue = new ExecutionQueueService(db);

        if (approval)
        {
            Assert.Equal(ModelChangeRequestStatuses.PendingApproval, local.Status);
            Assert.Equal(ExecutionQueueStatuses.Paused, job.Status);
            Assert.Null(await queue.ClaimNextAsync("matriz", TimeSpan.FromMinutes(2)));
            await using var voteDb = fixture.CreateContext();
            var decisions = new AccessChangeTaskApplicationService(voteDb, new Actor(data.Approver), audit: PartialUpdateSqlFixture.Audit(voteDb));
            foreach (var id in new[] { local.PublicId, job.PublicId })
            {
                var flow = await voteDb.ApprovalWorkflows.SingleAsync(x => x.SourceId == id);
                Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(id, new("Aprobado", flow.PublicId))).Status);
            }
        }

        Assert.Equal("Active", (await ReadProcessAsync()).Status);
        var applied = await db.ModelChangeRequests.AsNoTracking().SingleAsync();
        Assert.Equal(ModelChangeRequestStatuses.Applied, applied.Status);
        Assert.Null(applied.ExecutionQueueItemId);
        Assert.Single(await db.ModelChangeAttempts.AsNoTracking().Where(x => x.Result == "Applied").ToArrayAsync());
        job = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == job.Id);
        Assert.Equal(manual ? ExecutionQueueStatuses.Paused : ExecutionQueueStatuses.Queued, job.Status);
        Assert.Null(job.StartedAt);
        Assert.True((await ReadUnitAsync()).CreationPending);
        if (manual)
        {
            using var result = JsonDocument.Parse(job.ResultJson);
            Assert.Equal(WorkerDispatchStatuses.WaitingManual,
                result.RootElement.GetProperty("workerDispatch").GetProperty("status").GetString());
            Assert.Null(await queue.ClaimNextAsync("matriz", TimeSpan.FromMinutes(2)));
            var requesterActions = new AccessChangeTaskApplicationService(db, new Actor(data.Requester));
            Assert.Equal(UseCaseHttpStatus.Ok, (await requesterActions.ApplyNowAsync(new([job.PublicId]))).Status);
        }

        var claimed = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("matriz", TimeSpan.FromMinutes(2)));
        Assert.Equal(job.PublicId, claimed.PublicId);
        var workerActions = new AccessChangeTaskApplicationService(db, new Actor(data.Requester));
        await new OrganizationTreeAdministrationService(db, null!, workerActions, PartialUpdateSqlFixture.Audit(db))
            .ApplyModelByInternalTaskIdAsync(claimed.Id);
        var completed = await queue.CompleteOwnedByInternalIdAsync(claimed.Id, "matriz", new(true) { ExpectedAttempt = claimed.Attempts });
        Assert.Equal(ExecutionQueueStatuses.Completed, completed?.Status);
        Assert.Equal("Active", (await ReadUnitAsync()).Status);
        Assert.False((await ReadUnitAsync()).CreationPending);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.ParentExecutionQueueItemId == claimed.Id));
        Assert.Single(await db.AccessChangeEntitySnapshots.Where(x => x.ExecutionQueueItemId == job.Id && x.AppliedAt != null).ToArrayAsync());
    }
}
