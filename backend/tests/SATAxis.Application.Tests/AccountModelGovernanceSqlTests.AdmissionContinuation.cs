using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, true, true, "complete")]
    [InlineData(true, true, true, "complete")]
    [InlineData(false, false, true, "complete")]
    [InlineData(false, true, false, "complete")]
    [InlineData(false, true, true, "missing")]
    [InlineData(false, true, true, "cycle")]
    public async Task AccountCorrectionDistinguishesCompletedAccessContinuationsFromModelReservations(
        bool governed, bool recoveredRoot, bool accessContinuation, string ancestry)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, false);
        if (!governed) await ImmediateIdentityCorrectionAsync(db);
        data.Previous.IsMainAccount = false; await db.SaveChangesAsync();
        data.Account.IsMainAccount = true; data.Account.Status = "Active";
        data.OldRecipient.Status = "Active";
        var identity = await db.AccountTechnicalConnections.SingleAsync();
        identity.ResolutionStatus = "TechnicalError";
        await db.SaveChangesAsync();
        string Admission() => JsonSerializer.Serialize(new { modelAdmission = new { Version = 1,
            Scopes = new[] { new { EntityType = nameof(Person), EntityId = data.Person.Id, Writes = true } } } });
        var root = new ExecutionQueueItem { EntityType = nameof(Person), EntityId = data.Person.Id,
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, OperationType = ExecutionOperationTypes.AssignRelation,
            EntitySequence = 1, Status = ExecutionQueueStatuses.Completed, PayloadJson = Admission() };
        if (recoveredRoot)
        {
            root.WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode;
            root.ResultJson = OperationalRecoveryMetadata.Record("{}", new(1, root.PublicId, data.Requester.PublicId,
                DateTimeOffset.UtcNow, "Permitir nuevos cambios", "Completed", true));
        }
        db.Add(root); await db.SaveChangesAsync();
        var incident = new AccessDeviation { PersonId = data.Person.Id, AccountId = data.Account.Id,
            DeviationType = AccessDeviationTypes.MissingRecipientAccount, Status = AccessDeviationStatuses.Closed };
        db.Add(incident); await db.SaveChangesAsync();
        var registration = new ExecutionQueueItem { EntityType = nameof(AccessDeviation), EntityId = incident.Id,
            JobType = ExecutionQueueTypes.LogicalAccountRequirement, Status = ExecutionQueueStatuses.Completed,
            RequestSource = "SATAxis.LogicalAccountRequirement", OperationVersion = 1,
            ParentExecutionQueueItemId = root.Id };
        db.Add(registration); await db.SaveChangesAsync();
        var continuation = new ExecutionQueueItem { EntityType = nameof(Person), EntityId = data.Person.Id,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.Grant,
            OperationVersion = 1, RequestSource = accessContinuation ? "SATAxis.LogicalAccountContinuation" : "SATAxis.AccessChange",
            Status = ExecutionQueueStatuses.Completed, ParentExecutionQueueItemId = registration.Id,
            PayloadJson = accessContinuation ? "{\"reason\":\"Acceso por la posición\"}" : Admission() };
        var access = new AccessRemediationTask { TaskNumber = "CONTINUACION-FALLIDA", AccountId = data.Account.Id,
            PersonId = data.Person.Id, Status = "Failed", ResultSummary = NoIdentityEffects, IsDryRunOnly = false };
        db.AddRange(continuation, access); await db.SaveChangesAsync();
        var physical = new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = access.Id,
            JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = ExecutionQueueStatuses.Failed,
            ParentExecutionQueueItemId = continuation.Id, Attempts = 1, ResultJson = NoIdentityEffects };
        db.Add(physical); await db.SaveChangesAsync();
        if (ancestry == "missing") root.IsDeleted = true;
        if (ancestry == "cycle") registration.ParentExecutionQueueItemId = continuation.Id;
        await db.SaveChangesAsync();
        var result = await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, data.Account.PublicId,
            CorrectionRequest(data.Account, "cmartinez_pr2", "nova.com.ar"));
        var allowed = recoveredRoot && accessContinuation && ancestry == "complete";
        Assert.Equal(allowed ? UseCaseHttpStatus.Ok : UseCaseHttpStatus.Conflict, result.Status);
        if (!allowed)
            Assert.Contains(ancestry == "complete" ? "Existe un cambio pendiente" : "ascendencia completa y válida",
                JsonSerializer.SerializeToElement(result.Value).GetProperty("message").GetString());
        else if (governed)
        {
            var taskId = Assert.IsType<AccountModelSaveResponse>(result.Value).Task!.Id;
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == taskId);
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await Model(db, data.Requester).ApplyModelByInternalIdAsync(task.Id);
        }
        await using var verify = fixture.CreateContext();
        var account = await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id);
        Assert.Equal(allowed ? "cmartinez_pr2" : "cuenta", account.Username);
        Assert.True(account.IsMainAccount);
        Assert.Equal("Completed", (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == continuation.Id)).Status);
        Assert.Equal(NoIdentityEffects, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == physical.Id)).ResultJson);
        Assert.Equal(NoIdentityEffects, (await verify.AccessRemediationTasks.SingleAsync(x => x.Id == access.Id)).ResultSummary);
    }
}
