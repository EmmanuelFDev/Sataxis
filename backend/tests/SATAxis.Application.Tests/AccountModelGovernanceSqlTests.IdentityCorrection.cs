using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    private const string NoIdentityEffects = "{\"externalMutationStarted\":false,\"retryEvidence\":{\"version\":1,\"transientFailure\":false,\"externalMutationStarted\":false,\"externalEffectPossible\":false,\"transactionRolledBack\":null}}";

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("MissingRecipientAccount", "Closed", false, false, true)]
    [InlineData("MissingRecipientAccount", "Open", false, false, true)]
    [InlineData("AmbiguousRecipientAccount", "Closed", false, false, true)]
    [InlineData("AmbiguousRecipientAccount", "Closed", true, false, true)]
    [InlineData("MissingRequiredAccess", "Closed", false, false, false)]
    [InlineData("UnknownExternalAccess", "Closed", true, false, false)]
    [InlineData("TipoNoReconocido", "Closed", false, false, false)]
    [InlineData("MissingRecipientAccount", "Closed", false, true, false)]
    [InlineData("AmbiguousRecipientAccount", "Closed", false, true, false)]
    public async Task AccountCorrectionDistinguishesLogicalRecipientIncidentsFromPhysicalAndCertificationHistory(
        string type, string status, bool deleted, bool certification, bool allowed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, false);
        await ImmediateIdentityCorrectionAsync(db);
        var campaign = new CertificationCampaign { Code = "CORRECCION", Name = "Campaña histórica" };
        if (certification) { db.Add(campaign); await db.SaveChangesAsync(); }
        var deviation = new AccessDeviation { AccountId = data.Account.Id, PersonId = data.Person.Id,
            BusinessApplicationConnectorId = data.OldRecipient.BusinessApplicationConnectorId,
            DeviationType = type, Status = status, IsDeleted = deleted,
            CertificationCampaignId = certification ? campaign.Id : null,
            Description = "Incidencia conservada", ResolutionNotes = "Cuenta receptora asociada" };
        db.Add(deviation); await db.SaveChangesAsync();
        Assert.Equal(allowed, await CorrectionAvailableAsync(db, data.Person.PublicId, data.Account.PublicId));
        var result = await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, data.Account.PublicId,
            CorrectionRequest(data.Account, "cmartinez_pr2", "nova.com.ar"));
        Assert.Equal(allowed ? UseCaseHttpStatus.Ok : UseCaseHttpStatus.Conflict, result.Status);
        if (allowed) await ApplyIdentityCorrectionAsync(db, data.Requester, data.Account.Id);
        await using var verify = fixture.CreateContext();
        var account = await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id);
        Assert.Equal(allowed ? "cmartinez_pr2" : "cuenta", account.Username);
        Assert.Equal(allowed ? "nova.com.ar" : data.Account.Domain, account.Domain);
        var history = await verify.AccessDeviations.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(deviation.Id, history.Id); Assert.Equal(type, history.DeviationType);
        Assert.Equal(status, history.Status); Assert.Equal(deleted, history.IsDeleted);
        Assert.Equal("Cuenta receptora asociada", history.ResolutionNotes);
        Assert.Equal(certification ? campaign.Id : (long?)null, history.CertificationCampaignId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnresolvedAccountCorrectionPreservesFailedHistoryAndResetsEveryConnector()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, false);
        var identity = await db.AccountTechnicalConnections.SingleAsync();
        identity.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.NotFound;
        identity.ObservedAccountName = data.Account.Username;
        identity.LastReconciledAt = DateTimeOffset.UtcNow;
        identity.LastOperationStatus = "Failed"; identity.ResolutionEvidenceJson = "{\"error\":\"no encontrada\"}";
        identity.ExternalAccountIdType = "SID"; identity.ExternalScope = "busqueda-anterior";
        var second = new AccountTechnicalConnection { AccountId = data.Account.Id,
            ConnectorId = data.NewConnector.Id, TechnicalConnectionId = identity.TechnicalConnectionId };
        db.Add(second);
        await ImmediateIdentityCorrectionAsync(db);
        var tasks = new[] { "GovernedAccountResolveOrLink", "GovernedPermissionGrant" }.Select((type, index) =>
            new AccessRemediationTask { TaskNumber = "CORREGIR-" + index, AccountId = data.Account.Id,
                PersonId = data.Person.Id, ConnectorId = data.OldConnector.Id, AccountTechnicalConnectionId = identity.Id,
                BusinessApplicationId = data.OldApplication.Id, ApplicationConnectorAccountRecipientId = data.OldRecipient.Id,
                RemediationType = type, Status = AccessRemediationStatuses.Failed, IsDryRunOnly = false,
                ResultSummary = NoIdentityEffects, ErrorMessage = "Cuenta no encontrada" }).ToArray();
        db.AddRange(tasks); await db.SaveChangesAsync();
        db.AddRange(tasks.Select(task => new AutomatedRemediationRun { AccessRemediationTaskId = task.Id,
            ConnectorId = data.OldConnector.Id, IsDryRun = false, Status = "Failed", ResultJson = NoIdentityEffects,
            RequestPayloadJson = "{\"accountName\":\"cuenta\"}" }));
        db.Add(new AccessDeviation { AccountId = data.Account.Id, PersonId = data.Person.Id,
            BusinessApplicationConnectorId = data.OldRecipient.BusinessApplicationConnectorId,
            DeviationType = AccessDeviationTypes.MissingRecipientAccount, Status = AccessDeviationStatuses.Closed,
            ResolutionNotes = "Cuenta receptora asociada durante el alta" });
        await db.SaveChangesAsync();
        var originalIdentityIds = await db.AccountTechnicalConnections.Select(x => x.Id).ToArrayAsync();
        var originalTaskIds = tasks.Select(x => x.PublicId).ToArray();
        var originalRevision = data.Account.IdentityRevision;
        Assert.True(await CorrectionAvailableAsync(db, data.Person.PublicId, data.Account.PublicId));
        var response = await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, data.Account.PublicId,
            CorrectionRequest(data.Account, " cmartinez_pr2 ", " nova.com.ar "));
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        await ApplyIdentityCorrectionAsync(db, data.Requester, data.Account.Id);
        await using var verify = fixture.CreateContext();
        var corrected = await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id);
        Assert.Equal("cmartinez_pr2", corrected.Username); Assert.Equal("CMARTINEZ_PR2", corrected.NormalizedUsername);
        Assert.Equal("nova.com.ar", corrected.Domain); Assert.NotEqual(originalRevision, corrected.IdentityRevision);
        var identities = await verify.AccountTechnicalConnections.ToArrayAsync();
        Assert.Equal(originalIdentityIds.Order(), identities.Select(x => x.Id).Order());
        Assert.All(identities, row => { Assert.Equal("PendingResolution", row.ResolutionStatus);
            Assert.Null(row.ExternalAccountId); Assert.Null(row.ExternalAccountIdType); Assert.Null(row.ExternalScope);
            Assert.Null(row.ObservedAccountName); Assert.Null(row.LastReconciledAt); Assert.Null(row.LastOperationStatus); });
        Assert.Equal(originalTaskIds.Order(), (await verify.AccessRemediationTasks.Select(x => x.PublicId).ToArrayAsync()).Order());
        Assert.All(await verify.AccessRemediationTasks.ToArrayAsync(), row => {
            Assert.Equal(AccessRemediationStatuses.Failed, row.Status); Assert.Equal(NoIdentityEffects, row.ResultSummary); });
        Assert.All(await verify.AutomatedRemediationRuns.ToArrayAsync(), row =>
            Assert.Equal("{\"accountName\":\"cuenta\"}", row.RequestPayloadJson));
        Assert.Equal(data.OldRecipient.Id, (await verify.ApplicationConnectorAccountRecipients.SingleAsync()).Id);
        Assert.Equal("Cuenta receptora asociada durante el alta", (await verify.AccessDeviations.SingleAsync()).ResolutionNotes);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("verified")]
    [InlineData("deleted")]
    [InlineData("externalid")]
    [InlineData("unknownhistory")]
    [InlineData("effect")]
    [InlineData("older-effect")]
    [InlineData("running")]
    [InlineData("queue-effect")]
    [InlineData("platform-evidence")]
    public async Task AccountCorrectionRejectsResolvedUncertainAndActiveHistory(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, false);
        await ImmediateIdentityCorrectionAsync(db);
        var identity = await db.AccountTechnicalConnections.SingleAsync();
        identity.ResolutionStatus = kind == "verified" ? "Verified" : "NotFound";
        if (kind == "deleted") identity.IsDeleted = true;
        if (kind == "externalid") identity.ExternalAccountId = "identidad-anterior";
        if (kind == "platform-evidence")
            db.Add(new PlatformAccessChangeEvidence { AccountId = data.Account.Id, Operation = "Grant", Status = "Failed" });
        if (kind is "unknownhistory" or "effect" or "older-effect" or "running" or "queue-effect")
        {
            var task = new AccessRemediationTask { TaskNumber = "HISTORIA", AccountId = data.Account.Id,
                PersonId = data.Person.Id, Status = kind == "running" ? "Running" : "Failed",
                ResultSummary = kind == "unknownhistory" ? "{}" : NoIdentityEffects };
            db.Add(task); await db.SaveChangesAsync();
            if (kind is "effect" or "older-effect")
                db.Add(new AutomatedRemediationRun { AccessRemediationTaskId = task.Id, Status = "Failed", IsDryRun = false,
                    ResultJson = "{\"externalMutationStarted\":true,\"retryEvidence\":{\"version\":1,\"transientFailure\":false,\"externalMutationStarted\":true,\"externalEffectPossible\":true,\"transactionRolledBack\":null}}" });
            if (kind == "older-effect")
                db.Add(new AutomatedRemediationRun { AccessRemediationTaskId = task.Id, Status = "Failed", ResultJson = NoIdentityEffects });
            if (kind == "queue-effect")
                db.Add(new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
                    JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = ExecutionQueueStatuses.Failed,
                    Attempts = 1, ResultJson = "{\"externalMutationStarted\":true}" });
        }
        await db.SaveChangesAsync();
        Assert.False(await CorrectionAvailableAsync(db, data.Person.PublicId, data.Account.PublicId));
        var response = await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, data.Account.PublicId,
            CorrectionRequest(data.Account, "otra", "otro"));
        Assert.Equal(UseCaseHttpStatus.Conflict, response.Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal("cuenta", (await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id)).Username);
        Assert.Equal(kind == "queue-effect" ? 1 : 0, await verify.ExecutionQueueItems.CountAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Cancelled", "Cancelled", 0, true)]
    [InlineData("Rejected", "Rejected", 0, true)]
    [InlineData("Cancelled", "Failed", 0, true)]
    [InlineData("Cancelled", "Completed", 0, false)]
    [InlineData("Cancelled", "Failed", 1, false)]
    [InlineData("Closed", "Cancelled", 0, false)]
    public async Task AccountCorrectionDistinguishesCancellationBeforeExecutionFromUncertainHistory(
        string taskStatus, string queueStatus, int attempts, bool allowed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, false);
        await ImmediateIdentityCorrectionAsync(db);
        var task = new AccessRemediationTask { TaskNumber = "CANCELACION", AccountId = data.Account.Id,
            PersonId = data.Person.Id, Status = taskStatus };
        db.Add(task); await db.SaveChangesAsync();
        db.Add(new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
            JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = queueStatus, Attempts = attempts });
        await db.SaveChangesAsync();
        Assert.Equal(allowed, await CorrectionAvailableAsync(db, data.Person.PublicId, data.Account.PublicId));
        var response = await Model(db, data.Requester).SaveModelAsync(data.Person.PublicId, data.Account.PublicId,
            CorrectionRequest(data.Account, "corregida", null));
        Assert.Equal(allowed ? UseCaseHttpStatus.Ok : UseCaseHttpStatus.Conflict, response.Status);
        if (allowed) await ApplyIdentityCorrectionAsync(db, data.Requester, data.Account.Id);
        await using var verify = fixture.CreateContext();
        Assert.Equal(taskStatus, (await verify.AccessRemediationTasks.SingleAsync()).Status);
        Assert.Equal(queueStatus, (await verify.ExecutionQueueItems.SingleAsync(x =>
            x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id)).Status);
        Assert.Equal(allowed ? "corregida" : "cuenta", (await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id)).Username);
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task GovernedAccountCorrectionRevalidatesIdentityAtApplication(bool identityResolvedAfterRequest)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, true);
        var model = Model(db, data.Requester);
        var response = await model.SaveModelAsync(data.Person.PublicId, data.Account.PublicId,
            CorrectionRequest(data.Account, "corregida", null));
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        Assert.NotNull(Assert.IsType<AccountModelSaveResponse>(response.Value).Task);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal("cuenta", (await db.Accounts.AsNoTracking().SingleAsync(x => x.Id == data.Account.Id)).Username);
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(data.Approver))
            .ApproveAsync(task.PublicId, new("Corregir identificación"))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (identityResolvedAfterRequest)
        {
            await using var external = fixture.CreateContext();
            var identity = await external.AccountTechnicalConnections.SingleAsync();
            identity.ExternalAccountId = "ya-resuelta"; identity.ResolutionStatus = "Verified";
            await external.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => model.ApplyModelByInternalIdAsync(task.Id));
        }
        else
        {
            await model.ApplyModelByInternalIdAsync(task.Id);
            await model.ApplyModelByInternalIdAsync(task.Id);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(identityResolvedAfterRequest ? "cuenta" : "corregida",
            (await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id)).Username);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountCorrectionRejectsConnectorNameCollisionsAndStaleVersions()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, false);
        await ImmediateIdentityCorrectionAsync(db);
        var identity = await db.AccountTechnicalConnections.SingleAsync();
        db.Add(new AccountTechnicalConnection { AccountId = data.Previous.Id,
            ConnectorId = identity.ConnectorId, TechnicalConnectionId = identity.TechnicalConnectionId });
        await db.SaveChangesAsync();
        var model = Model(db, data.Requester);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await model.SaveModelAsync(data.Person.PublicId, data.Account.PublicId,
            CorrectionRequest(data.Account, data.Previous.Username, null))).Status);
        db.ChangeTracker.Clear();
        var previous = await db.Accounts.SingleAsync(x => x.Id == data.Previous.Id);
        previous.IsDeleted = true;
        (await db.AccountTechnicalConnections.SingleAsync(x => x.AccountId == previous.Id)).IsDeleted = true;
        await db.SaveChangesAsync();
        var unchanged = await db.Accounts.SingleAsync(x => x.Id == data.Account.Id);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await model.SaveModelAsync(data.Person.PublicId, data.Account.PublicId,
            CorrectionRequest(unchanged, previous.Username, null))).Status);
        db.ChangeTracker.Clear(); var account = await db.Accounts.SingleAsync(x => x.Id == data.Account.Id);
        var stale = CorrectionRequest(account, "segundo", null);
        Assert.Equal(UseCaseHttpStatus.Ok, (await model.SaveModelAsync(data.Person.PublicId, account.PublicId,
            CorrectionRequest(account, "primero", null))).Status);
        await ApplyIdentityCorrectionAsync(db, data.Requester, account.Id);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await model.SaveModelAsync(data.Person.PublicId, account.PublicId, stale)).Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal("primero", (await verify.Accounts.SingleAsync(x => x.Id == account.Id)).Username);
    }

    private static SaveAccountModelRequest CorrectionRequest(Account account, string username, string? domain)
        => new() { RowVersion = account.RowVersion.ToArray(), Username = username, Domain = domain,
            IsPrivileged = account.IsPrivileged, Notes = account.Notes, Status = account.Status,
            OperationReason = "Corregir datos mal ingresados" };

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task AccountIdentityCorrectionUsesPutAndPatchWithoutLosingMetadata(bool patch)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, false);
        data.Account.Domain = "ORIGINAL"; await db.SaveChangesAsync();
        await ImmediateIdentityCorrectionAsync(db);
        var model = Model(db, data.Requester);
        var response = patch
            ? await model.PatchAccountAsync(data.Person.PublicId, data.Account.PublicId,
                JsonSerializer.SerializeToElement(new { rowVersion = Convert.ToBase64String(data.Account.RowVersion), changes = new { username = " corregida " } }))
            : await model.UpdateAccountAsync(data.Person.PublicId, data.Account.PublicId, new PutAccountRequest {
                RowVersion = data.Account.RowVersion, Username = " corregida ", Domain = data.Account.Domain,
                Notes = data.Account.Notes, IsPrivileged = data.Account.IsPrivileged, Status = data.Account.Status });
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        await ApplyIdentityCorrectionAsync(db, data.Requester, data.Account.Id);
        await using var verify = fixture.CreateContext();
        var account = await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id);
        Assert.Equal("corregida", account.Username); Assert.Equal("ORIGINAL", account.Domain);
        Assert.Equal("Original", account.Notes); Assert.False(account.IsPrivileged);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountCorrectionAndManualRetryCannotCrossTheirRegistrationBoundary()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var data = await SeedAsync(seed, false);
        await ImmediateIdentityCorrectionAsync(seed);
        var task = new AccessRemediationTask { TaskNumber = "CORRECCION-CONCURRENTE", PersonId = data.Person.Id,
            AccountId = data.Account.Id, RemediationType = "GovernedAccountResolveOrLink", Status = "Failed",
            ResultSummary = NoIdentityEffects, IsDryRunOnly = false };
        seed.Add(task); await seed.SaveChangesAsync();
        var job = new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
            JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = ExecutionQueueStatuses.Failed,
            Attempts = 1, ResultJson = NoIdentityEffects, FinishedAt = DateTimeOffset.UtcNow };
        seed.Add(job); await seed.SaveChangesAsync();
        await using var editingDb = fixture.CreateContext(); await using var retryDb = fixture.CreateContext();
        var audit = new CorrectionBarrierAudit();
        var proposal = await Model(editingDb, data.Requester).SaveModelAsync(data.Person.PublicId, data.Account.PublicId,
            CorrectionRequest(data.Account, "corregida-concurrente", null));
        Assert.Equal(UseCaseHttpStatus.Ok, proposal.Status);
        var save = ApplyIdentityCorrectionAsync(editingDb, data.Requester, data.Account.Id, audit);
        await audit.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var retry = new ExecutionQueueService(retryDb, new Actor(data.Requester)).RetryAsync(job.PublicId);
        try
        {
            Assert.NotSame(retry, await Task.WhenAny(retry, Task.Delay(300)));
        }
        finally { audit.Continue.TrySetResult(true); }
        await save;
        Assert.Equal(ExecutionQueueStatuses.Retry, (await retry)!.Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal("corregida-concurrente", (await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id)).Username);
    }

    private sealed class CorrectionBarrierAudit : IAuditWriter
    {
        internal TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
        {
            if (action != "AccountIdentityCorrected") return;
            Entered.TrySetResult(true);
            await Continue.Task.WaitAsync(cancellationToken);
        }
    }

    // La política sin votos no adelanta el cambio de identidad externa al guardado.
    private static async Task ApplyIdentityCorrectionAsync(SataxisDbContext db, SysUser requester, long accountId,
        IAuditWriter? audit = null)
    {
        db.ChangeTracker.Clear();
        Assert.Equal("cuenta", await db.Accounts.Where(x => x.Id == accountId).Select(x => x.Username).SingleAsync());
        var job = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Account) && x.EntityId == accountId);
        Assert.NotEqual(ExecutionQueueStatuses.Completed, job.Status);
        job.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await Model(db, requester, audit).ApplyModelByInternalIdAsync(job.Id);
        db.ChangeTracker.Clear();
    }

    private static async Task ImmediateIdentityCorrectionAsync(SataxisDbContext db)
    {
        var policy = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == ExecutionOperationTypes.UpdateAttributes);
        policy.ExecutionMode = ActionExecutionModes.Immediate; await db.SaveChangesAsync();
    }

    private static async Task<bool> CorrectionAvailableAsync(SataxisDbContext db, Guid personId, Guid accountId)
    {
        var response = await new PersonWorkspaceQueryService(db, new EffectiveAccessCalculationService(db)).GetAccountsAsync(personId);
        var rows = JsonSerializer.SerializeToElement(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return rows.EnumerateArray().Single(row => row.GetProperty("id").GetGuid() == accountId).GetProperty("canCorrectIdentity").GetBoolean();
    }
}
