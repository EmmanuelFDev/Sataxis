using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class OperationalDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)] [InlineData(true, false)] [InlineData(false, true)] [InlineData(true, true)]
    public async Task ScheduledReportAndItsDefinitionCannotFreezeIncompatibleVersions(bool jobFirst, bool legacy)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        seed.Job.Code = seed.Report.Code;
        await db.SaveChangesAsync();
        Task<UseCaseResponse> Job() => Jobs(db, seed).UpdateConfigurationAsync(seed.Job.PublicId,
            Changed(PutScheduledJobRequest.From(seed.Job), "name", "Proceso propuesto"));
        Task<UseCaseResponse> Report() => Reports(db, seed).SaveDefinitionAsync(seed.Report.PublicId,
            Changed(PutReportDefinitionRequest.From(seed.Report), "name", "Reporte propuesto"));
        var accepted = jobFirst ? await Job() : await Report();
        Assert.Equal(UseCaseHttpStatus.Ok, accepted.Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); var notices = await db.NotificationOccurrences.CountAsync();
        if (legacy) { ModelAdmissionSqlTestEvidence.RemoveAdmission(task); await db.SaveChangesAsync(); }
        if (jobFirst) await Assert.ThrowsAsync<ResourceVersionConflictException>(Report);
        else await Assert.ThrowsAsync<ResourceVersionConflictException>(Job);
        Assert.Equal(task.PublicId, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).PublicId);
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync());
    }
}
