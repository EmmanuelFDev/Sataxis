using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PersonAttributeGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("PATCH", false)]
    [InlineData("PUT", false)]
    [InlineData("POST", false)]
    [InlineData("PUT", true)]
    public async Task PublicProfileWritesKeepAttributesPendingUntilApprovalAndTheRealHandlerAppliesThem(string method, bool tree)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, person) = await SeedAsync(db, false);
        if (tree)
            await fixture.StartAsync(provider => new OrganizationTreePersonProfileController(new PersonProfileApplicationService(
                provider.GetRequiredService<SataxisDbContext>(), null!, NullLogger<PersonProfileApplicationService>.Instance,
                Tasks(provider.GetRequiredService<SataxisDbContext>(), requester))));
        else
            await fixture.StartAsync(provider =>
            {
                var scoped = provider.GetRequiredService<SataxisDbContext>();
                return new PersonsController(new CrudService<Person>(scoped, PartialUpdateSqlFixture.Audit(scoped)), null!,
                    new PersonPublicBoundaryService(scoped), null!, null!, null!, Tasks(scoped, requester), Formal(scoped), null!, null!);
            });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var route = tree ? $"/api/organizationtree/personprofile/{person.PublicId}" : $"/api/persons/{person.PublicId}";
        object request;
        if (tree)
            request = new PutPersonProfileRequest { RowVersion = person.RowVersion, FirstName = person.FirstName, LastName = person.LastName,
                Email = person.Email, EmploymentType = person.EmploymentType, EmploymentStatus = person.EmploymentStatus,
                CompanyId = null, CostCenterId = null, Notes = "Pendiente HTTP", OperationReason = "Validar la modificación de ficha por HTTP" };
        else if (method == "PATCH") request = new { person.RowVersion, OperationReason = "Validar la modificación de ficha por HTTP", Changes = new { Notes = "Pendiente HTTP" } };
        else
        {
            var put = JsonSerializer.SerializeToNode(PutPersonRequest.From(await new PersonPublicBoundaryService(db).ToResponseAsync(person)),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            put["notes"] = "Pendiente HTTP";
            put["operationReason"] = "Validar la modificación de ficha por HTTP";
            request = put;
            if (method == "POST") route += "/update";
        }
        Assert.Equal(HttpStatusCode.Accepted, await fixture.SendAsync(new HttpMethod(method), route,
            JsonSerializer.Serialize(request, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        db.ChangeTracker.Clear();
        Assert.Equal("", (await db.Persons.SingleAsync()).Notes);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(ExecutionQueueTypes.FormalOrganizationLifecycle, task.JobType);
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo ficha", flow.PublicId))).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, requester).ApplyNowAsync(new([task.PublicId]))).Status);
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var item = await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id);
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, Formal(db), null!, null!, null!);
        var context = new ExecutionQueueJobContext(item!, QueuePayload.Parse(item!.PayloadJson), new ProfileQueueRuntime());
        Assert.NotNull(await handler.HandleAsync(context, default));
        Assert.NotNull(await handler.HandleAsync(context, default));
        await using var check = fixture.CreateContext();
        Assert.Equal("Pendiente HTTP", (await check.Persons.SingleAsync()).Notes);
        Assert.Single(await check.ExecutionQueueItems.ToArrayAsync());
        Assert.NotNull((await check.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Empty(await check.AccessRemediationTasks.ToArrayAsync());
    }

    private sealed class ProfileQueueRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken,
            string? checkpointToken = null) => Task.CompletedTask;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
