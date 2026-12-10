using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCurrentModelSourcesTests
{
    [Theory]
    [InlineData("SapRoles", "Grant", false)]
    [InlineData("SapRoles", "Revoke", false)]
    [InlineData("WindowsAd", "Grant", false)]
    [InlineData("WindowsAd", "Revoke", false)]
    [InlineData("SqlEntitlementTable", "Grant", false)]
    [InlineData("SqlEntitlementTable", "Revoke", false)]
    [InlineData("SapRoles", "Grant", true)]
    [InlineData("SapRoles", "Revoke", true)]
    [InlineData("WindowsAd", "Grant", true)]
    [InlineData("WindowsAd", "Revoke", true)]
    [InlineData("SqlEntitlementTable", "Grant", true)]
    [InlineData("SqlEntitlementTable", "Revoke", true)]
    public async Task DeletedCampaignPreservesGrantAndRevokePreparationFromDeviationOrItem(
        string connectorType, string operation, bool fromItem)
    {
        await using var db = Database();
        var deviation = await SeedAsync(db, connectorType, false);
        var campaign = await db.CertificationCampaigns.SingleAsync();
        var item = await db.CertificationItems.SingleAsync();
        var request = HistoricalRequest(deviation, campaign, item, operation, fromItem);
        var service = new AccessRemediationTaskService(db, new Audit(), null!, null!);
        var original = await service.PreviewCreationAsync(request);

        campaign.IsDeleted = true;
        campaign.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var historical = await service.PreviewCreationAsync(request);

        Assert.Equal(campaign.Id, historical.CertificationCampaignId);
        Assert.Equal(item.Id, historical.CertificationItemId);
        Assert.Equal(deviation.Id, historical.AccessDeviationId);
        Assert.Equal(original.AccountId, historical.AccountId);
        Assert.Equal(original.ConnectorId, historical.ConnectorId);
        Assert.Equal(original.TechnicalPermissionId, historical.TechnicalPermissionId);
        Assert.Equal(original.EffectiveOperationHash, historical.EffectiveOperationHash);
        Assert.Equal(original.IsDryRunOnly, historical.IsDryRunOnly);
        Assert.Equal(original.RequiredApprovalCount, historical.RequiredApprovalCount);
        if (operation == "Grant")
        {
            Assert.Equal(Assert.Single(Sources(original)).SourceReference, Assert.Single(Sources(historical)).SourceReference);
            Assert.Null(await ValidateOriginAsync(db, historical));
            (await db.LaborRoleTechnicalPermissionRequirements.SingleAsync()).IsDeleted = true;
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.PreviewCreationAsync(request));
        }
        else
        {
            Assert.Empty(Sources(historical));
            (await db.Connectors.SingleAsync()).IsDeleted = true;
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.PreviewCreationAsync(request));
        }
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task DeletedCampaignGrantKeepsCurrentAuthorityAndRemediationHistory()
        => ExerciseDeletedCampaignRemediationAsync("Grant");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task DeletedCampaignRevokeKeepsExactTargetAndRemediationHistory()
        => ExerciseDeletedCampaignRemediationAsync("Revoke");

    private static async Task ExerciseDeletedCampaignRemediationAsync(string operation)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var deviation = await SeedAsync(db, "SqlEntitlementTable", false);
        var campaign = await db.CertificationCampaigns.SingleAsync();
        var item = await db.CertificationItems.SingleAsync();
        var request = HistoricalRequest(deviation, campaign, item, operation, false);
        var service = new AccessRemediationTaskService(db, new Audit(), null!, PartialUpdateSqlFixture.CurrentUser());
        var prepared = await service.PreviewCreationAsync(request);
        campaign.IsDeleted = true;
        campaign.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var task = await service.CreateAsync(request with { IsAutomatic = false });
        Assert.Equal(campaign.Id, task.CertificationCampaignId);
        Assert.Equal(prepared.TechnicalPermissionId, task.TechnicalPermissionId);
        Assert.Equal(prepared.ConnectorId, task.ConnectorId);
        Assert.Equal(prepared.AccountId, task.AccountId);
        Assert.Equal(prepared.EffectiveOperationHash, task.EffectiveOperationHash);
        Assert.True(task.IsDryRunOnly);
        var row = Assert.Single(await service.ListOperationalAsync(
            new AccessRemediationOperationalFilter(CertificationCampaignId: campaign.PublicId)));
        Assert.Equal(campaign.PublicId, row.CertificationCampaignId);
        Assert.Equal(campaign.Name, row.CampaignName);
        foreach (var search in new[] { campaign.Name, campaign.Code, campaign.PublicId.ToString() })
        {
            var matchingTask = Assert.Single(await service.ListOperationalAsync(
                new AccessRemediationOperationalFilter(Search: search)));
            Assert.Equal(task.PublicId, matchingTask.Id);
        }
        Assert.Empty(await service.ListOperationalAsync(
            new AccessRemediationOperationalFilter(Search: "Campaña sin coincidencias")));
        Assert.Equal(task.PublicId, Assert.Single(await service.ListOperationalAsync(
            new AccessRemediationOperationalFilter(RunId: (await db.CertificationCampaignRuns.SingleAsync()).PublicId))).Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.PreviewCreationAsync(
            request with { CertificationCampaignId = Guid.NewGuid() }));
        var other = new CertificationCampaign { Code = "OTRA", Name = "Otro origen", IsDeleted = true };
        db.Add(other);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.PreviewCreationAsync(
            request with { CertificationCampaignId = other.PublicId }));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.AccountTechnicalPermissionAssignments.ToArrayAsync());
        Assert.True((await db.CertificationCampaigns.IgnoreQueryFilters().SingleAsync(x => x.Id == campaign.Id)).IsDeleted);
        task.IsDeleted = true;
        await db.SaveChangesAsync();
        Assert.Empty(await service.ListOperationalAsync(new AccessRemediationOperationalFilter(Search: campaign.Name)));
    }

    private static CreateAccessRemediationRequest HistoricalRequest(
        AccessDeviation deviation, CertificationCampaign campaign, CertificationItem item, string operation, bool fromItem)
        => new(fromItem ? null : deviation.PublicId, campaign.PublicId, fromItem ? item.PublicId : null,
            operation, operation == "Grant" ? "Asignar" : "Revocar", IsAutomatic: true,
            Justification: "Resolver un hallazgo conservado en el historial de certificación.");
}
