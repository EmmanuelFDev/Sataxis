using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CancellationDuringBlockedCertificationReadStopsSqlAndPersistsIncompleteEvidence()
        => AssertBlockedDiscoveryCancellationAsync(preview: false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CancellationDuringBlockedExternalPreviewStopsSqlWithoutPersistingAccounts()
        => AssertBlockedDiscoveryCancellationAsync(preview: true);

    private static async Task AssertBlockedDiscoveryCancellationAsync(bool preview)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var campaignId = await ConfigureCertificationAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var audit = PartialUpdateSqlFixture.Audit(db);
        var discovery = Service(db);
        var policies = new AccountPolicyService(db, new MainAccountService(db, null!, audit));
        var connectorId = await db.Connectors.Select(x => x.PublicId).SingleAsync();
        var policy = await policies.ReadAsync(connectorId);
        var requester = preview ? Guid.NewGuid() : (Guid?)null;
        if (requester is Guid requesterId) await SeedPreviewRequesterAsync(db, requesterId);
        var payload = preview
            ? JsonSerializer.Serialize(new { connectorId, personId = seed.PersonPublicId,
                operationVariant = AccountDiscoveryPreviewQueue.OperationVariant, policyRevision = policy.Revision })
            : JsonSerializer.Serialize(new { campaignId });
        var item = await new ExecutionQueueService(db, PartialUpdateSqlFixture.CurrentUser(requester)).EnqueueAsync(new EnqueueExecutionRequest(
            preview ? ExecutionQueueTypes.ConnectorRead : CertificationCampaignQueueJobTypes.Execute,
            PayloadJson: payload, MaxAttempts: 1));
        var protector = new TestProtector();
        var capture = new ConnectorCaptureService(db, new ExternalSqlReadService(), protector, audit,
            NullLogger<ConnectorCaptureService>.Instance,
            accessImpact: new AccessImpactService(db, audit, null!, protector));
        var campaigns = new CertificationCampaignApplicationService(db, new(), audit, capture, null!,
            PartialUpdateSqlFixture.CurrentUser(), accountDiscovery: discovery);
        IExecutionQueueJobHandler handler = preview
            ? new ConnectorReadQueueJobHandler(capture, discovery, policies)
            : new CertificationCampaignQueueJobHandler(campaigns);
        var runtime = new DiscoveryCancellationRuntime();
        using var stopping = new CancellationTokenSource();
        await using var blocker = new SqlConnection(db.Database.GetConnectionString());
        await blocker.OpenAsync();
        await using var transaction = await blocker.BeginTransactionAsync();
        await using (var command = blocker.CreateCommand())
        {
            command.Transaction = (SqlTransaction)transaction;
            command.CommandText = "SELECT COUNT(*) FROM dbo.DiscoveryUsers WITH (TABLOCKX,HOLDLOCK)";
            await command.ExecuteScalarAsync();
        }
        var execution = handler.HandleAsync(new(item, QueuePayload.Parse(payload), runtime), stopping.Token);
        try
        {
            await using var probe = new SqlConnection(db.Database.GetConnectionString());
            await probe.OpenAsync();
            await using var command = probe.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id=DB_ID() AND blocking_session_id=@blocker";
            command.Parameters.AddWithValue("@blocker", blocker.ServerProcessId);
            var watch = Stopwatch.StartNew();
            while ((int)(await command.ExecuteScalarAsync())! == 0 && watch.Elapsed < TimeSpan.FromSeconds(15))
            {
                if (execution.IsCompleted) await execution;
                await Task.Delay(50);
            }
            Assert.True((int)(await command.ExecuteScalarAsync())! > 0, "La lectura SQL debe estar bloqueada antes de cancelar.");
            // El runtime real observa la solicitud persistida. Sin ella, el servicio
            // conserva el checkpoint para continuar tras la detención del Worker.
            await using (var control = fixture.CreateContext())
                await control.ExecutionQueueItems.Where(row => row.PublicId == item.PublicId)
                    .ExecuteUpdateAsync(update => update.SetProperty(row => row.CancelRequested, true));
            runtime.CancelRequested = true;
            var error = await Assert.ThrowsAsync<ExecutionQueueControlRequestedException>(
                () => execution.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(error.Cancelled);
            Assert.Equal("Cancelación de la prueba SQL aislada.", error.Message);
            Assert.Equal(0, (int)(await command.ExecuteScalarAsync())!);
        }
        finally
        {
            stopping.Cancel();
            try { await execution; } catch { }
            await transaction.RollbackAsync();
        }
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.Accounts.ToArrayAsync());
        Assert.Empty(await verify.ConnectorRuns.ToArrayAsync());
        Assert.Empty(await verify.CertificationItems.ToArrayAsync());
        Assert.Empty(await verify.CertificationEvidencePackages.ToArrayAsync());
        if (preview)
        {
            Assert.Empty(await verify.AccountDiscoveryExecutions.ToArrayAsync());
        }
        else
        {
            var run = await verify.CertificationCampaignRuns.SingleAsync(x => x.Id != seed.Run);
            Assert.Equal(CertificationCampaignRunStatuses.Cancelled, run.Status);
            Assert.NotNull(run.FinishedAt);
            Assert.Empty(run.ErrorMessage);
            Assert.Contains(await verify.CertificationCampaignEvents.Where(row => row.CertificationCampaignRunId == run.Id).ToArrayAsync(),
                row => row.Stage == "EvaluationCancelled" && row.Message.Contains("canceló", StringComparison.Ordinal));
            var interrupted = await verify.AccountDiscoveryExecutions.SingleAsync();
            Assert.Equal("Incomplete", interrupted.Status);
            Assert.False(interrupted.EnumerationComplete);
            Assert.NotNull(interrupted.FinishedAt);
            Assert.Contains("Incomplete", interrupted.PersonCoverageJson);
            Assert.Contains("canceló", interrupted.Error);
        }
    }

    private sealed class DiscoveryCancellationRuntime : IExecutionQueueJobRuntime
    {
        private int _cancelRequested;
        public bool CancelRequested { set => Volatile.Write(ref _cancelRequested, value ? 1 : 0); }
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message,
            CancellationToken cancellationToken, string? checkpointToken = null) => Task.CompletedTask;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _cancelRequested) != 0)
                throw new ExecutionQueueControlRequestedException("Cancelación de la prueba SQL aislada.", cancelled: true);
            return Task.CompletedTask;
        }
    }
}
