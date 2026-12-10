using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessDeviationTrackingTests
{
    [Theory]
    [InlineData(CertificationAccessComparisonResults.Missing)]
    [InlineData(CertificationAccessComparisonResults.Excess)]
    [InlineData(CertificationAccessComparisonResults.Forbidden)]
    [InlineData(CertificationAccessComparisonResults.Orphan)]
    [InlineData(CertificationAccessComparisonResults.Unmapped)]
    [InlineData(AccessDeviationTypes.MissingRecipientAccount)]
    [InlineData(AccessDeviationTypes.AmbiguousRecipientAccount)]
    public async Task DashboardAndPendingViewIncludeAccountFindingsInEveryPendingState(string comparison)
    {
        await using var db = CreateDb();
        for (var cycle = 0; cycle < 2; cycle++)
        {
            var item = Item(comparison, true);
            item.AccessKind = CertificationAccessKinds.PlatformAccount;
            item.TechnicalRoleId = null;
            db.Add(item);
            await db.SaveChangesAsync();
            var deviation = Deviation(0, cycle, DateTimeOffset.UtcNow.AddDays(-60 + cycle));
            deviation.CertificationItemId = item.Id;
            deviation.TechnicalRoleId = null;
            db.Add(deviation);
            await db.SaveChangesAsync();
        }

        db.ChangeTracker.Clear();
        Assert.Equal(2, await db.AccessDeviationDetections.CountAsync());
        Assert.Equal("Account", (await db.AccessDeviationCases.SingleAsync()).Category);
        foreach (var (status, expected) in new[]
        {
            (AccessDeviationStatuses.Open, 1),
            (AccessDeviationStatuses.InReview, 1),
            (AccessDeviationStatuses.PendingRemediation, 1),
            (AccessDeviationStatuses.Closed, 0),
            (AccessDeviationStatuses.FalsePositive, 0),
            (AccessDeviationStatuses.AcceptedRisk, 0),
            (AccessDeviationStatuses.Remediated, 0)
        })
        {
            foreach (var deviation in await db.AccessDeviations.ToArrayAsync()) deviation.Status = status;
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var service = new ExecutiveDashboardQueryService(new EfApplicationDataSession(db),
                new AgileGovernanceStore(db), NullLogger<ExecutiveDashboardQueryService>.Instance);
            var dashboard = JsonSerializer.SerializeToElement(await service.GetAsync("today", null, null, default));
            var kpis = dashboard.GetProperty("kpis");
            var pending = await new AccessDeviationQueryService(db, new AccessCatalogPublicBoundaryService(db))
                .GetPageAsync(new());

            Assert.Equal(status, (await db.AccessDeviationCases.SingleAsync()).Status);
            Assert.Equal(expected, kpis.GetProperty("accountDeviationsOpen").GetInt32());
            Assert.Equal(0, kpis.GetProperty("accessDeviationsOpen").GetInt32());
            Assert.Equal(expected, kpis.GetProperty("deviationsOpen").GetInt32());
            Assert.Equal(expected, pending.Total);
        }
    }
}
