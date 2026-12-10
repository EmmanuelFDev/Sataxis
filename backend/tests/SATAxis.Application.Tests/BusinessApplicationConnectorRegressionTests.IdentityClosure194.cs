using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationConnectorRegressionTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("fail", "EXTERNAL_IDENTITY_QUERY_FAILED")]
    [InlineData("missing-configuration", "EXTERNAL_IDENTITY_CONFIGURATION_MISSING")]
    public async Task FailedIdentityRead194CanCloseFollowUpWithTypedEvidenceAndNoRepeatedAccess(string mode, string code)
        => await VerifyGovernedIdentityFailureAsync(mode, code, ExecutionQueueTypes.AccessRemediationExecution, closeFollowUp: true);

    private static async Task VerifyFailedIdentityReadClosureAsync(SataxisDbContext db, Person person, long failedId)
    {
        var actor = new SysUser { Username = "identity-closure194" };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator };
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(Person), EntityId = person.Id, EntitySequence = 1,
            Status = ExecutionQueueStatuses.Completed, Attempts = 1, FinishedAt = DateTimeOffset.UtcNow };
        db.AddRange(actor, role, root); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = actor.Id, SysRoleId = role.Id });
        var failed = await db.ExecutionQueueItems.SingleAsync(x => x.Id == failedId);
        failed.ParentExecutionQueueItemId = root.Id;
        await db.SaveChangesAsync();
        var resources = await db.ExecutionQueueItemResources.Where(x => x.ExecutionQueueItemId == failedId).ToArrayAsync();
        Assert.NotEmpty(resources);
        var versions = resources.ToDictionary(x => x.Id, x => x.RowVersion.ToArray());
        var originalResult = failed.ResultJson; var taskCount = await db.AccessRemediationTasks.CountAsync();
        var runs = await db.AutomatedRemediationRuns.CountAsync();
        var facts = await db.NotificationOccurrences.CountAsync(); var copies = await db.UserNotifications.CountAsync();
        var queue = new ExecutionQueueService(db, new IdentityClosureActor(actor.PublicId), PartialUpdateSqlFixture.Audit(db));
        var before = (await queue.GetAsync(root.PublicId))!;
        var result = (await queue.RecoverOperabilityAsync(root.PublicId, new(before.RowVersion, "Consulta fallida revisada; continuar sin repetir accesos", true)
            { CloseFollowUp = true, ScopeVersion = before.AdministrativeClosureScopeVersion }))!;
        Assert.NotNull(result.OperationalRecovery); Assert.NotNull(result.AdministrativeClosure);
        db.ChangeTracker.Clear();
        var preserved = await db.ExecutionQueueItems.SingleAsync(x => x.Id == failedId);
        Assert.Equal(ExecutionQueueStatuses.Failed, preserved.Status); Assert.Equal(1, preserved.Attempts);
        Assert.True(AccessRemediationExecutionPolicy.HasConfirmedNoExternalEffects(preserved.ResultJson));
        var closureLog = (await db.ExecutionQueueItemLogs.Where(x => x.ExecutionQueueItemId == failedId)
            .Select(x => x.DetailsJson).ToArrayAsync()).Single(x => x.Contains("ResultBeforeClosure"));
        Assert.Equal(originalResult, JsonDocument.Parse(closureLog).RootElement.GetProperty("ResultBeforeClosure").GetString());
        foreach (var resource in await db.ExecutionQueueItemResources.IgnoreQueryFilters().Where(x => x.ExecutionQueueItemId == failedId).ToArrayAsync())
        { Assert.False(resource.IsDeleted); Assert.Equal(versions[resource.Id], resource.RowVersion); }
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync()); Assert.Equal(taskCount, await db.AccessRemediationTasks.CountAsync());
        Assert.Equal(runs, await db.AutomatedRemediationRuns.CountAsync());
        Assert.Equal(facts, await db.NotificationOccurrences.CountAsync()); Assert.Equal(copies, await db.UserNotifications.CountAsync());
    }

    private sealed record IdentityClosureActor(Guid Id) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => Id; public string Username => "identity-closure194";
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator];
        public string IpAddress => ""; public string UserAgent => "Pruebas de consulta y cierre";
        public string CorrelationId => "identity-closure194"; public string RequestPath => ""; public string HttpMethod => "";
    }
}
