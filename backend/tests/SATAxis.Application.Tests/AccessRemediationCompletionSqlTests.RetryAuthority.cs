using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ObsoleteGrantDoesNotForgetAnEarlierIdempotentButUnresolvedAttempt()
        => await ObsoleteGrantKeepsPreviousEvidenceAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ObsoleteGrantWithConfirmedRollbackCanCancelWithoutLosingHistory()
        => await ObsoleteGrantKeepsPreviousEvidenceAsync(true);

    private static async Task ObsoleteGrantKeepsPreviousEvidenceAsync(bool rolledBack)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using (var setup = fixture.CreateContext())
        {
            var task = await setup.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            task.RemediationType = "GovernedPermissionGrant";
            task.RecommendedAction = "Grant";
            task.ResultSummary = JsonSerializer.Serialize(new { externalMutationStarted = true,
                retryEvidence = new AccessRetryEvidence(1, true, true, !rolledBack, rolledBack ? true : null) { IdempotentReplaySafe = true } });
            // El modelo ya no espera este permiso. La repetibilidad no concede esa autoridad.
            setup.Add(new TechnicalPermissionOperation { TechnicalPermissionId = seed.AccessId, OperationType = "Grant", ExecutionMode = "Automatic" });
            await setup.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!);
            var result = await service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
            Assert.NotNull(result);
            Assert.Equal(rolledBack ? AccessRemediationStatuses.Cancelled : AccessRemediationStatuses.Failed, result.Status);
            using var json = JsonDocument.Parse(result.ResultJson);
            Assert.True(json.RootElement.GetProperty("externalMutationStarted").GetBoolean());
            Assert.Equal(!rolledBack, AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(3, result.ResultJson));
            Assert.False(AccessRemediationExecutionPolicy.CanRetryAutomatically(result.Status, result.ResultJson));
        }
        await using (var check = fixture.CreateContext())
        {
            Assert.Equal(0, await check.Set<PlatformAccessChangeEvidence>().CountAsync(x => x.AccessRemediationTaskId == seed.TaskId));
            var task = await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            Assert.Equal(!rolledBack, AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(3, task.ResultSummary));
        }
    }
}
