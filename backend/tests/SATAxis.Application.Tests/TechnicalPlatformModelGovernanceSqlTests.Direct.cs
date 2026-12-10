using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPlatformModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangePlatformPreservesOwnersAcrossApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, platform, owner) = await SeedAsync(db);
        var service = Service(db, requester);
        var created = await service.CreateLocalAsync(new("LOCAL", "Plataforma local", "Application",
            "Definición", "Medium", owner.PublicId, null, null, "Development", "Active")
            { OperationReason = "Alta local de plataforma" }, Guid.NewGuid(), default);
        var effective = Assert.IsType<TechnicalPlatformResponse>(created.Value);
        Assert.Equal("Applied", effective.GovernedTask!.ApplicationStatus);
        Assert.False(effective.CreationPending);
        Assert.Equal(owner.PublicId, effective.TechnicalOwnerPersonId);

        var before = await ReadAsync(db, platform.PublicId);
        var node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(before), Json)!.AsObject();
        node["name"] = "Cambio aprobado";
        node["technicalOwnerPersonId"] = owner.PublicId;
        node["operationReason"] = "Designación de responsable";
        var update = await service.SaveLocalAsync(platform.PublicId, node.Deserialize<PutTechnicalPlatformRequest>(Json)!,
            Guid.NewGuid(), default);
        var task = Assert.IsType<TechnicalPlatformResponse>(update.Value).GovernedTask!;
        Assert.Equal("PendingApproval", task.ApplicationStatus);
        Assert.Equal("Original", (await ReadAsync(db, platform.PublicId)).Name);
        var decision = new AccessChangeTaskApplicationService(db, new Actor(approver), audit: PartialUpdateSqlFixture.Audit(db));
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.Id);
        var result = await decision.ApproveAsync(task.Id, new("Revisado", flow.PublicId));
        Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(result.Value).ApplicationStatus);
        await using var verify = fixture.CreateContext();
        var after = await ReadAsync(verify, platform.PublicId);
        Assert.Equal("Cambio aprobado", after.Name);
        Assert.Equal(owner.PublicId, after.TechnicalOwnerPersonId);
        Assert.Equal(2, await verify.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));
        var audit = PartialUpdateSqlFixture.Audit(verify);
        var tasks = new AccessChangeTaskApplicationService(verify, new Actor(requester), audit: audit);
        var lifecycle = new TechnicalCatalogLifecycleService(verify, audit, tasks,
            new SATAxis.Infrastructure.Batch.AccessImpactPopulationQuery(verify));
        var deleted = await lifecycle.DeleteLocalTechnicalPlatformAsync(effective.Id, "Baja con responsable", Guid.NewGuid(), default);
        Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(deleted.Value).ApplicationStatus);
        Assert.True(await verify.TechnicalPlatforms.IgnoreQueryFilters().AnyAsync(x => x.PublicId == effective.Id && x.IsDeleted));
        Assert.Equal(3, await verify.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
    }
}
