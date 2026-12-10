using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompletionKeepsMinimumProfilePresentAndItsDeviationOpen(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role);
        await using var db = fixture.CreateContext();
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var deviation = new AccessDeviation
        {
            DeviationNumber = "DES-" + Guid.NewGuid().ToString("N"), DeviationType = AccessDeviationTypes.UnauthorizedAccess,
            Status = AccessDeviationStatuses.PendingRemediation, AccountId = task.AccountId,
            BusinessApplicationId = task.BusinessApplicationId, ConnectorId = task.ConnectorId,
            TechnicalRoleId = task.TechnicalRoleId, TechnicalPermissionId = task.TechnicalPermissionId,
            SourceDetectedAt = DateTimeOffset.UtcNow.AddMinutes(-2), SourceEvidenceAt = DateTimeOffset.UtcNow.AddMinutes(-2)
        };
        db.Add(deviation); await db.SaveChangesAsync();
        task.AccessDeviationId = deviation.Id; await db.SaveChangesAsync();
        var completion = new AccessImpactService.AccessRemediationCompletion(
            AccessImpactService.CompletionAuthority(task), seed.AccountId, async (current, ct) =>
            {
                var state = new TechnicalAccessAssignmentStateService(db);
                if (role)
                    await state.RecordVerifiedRoleStateAsync(seed.AccountId, null, seed.AccessId, true, null, "mínimo-conservado", ct);
                else
                    await state.RecordVerifiedPermissionStateAsync(seed.AccountId, null, seed.AccessId, true, null, "mínimo-conservado", ct);
                current.Status = AccessRemediationStatuses.Verified;
                current.VerifiedAt = DateTimeOffset.UtcNow;
                current.ResultSummary = "Se conservó el perfil mínimo; no se revocó el acceso.";
            }) { RequestedAccessRetained = true, ExternalMutationPossible = false };
        await Service(db).PersistAccessRemediationCompletionAsync(seed.TaskId, completion, Request(seed), Owner(seed), CreateRun);
        await using var check = fixture.CreateContext();
        Assert.Equal("Present", await ObservedAsync(check, seed));
        var saved = await check.AccessDeviations.SingleAsync(x => x.Id == deviation.Id);
        Assert.Equal(AccessDeviationStatuses.PendingRemediation, saved.Status);
        Assert.Equal(AccessDeviationStatuses.PendingRemediation, (await check.AccessDeviationCases.SingleAsync(x => x.Id == saved.AccessDeviationCaseId)).Status);
        Assert.Contains("no se revocó", (await check.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).ResultSummary);
    }
}
