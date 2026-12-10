using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class IndependentAccessQueueReferenceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task CampaignPendingAccessReadsOnlyQueueReferencesAndKeepsAncestorSuppressionWithLargeBodies()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var campaign = new CertificationCampaign { Code = "ORIGEN-ACOTADO", Name = "Campaña con orígenes anchos" };
        db.Add(campaign); await db.SaveChangesAsync();
        var large = JsonSerializer.Serialize(new { detalle_sin_uso = new string('x', 2_100_000) });
        var parent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.RoleModelApplication,
            EntityType = nameof(TechnicalRole), EntityId = 901, Status = ExecutionQueueStatuses.Completed,
            PayloadJson = large, ResultJson = large };
        db.Add(parent); await db.SaveChangesAsync();
        var tasks = Enumerable.Range(1, 2).Select(index => new AccessRemediationTask {
            TaskNumber = $"REFERENCIA-{index}", CertificationCampaignId = campaign.Id,
            Status = AccessRemediationStatuses.Created, RemediationType = "ManualReview" }).ToArray();
        var origins = Enumerable.Range(1, 2).Select(index => new ExecutionQueueItem {
            JobType = ExecutionQueueTypes.RoleModelApplication, EntityType = nameof(TechnicalRole), EntityId = 901 + index,
            ParentExecutionQueueItemId = parent.Id, Status = ExecutionQueueStatuses.Completed,
            PayloadJson = large, ResultJson = large }).ToArray();
        db.AddRange(tasks); db.AddRange(origins); await db.SaveChangesAsync();
        db.AddRange(tasks.Select((task, index) => new AccessRemediationTaskOrigin {
            AccessRemediationTaskId = task.Id, ExecutionQueueItemId = origins[index].Id }));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection(); connection.StatisticsEnabled = true; connection.ResetStatistics();
        var visible = new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> { [campaign.Id] = [] };
        using var report = new ReportReadScope();
        IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> actual;
        using (ReportReadBudget.Begin())
            actual = await IndependentAccessOperationSummaryQuery.LoadAsync(db, nameof(CertificationCampaign), visible, default);
        Assert.Equal(tasks.Select(task => task.PublicId).Order(), actual[campaign.Id].Select(item => item.TaskId).Order());
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 1_000_000,
            "El seguimiento necesita claves, ascendencia y el indicador de cierre; no los cuerpos completos de la cola.");
        visible[campaign.Id] = [actual[campaign.Id][0] with { TaskId = parent.PublicId }];
        using (ReportReadBudget.Begin())
            Assert.Empty(await IndependentAccessOperationSummaryQuery.LoadAsync(db, nameof(CertificationCampaign), visible, default));
    }
}
