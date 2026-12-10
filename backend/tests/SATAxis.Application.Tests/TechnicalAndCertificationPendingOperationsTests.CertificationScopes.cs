using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalAndCertificationPendingOperationsTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task LargeCertificationScopesFilterUnrequestedSubjectsInSqlAndKeepClosedParentsAndExactRunOrigins()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var campaign = new CertificationCampaign { Code = "SUJETOS", Name = "Campaña con muchos ítems" };
        setup.Add(campaign); await setup.SaveChangesAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "SUJETOS-1" };
        var foreignRun = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "SUJETOS-2" };
        setup.AddRange(run, foreignRun); await setup.SaveChangesAsync();
        var parentItem = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            SequenceNumber = 1, CanonicalAccessKey = "padre", AccessDisplayName = "Acceso padre" };
        var childItem = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            SequenceNumber = 2, CanonicalAccessKey = "hijo", AccessDisplayName = "Acceso hijo" };
        setup.AddRange(parentItem, childItem); await setup.SaveChangesAsync();
        var parent = await Queue(setup, parentItem, ExecutionQueueTypes.OperationalCatalogLifecycle);
        var child = await Queue(setup, childItem, ExecutionQueueTypes.OperationalCatalogLifecycle);
        parent.Status = ExecutionQueueStatuses.Completed; child.ParentExecutionQueueItemId = parent.Id;
        var ownRunTask = await Queue(setup, campaign, CertificationCampaignQueueJobTypes.Execute);
        var otherRunTask = await Queue(setup, campaign, CertificationCampaignQueueJobTypes.Execute);
        setup.AddRange(new CertificationCampaignEvent { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
                Stage = "EvaluationStarted", DetailsJson = JsonSerializer.Serialize(new { executionQueueItemPublicId = ownRunTask.PublicId }) },
            new CertificationCampaignEvent { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = foreignRun.Id,
                Stage = "EvaluationStarted", DetailsJson = JsonSerializer.Serialize(new { executionQueueItemPublicId = otherRunTask.PublicId }) });
        await setup.SaveChangesAsync();
        await using var reader = fixture.CreateContext();
        var expected = Assert.Single(await States(reader, run));
        Assert.Contains(expected.PendingOperations, operation => operation.TaskId == parent.PublicId);
        Assert.DoesNotContain(expected.PendingOperations, operation => operation.TaskId == child.PublicId);
        Assert.Contains(expected.PendingOperations, operation => operation.TaskId == ownRunTask.PublicId);
        Assert.DoesNotContain(expected.PendingOperations, operation => operation.TaskId == otherRunTask.PublicId);

        var maxName = setup.Model.FindEntityType(typeof(CertificationItem))!.FindProperty(nameof(CertificationItem.AccessDisplayName))!.GetMaxLength();
        var name = new string('x', Math.Min(512, maxName ?? 512));
        setup.AddRange(Enumerable.Range(3, 6000).Select(index => new CertificationItem
        { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, SequenceNumber = index,
            CanonicalAccessKey = "irrelevante-" + index, AccessDisplayName = name }));
        setup.AddRange(Enumerable.Range(1, 600).Select(_ => new CertificationCampaignEvent
        { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, Stage = "EvaluationStarted", DetailsJson = "{}" }));
        // El origen válido posterior a la primera ventana debe conservarse, sin habilitar todas las tareas de la Campaña.
        setup.Add(new CertificationCampaignEvent { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            Stage = "EvaluationStarted", DetailsJson = JsonSerializer.Serialize(new { executionQueueItemPublicId = ownRunTask.PublicId }) });
        await setup.SaveChangesAsync();
        await reader.Database.OpenConnectionAsync();
        var connection = (SqlConnection)reader.Database.GetDbConnection(); connection.StatisticsEnabled = true; connection.ResetStatistics();
        var actual = Assert.Single(await States(reader, run));
        var received = (long)connection.RetrieveStatistics()["BytesReceived"]!;
        Assert.True(received < 1_000_000, $"Se recibieron {received} bytes; no se deben descargar los 6.000 sujetos sin tareas elegibles.");
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
        Assert.Empty(reader.ChangeTracker.Entries());
        Assert.Equal(6002, await reader.CertificationItems.CountAsync());
    }
}
