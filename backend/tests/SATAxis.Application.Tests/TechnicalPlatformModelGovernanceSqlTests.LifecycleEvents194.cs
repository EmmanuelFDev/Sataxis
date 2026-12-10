using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPlatformModelGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task PlatformLifecycleEvents194KeepOneAppliedFactAndTheExactOwners(bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var (requester, approver, _, owner) = await SeedAsync(setup);
        var recipient = new SysUser { Username = "responsable-194", PersonId = owner.Id, IsActive = true };
        setup.Add(recipient);
        setup.ActionGovernancePolicies.RemoveRange(await setup.ActionGovernancePolicies.ToArrayAsync()); await setup.SaveChangesAsync();
        await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(TechnicalPlatform));
        if (governed)
        {
            foreach (var policy in await setup.ActionGovernancePolicies.ToArrayAsync())
            { policy.ExecutionMode = ActionExecutionModes.Governed; policy.RequiredApprovalCount = 1; policy.ApprovalLevels = [new() { UserId = approver.PublicId }]; }
            await setup.SaveChangesAsync();
        }
        await using var db = new SataxisDbContext(fixture.Options, new Actor(requester));
        var service = Service(db, requester);
        var created = Assert.IsType<TechnicalPlatformResponse>((await service.CreateAsync(new("PLAT194", "Plataforma de aceptación", "Application",
            "Descripción privada", "Medium", owner.PublicId, null, null, "Development", "Active", "Motivo privado"))).Value);
        async Task Finish(int expected)
        {
            var root = await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.EntityType == nameof(TechnicalPlatform) && x.FinishedAt == null);
            if (root is not null)
            {
                Assert.Equal(expected - 1, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog" && x.ResourceId == created.Id));
                await ApproveAsync(db, approver, root); root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
                if (root.OperationType == ExecutionOperationTypes.Delete)
                    Assert.Equal(UseCaseHttpStatus.Ok, (await Lifecycle(db, requester).ApplyDeleteTechnicalPlatformByInternalIdAsync(root.EntityId!.Value, root.Id)).Status);
                else { await service.ApplyByInternalTaskIdAsync(root.Id); await service.ApplyByInternalTaskIdAsync(root.Id); }
                root.Status = ExecutionQueueStatuses.Completed; root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
            }
            var facts = await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceId == created.Id).ToArrayAsync();
            Assert.Equal(expected, facts.Length);
            foreach (var fact in facts)
            {
                Assert.Equal("ProcessResult", fact.Kind); Assert.DoesNotContain("privad", fact.Summary, StringComparison.OrdinalIgnoreCase);
                var recipients = await db.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync();
                Assert.Equal(new[] { requester.Id, recipient.Id }.OrderBy(x => x), recipients);
            }
            Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Model" && x.Kind == "ProcessResult").ToArrayAsync());
        }
        await Finish(1);
        foreach (var status in new[] { "Inactive", "Active" })
        {
            var current = await ReadAsync(db, created.Id);
            var node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(current), Json)!;
            node["status"] = status;
            node["operationReason"] = "Cambio de estado de aceptación";
            Assert.True((int)(await service.SaveAsync(created.Id, node.Deserialize<PutTechnicalPlatformRequest>(Json)!)).Status < 400);
            await Finish(status == "Inactive" ? 2 : 3);
        }
        Assert.True((int)(await Lifecycle(db, requester).DeleteTechnicalPlatformAsync(created.Id, operationReason: "Baja de aceptación")).Status < 400);
        await Finish(4);
        Assert.False(await db.TechnicalPlatforms.AnyAsync(x => x.PublicId == created.Id));
        Assert.True(await db.TechnicalPlatforms.IgnoreQueryFilters().AnyAsync(x => x.PublicId == created.Id && x.IsDeleted));
    }
}
