using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("approval")]
    [InlineData("permission")]
    [InlineData("role")]
    public async Task SapReadStopsWhenAuthorityOrSharedAccessChanges(string change)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        using var target = new SapTarget();
        var seed = await ConfigureSapTaskAsync(fixture, target, false);
        target.HoldRead();
        await using var worker = fixture.CreateContext();
        var execution = SapService(worker).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        try
        {
            await target.WaitUntilEnteredAsync();
            Assert.Equal(0, target.Attempts);
            await using var other = fixture.CreateContext();
            if (change == "approval")
                Assert.Equal(1, await other.AccessRemediationTasks.Where(x => x.Id == seed.TaskId)
                    .ExecuteUpdateAsync(update => update.SetProperty(x => x.RequiredApprovalCount, 1)));
            else
                await AddSapAliasAsync(other, seed, change == "role");
        }
        finally { target.Release(); }

        if (change == "approval")
        {
            var conflict = await Assert.ThrowsAsync<SataxisExecutionException>(() => execution);
            Assert.Contains("RequiredApprovalCount", conflict.Message);
            using var failure = JsonDocument.Parse(conflict.ResultJson!);
            Assert.False(failure.RootElement.GetProperty("externalMutationStarted").GetBoolean());
        }
        else
        {
            var result = await execution;
            Assert.NotNull(result);
            Assert.Equal(AccessRemediationStatuses.Failed, result.Status);
            Assert.Contains("otro origen", result.ErrorMessage);
        }
        Assert.Equal(0, target.Attempts);
        Assert.Contains(target.Roles, x => x.RoleName == "Z_OBJETIVO");
        await using var check = fixture.CreateContext();
        Assert.Empty(await check.Set<SapRoleWriteAttempt>().ToListAsync());
        var saved = await check.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(AccessRemediationStatuses.Failed, saved.Status);
        if (change == "approval") Assert.Equal(1, saved.RequiredApprovalCount);
        using var outcome = JsonDocument.Parse(saved.ResultSummary);
        Assert.False(outcome.RootElement.GetProperty("externalMutationStarted").GetBoolean());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task SapReadRechecksTheApprovedAccessBeforeSending(bool role, bool grant)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        using var target = new SapTarget();
        if (grant) target.RemoveTarget();
        var seed = await ConfigureSapTaskAsync(fixture, target, role);
        var source = TechnicalAccessAssignmentSourceContext.Justification("Manual", "origen-p195", "Origen independiente");
        await using var setup = fixture.CreateContext();
        var task = await setup.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        if (grant)
        {
            task.RemediationType = role ? "GovernedRoleGrant" : "GovernedPermissionGrant";
            task.RecommendedAction = "Grant";
            task.AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(new[] { source });
            if (!role) setup.Add(new TechnicalPermissionOperation
                { TechnicalPermissionId = seed.AccessId, OperationType = "Grant", ExecutionMode = "InheritConnector" });
            await setup.SaveChangesAsync();
            await SetSourceAsync(true);
        }

        target.HoldRead();
        await using var worker = fixture.CreateContext();
        var execution = SapService(worker).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
        try
        {
            await target.WaitUntilEnteredAsync();
            Assert.Equal(0, target.Attempts);
            await SetSourceAsync(!grant);
        }
        finally { target.Release(); }

        var result = await execution;
        Assert.NotNull(result);
        Assert.Equal(0, target.Attempts);
        Assert.Equal(AccessRemediationStatuses.Cancelled, result.Status);
        Assert.Equal(!grant, target.Roles.Any(x => x.RoleName == "Z_OBJETIVO"));
        await using var check = fixture.CreateContext();
        Assert.Empty(await check.Set<SapRoleWriteAttempt>().ToListAsync());
        var saved = await check.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(AccessRemediationStatuses.Cancelled, saved.Status);
        using var outcome = JsonDocument.Parse(saved.ResultSummary);
        Assert.False(outcome.RootElement.GetProperty("externalMutationStarted").GetBoolean());
        Assert.Single(await check.AutomatedRemediationRuns.Where(x => x.AccessRemediationTaskId == seed.TaskId
            && x.Status == AccessRemediationStatuses.Cancelled).ToListAsync());

        async Task SetSourceAsync(bool active)
        {
            await using var other = fixture.CreateContext();
            if (!active)
            {
                var until = DateTimeOffset.UtcNow;
                var expired = role
                    ? await other.AccountTechnicalRoleAssignmentSources.Where(x => x.SourceReference == source.SourceReference)
                        .ExecuteUpdateAsync(update => update.SetProperty(x => x.ValidUntil, until))
                    : await other.AccountTechnicalPermissionAssignmentSources.Where(x => x.SourceReference == source.SourceReference)
                        .ExecuteUpdateAsync(update => update.SetProperty(x => x.ValidUntil, until));
                Assert.Equal(1, expired);
                return;
            }
            var state = new TechnicalAccessAssignmentStateService(other);
            TechnicalAccessAssignmentSourceContext[] sources = [source];
            if (role) await state.SynchronizeRoleJustificationsAsync(seed.AccountId, task.ApplicationConnectorAccountRecipientId,
                seed.AccessId, sources, "Cambio de origen durante lectura");
            else await state.SynchronizePermissionJustificationsAsync(seed.AccountId, task.ApplicationConnectorAccountRecipientId,
                seed.AccessId, sources, "Cambio de origen durante lectura");
            await other.SaveChangesAsync();
        }
    }
}
