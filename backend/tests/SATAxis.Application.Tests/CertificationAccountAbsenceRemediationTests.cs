using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationAccountAbsenceRemediationTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public async Task ConfirmedAbsentAccountCannotCreateOrReuseGrantRemediation(
        bool fromItem, bool automatic, bool existingTask)
    {
        // Se prueba la decisión sobre evidencia congelada antes de escribir o despachar.
        // InMemory no acredita restricciones, transacciones ni concurrencia SQL.
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("certification-absence-remediation-" + Guid.NewGuid().ToString("N"))
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);
        var campaign = new CertificationCampaign();
        db.CertificationCampaigns.Add(campaign);
        await db.SaveChangesAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id };
        db.CertificationCampaignRuns.Add(run);
        await db.SaveChangesAsync();
        var item = new CertificationItem
        {
            CertificationCampaignId = campaign.Id,
            CertificationCampaignRunId = run.Id,
            AccessKind = CertificationAccessKinds.TechnicalPermission,
            AccessComparisonResult = CertificationAccessComparisonResults.Missing,
            AccessEvaluationEvidenceJson = JsonSerializer.Serialize(new
            {
                evaluationReasonCode = CertificationEvaluationReasonCodes.ExternalAccountAbsent
            })
        };
        db.CertificationItems.Add(item);
        await db.SaveChangesAsync();
        var deviation = new AccessDeviation
        {
            CertificationCampaignId = campaign.Id,
            CertificationItemId = item.Id,
            DeviationType = AccessDeviationTypes.MissingRequiredAccess,
            RecommendedAction = "ResolveExternalAccountAndRecapture"
        };
        db.AccessDeviations.Add(deviation);
        await db.SaveChangesAsync();
        if (existingTask)
        {
            db.AccessRemediationTasks.Add(new AccessRemediationTask
            {
                CertificationCampaignId = campaign.Id,
                CertificationItemId = item.Id,
                AccessDeviationId = deviation.Id,
                RecommendedAction = "Grant",
                Status = AccessRemediationStatuses.Created,
                IsAutomatic = automatic
            });
            await db.SaveChangesAsync();
        }
        var itemId = item.PublicId;
        var deviationId = deviation.PublicId;
        db.ChangeTracker.Clear();
        var service = new AccessRemediationTaskService(db, null!, null!, null!);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(
            new CreateAccessRemediationRequest(
                AccessDeviationId: fromItem ? null : deviationId,
                CertificationCampaignId: null,
                CertificationItemId: fromItem ? itemId : null,
                RemediationType: "GovernedPermissionGrant",
                RecommendedAction: "Grant",
                IsAutomatic: automatic)));

        Assert.Contains("Cuenta externa ausente", error.Message);
        Assert.Contains("nueva certificación", error.Message);
        db.ChangeTracker.Clear();
        Assert.Equal(existingTask ? 1 : 0, await db.AccessRemediationTasks.CountAsync());
        Assert.Empty(await db.AutomatedRemediationRuns.ToListAsync());
        Assert.Equal(CertificationAccessComparisonResults.Missing,
            (await db.CertificationItems.IgnoreQueryFilters().SingleAsync()).AccessComparisonResult);
        if (existingTask)
            Assert.Equal(AccessRemediationStatuses.Created,
                (await db.AccessRemediationTasks.SingleAsync()).Status);
    }
}
