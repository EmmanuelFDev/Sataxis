using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessProcessGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeHttpHistoryKeepsClosedAndFailedProposalsSearchable()
    {
        SysUser reader = null!;
        await using var fixture = new PartialUpdateSqlFixture
        {
            ConfigureServices = services => services.AddScoped<IUserNotificationCenterService>(provider =>
                new UserNotificationCenterService(provider.GetRequiredService<SataxisDbContext>(), new Actor(reader)))
        };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db);
        reader = data.Requester;
        var audit = PartialUpdateSqlFixture.Audit(db);
        var model = Service(db, data);

        var rejected = await ProposeAsync(model, "Propuesta Rechazada");
        var workflow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == rejected.Id);
        var approver = new AccessChangeTaskApplicationService(db, new Actor(data.Approver), audit: audit);
        Assert.Equal(UseCaseHttpStatus.Ok, (await approver.RejectAsync(rejected.Id, new("Revisar alcance", workflow.PublicId))).Status);

        var cancelled = await ProposeAsync(model, "Propuesta Cancelada");
        var requester = new AccessChangeTaskApplicationService(db, new Actor(data.Requester), audit: audit);
        Assert.Equal(UseCaseHttpStatus.Ok, (await requester.RevertAsync(cancelled.Id, "Retiro de la propuesta")).Status);

        var policy = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.UpdateAttributes);
        policy.RequiredApprovalCount = 0;
        policy.ApprovalLevels = [];
        var legacy = new ExecutionQueueItem
        {
            EntityType = nameof(BusinessProcess), EntityId = data.Type.Id, OperationType = ExecutionOperationTypes.UpdateAttributes,
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, Status = ExecutionQueueStatuses.Cancelled
        };
        db.Add(legacy);
        await db.SaveChangesAsync();

        await using var failDb = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(new RejectConcurrentProcessUpdate(data.Type.Code)).Options);
        var failed = await ProposeAsync(Service(failDb, data), "Nuevo");
        Assert.Equal(ModelChangeRequestStatuses.Failed, failed.ApplicationStatus);

        await fixture.StartAsync(provider =>
        {
            var context = provider.GetRequiredService<SataxisDbContext>();
            return new AccessChangeTasksController(new AccessChangeTaskApplicationService(context, new Actor(reader),
                audit: PartialUpdateSqlFixture.Audit(context)), null!);
        });
        const string collection = "/api/accesschangetasks";
        using (var anonymous = await fixture.Client.GetAsync(collection))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        fixture.SetRole(SysRoleCodes.IamAdministrator);

        var page1 = await ReadPageAsync("status=Cancelled&page=1&pageSize=1&sortBy=createdAt&sortDir=desc");
        var page2 = await ReadPageAsync("status=Cancelled&page=2&pageSize=1&sortBy=createdAt&sortDir=desc");
        Assert.Equal(2, page1.Total);
        Assert.Equal(2, page2.Total);
        Assert.Equal(1, page1.Page);
        Assert.Equal(2, page2.Page);
        Assert.Equal(legacy.PublicId, Assert.Single(page1.Items).Id);
        Assert.Equal(cancelled.Id, Assert.Single(page2.Items).Id);

        await AssertHistoryAsync("Rejected", rejected.Id, ModelChangeRequestStatuses.Rejected, "Propuesta Rechazada");
        await AssertHistoryAsync("Cancelled", cancelled.Id, ModelChangeRequestStatuses.Withdrawn, "Propuesta Cancelada");
        await AssertHistoryAsync("Failed", failed.Id, ModelChangeRequestStatuses.Failed, "Nuevo");
        Assert.Equal(rejected.Id, Assert.Single((await ReadPageAsync("search=Propuesta%20Rechazada")).Items).Id);
        Assert.Equal("Original", await db.BusinessProcesses.Where(x => x.Id == data.Type.Id).Select(x => x.Name).SingleAsync());

        async Task<AccessChangeTaskDto> ProposeAsync(BusinessProcessModelService service, string name)
        {
            var command = new PutBusinessProcessRequest
            {
                RowVersion = data.Type.RowVersion, Code = data.Type.Code, Name = name,
                Description = data.Type.Description, Status = data.Type.Status, OperationReason = "Cambio solicitado"
            };
            var result = await service.SaveLocalAsync(data.Type.PublicId, command, Guid.NewGuid(), default);
            return Assert.IsType<AccessChangeTaskDto>(Assert.IsType<BusinessProcessResponse>(result.Value).GovernedTask);
        }

        async Task<AccessChangeOperationalPage> ReadPageAsync(string query) => Assert.IsType<AccessChangeOperationalPage>(
            await fixture.Client.GetFromJsonAsync<AccessChangeOperationalPage>($"{collection}?entityType=BusinessProcess&{query}"));

        async Task AssertHistoryAsync(string filter, Guid id, string expectedStatus, string expectedProposal)
        {
            var row = Assert.Single((await ReadPageAsync($"status={filter}&search={id:D}&sortBy=status")).Items);
            Assert.Equal(id, row.Id);
            Assert.Equal(expectedStatus, row.ApplicationStatus);
            var detail = Assert.IsType<AccessChangeTaskDto>(await fixture.Client.GetFromJsonAsync<AccessChangeTaskDto>($"{collection}/{id:D}"));
            Assert.Equal(expectedStatus, detail.ApplicationStatus);
            Assert.Null(detail.WorkerJobId);
            Assert.Equal("Cambio solicitado", detail.ChangeContext!.RequestReason);
            Assert.Contains("Original", detail.Snapshot!.BeforeJson);
            Assert.Contains(expectedProposal, detail.Snapshot.AfterJson);
            Assert.Null(detail.Snapshot.EffectiveJson);
        }
    }
}
