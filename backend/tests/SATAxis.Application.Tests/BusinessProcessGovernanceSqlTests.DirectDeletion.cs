using System.Net;
using System.Net.Http.Json;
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

public sealed partial class BusinessProcessGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectModelChangeDeletionBusinessProcess(bool legacyRoute)
    {
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services => services.AddHttpContextAccessor()
        };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var data = await SeedAsync(db);
        await fixture.StartAsync(provider =>
        {
            var context = provider.GetRequiredService<SataxisDbContext>();
            var current = new CurrentSysUserService(provider.GetRequiredService<IHttpContextAccessor>());
            var actor = new LocalModelChangeTestActor(data.Requester) { ModelSubmissionKey = current.ModelSubmissionKey };
            var writer = PartialUpdateSqlFixture.Audit(context);
            var boundary = new RelationshipPublicBoundaryService(context);
            var tasks = new AccessChangeTaskApplicationService(context, actor, audit: writer);
            var lifecycle = new FormalOrganizationLifecycleService(context, writer, boundary, tasks);
            return new BusinessProcessesController(new CrudService<BusinessProcess>(context, writer), null!,
                lifecycle, boundary, null!, null!);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var route = $"/api/businessprocesses/{data.Type.PublicId}";
        using var response = await fixture.Client.SendAsync(new HttpRequestMessage(
            legacyRoute ? HttpMethod.Post : HttpMethod.Delete, legacyRoute ? route + "/delete" : route)
        {
            Content = JsonContent.Create(new { operationReason = "Baja de catálogo" })
        });
        Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var task = Assert.IsType<AccessChangeTaskDto>(await response.Content.ReadFromJsonAsync<AccessChangeTaskDto>());
        Assert.Equal("PendingApproval", task.ApplicationStatus);
        Assert.Null(task.WorkerJobId);
        await using (var reader = fixture.CreateContext())
        {
            var pending = await new RelationshipPublicBoundaryService(reader)
                .ToResponseAsync(await reader.BusinessProcesses.SingleAsync(x => x.Id == data.Type.Id), default);
            Assert.True(pending.DeletionPending);
            Assert.Equal(task.Id, pending.DeletionTaskId);
            var ordered = SATAxis.Infrastructure.Services.OrganizationCatalogDisplayOrdering.Apply(
                reader.BusinessProcesses, reader, "deletionPending", "asc", nameof(BusinessProcess));
            Assert.Contains(await ordered.ToListAsync(), x => x.Id == data.Type.Id);
        }
        {
            var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.Id);
            var decisions = new AccessChangeTaskApplicationService(db, new Actor(data.Approver), audit: audit);
            var decision = await decisions.ApproveAsync(task.Id, new("Revisado", flow.PublicId));
            task = Assert.IsType<AccessChangeTaskDto>(decision.Value);
        }
        Assert.Equal("Applied", task.ApplicationStatus);
        Assert.True(await db.Set<BusinessProcess>().AsNoTracking().IgnoreQueryFilters().AnyAsync(x => x.Id == data.Type.Id && x.IsDeleted));
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
        var request = await verify.ModelChangeRequests.Include(x => x.Snapshot).SingleAsync();
        Assert.Equal("Applied", request.Status);
        Assert.NotNull(request.Snapshot.EffectiveJson);
        Assert.Null(request.Snapshot.ApplicationCheckpointJson);
    }
}
