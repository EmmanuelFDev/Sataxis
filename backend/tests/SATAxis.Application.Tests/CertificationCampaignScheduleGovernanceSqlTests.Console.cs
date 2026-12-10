using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Api.Controllers;
using SATAxis.Domain.Entities;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationCampaignScheduleGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConsoleExecutionSubmitsDraftActivationAndRawRuntimeCannotBypassItsApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        var runtime = new CertificationCampaignApplicationService(db, null!, PartialUpdateSqlFixture.Audit(db), null!, null!, new Actor(seed.Requester), tasks: new AccessChangeTaskApplicationService(db, new Actor(seed.Requester)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => runtime.GetExecutionQueuePlanAsync(seed.Campaign.PublicId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => runtime.ExecuteAsync(seed.Campaign.PublicId, "Prueba de frontera"));
        Assert.Empty(await db.CertificationCampaignRuns.ToArrayAsync());
        await fixture.StartAsync(_ => new CertificationCampaignOperationsController(runtime, new ExecutionQueueService(db, new Actor(seed.Requester)),
            workbench: Service(db, seed.Requester)));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        Assert.Equal(HttpStatusCode.Accepted, await fixture.SendAsync(HttpMethod.Post, $"/api/certificationcampaigns/{seed.Campaign.PublicId}/execute", "{\"reason\":\"Ejecutar revisión manual de prueba\"}"));
        using var receipt = JsonDocument.Parse(fixture.LastResponseBody);
        Assert.Equal(JsonValueKind.Null, receipt.RootElement.GetProperty("queueItem").ValueKind);
        var taskId = receipt.RootElement.GetProperty("governedTask").GetProperty("id").GetGuid();
        var task = await db.ExecutionQueueItems.SingleAsync(); Assert.Equal(taskId, task.PublicId);
        Assert.Equal(ExecutionOperationTypes.RunManually, task.OperationType);
        Assert.Equal(CertificationCampaignStatuses.Draft, seed.Campaign.Status);
        Assert.Equal(HttpStatusCode.Conflict, await fixture.SendAsync(HttpMethod.Post, $"/api/certificationcampaigns/{seed.Campaign.PublicId}/execute", "{}"));
        db.Add(new ActionGovernancePolicy { Code = "DELETE", Name = "Baja inmediata de prueba", EntityType = nameof(CertificationCampaign),
            OperationType = ExecutionOperationTypes.Delete, ExecutionMode = ActionExecutionModes.Immediate, Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await runtime.DeleteCampaignAsync(seed.Campaign.PublicId)).Status);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => runtime.GetExecutionQueuePlanAsync(seed.Campaign.PublicId));
    }
}
