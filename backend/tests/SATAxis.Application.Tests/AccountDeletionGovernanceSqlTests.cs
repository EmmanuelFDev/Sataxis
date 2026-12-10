using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDeletionGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task AccountDeletionWaitsForApprovalAndSoftDeletesOnlyTheApprovedAccountOnce()
        => VerifyApprovalAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task AccountDeletionCannotApplyARejectedProposalEvenIfItsQueueItemIsRunning()
        => VerifyApprovalAsync(true);

    private static async Task VerifyApprovalAsync(bool reject)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (account, other, requester, approver) = await SeedAsync(db);
        var service = Service(db, requester);
        await RequestAsync(db, service, account);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flow = await db.ApprovalWorkflows.SingleAsync();
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteAccountByInternalIdAsync(account.Id, task.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteAccountByInternalIdAsync(other.Id, task.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteAccountByInternalIdAsync(account.Id, task.Id + 999));
        await AssertUnchangedAsync(fixture, account.Id);

        // El contador del payload no puede desactivar un flujo que ya fue persistido.
        task = await db.ExecutionQueueItems.SingleAsync();
        var originalPayload = task.PayloadJson;
        var modified = JsonNode.Parse(originalPayload)!;
        modified["requiredApprovalCount"] = 0;
        task.PayloadJson = modified.ToJsonString(); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteAccountByInternalIdAsync(account.Id, task.Id));
        task = await db.ExecutionQueueItems.SingleAsync();
        task.PayloadJson = originalPayload;
        task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (reject
            ? await decisions.RejectAsync(task.PublicId, new("No retirar esta Cuenta", flow.PublicId))
            : await decisions.ApproveAsync(task.PublicId, new("Retiro de Cuenta lógica aprobado", flow.PublicId))).Status);
        if (!reject)
            Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApplyNowAsync(new([task.PublicId]))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (reject)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteAccountByInternalIdAsync(account.Id, task.Id));
            await AssertUnchangedAsync(fixture, account.Id);
        }
        else
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteAccountByInternalIdAsync(account.Id, task.Id)).Status);
            var version = (await db.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == account.Id)).RowVersion;
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteAccountByInternalIdAsync(account.Id, task.Id)).Status);
            db.ChangeTracker.Clear();
            Assert.Equal(version, (await db.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == account.Id)).RowVersion);
            Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.True((await db.AccountTechnicalConnections.IgnoreQueryFilters().SingleAsync()).IsDeleted);
            Assert.True((await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync()).IsDeleted);
            var deletionAudit = await db.AuditLogs.SingleAsync(x => x.Action == "AccountDeleted");
            using var reasonContext = JsonDocument.Parse(deletionAudit.OperationReasonContextJson);
            Assert.Equal(task.PublicId, reasonContext.RootElement.GetProperty("originTaskId").GetGuid());
        }
        Assert.False((await db.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == other.Id)).IsDeleted);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountDeletionRejectsChangedAttributesAndChangedOwnedRelations()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (account, _, requester, _) = await SeedAsync(db, approvals: false);
        var service = Service(db, requester);
        await RequestAsync(db, service, account);
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var link = await db.ApplicationConnectorAccountRecipients.SingleAsync();
        db.ApplicationConnectorAccountRecipients.Remove(link); await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteAccountByInternalIdAsync(account.Id, task.Id));
        Assert.Contains("vínculos cambiaron", error.Message);
        link = await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync();
        link.IsDeleted = false; link.DeletedAt = null; await db.SaveChangesAsync();
        account = await db.Accounts.SingleAsync(x => x.Id == account.Id);
        account.Notes = "Información modificada después de la solicitud"; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => service.ApplyDeleteAccountByInternalIdAsync(account.Id, task.Id));
        await AssertUnchangedAsync(fixture, account.Id);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountDeletionAllowsHeartbeatAndProgressBeforeTheBusinessTransactionCommits()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long taskId;
        long accountId;
        SysUser requester;
        const string worker = "Worker de prueba de baja lógica";
        await using (var db = fixture.CreateContext())
        {
            var seeded = await SeedAsync(db, approvals: false);
            requester = seeded.Requester;
            accountId = seeded.Account.Id;
            await RequestAsync(db, Service(db, requester), seeded.Account);
            var task = await db.ExecutionQueueItems.SingleAsync();
            task.Status = ExecutionQueueStatuses.Running; task.LockedByWorkerName = worker;
            task.LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-1); task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            task.StartedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(); taskId = task.Id;
        }
        await using (var business = fixture.CreateContext())
            await SataxisEfTransaction.ExecuteAsync(business, async ct =>
            {
                Assert.Equal(UseCaseHttpStatus.Ok, (await Service(business, requester).ApplyDeleteAccountByInternalIdAsync(accountId, taskId, ct)).Status);
                Assert.NotNull(business.Database.CurrentTransaction);
                await using var runtime = fixture.CreateContext();
                var queue = new ExecutionQueueService(runtime);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await queue.HeartbeatByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10), timeout.Token);
                var progress = await queue.UpdateOwnedProgressByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10),
                    new(90, 1, 1, "Cuenta lógica retirada"), timeout.Token);
                Assert.Equal(90, progress!.ProgressPercent);
            }, isolationLevel: System.Data.IsolationLevel.Serializable);
        await using var verify = fixture.CreateContext();
        Assert.True((await verify.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == accountId)).IsDeleted);
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(90, (await verify.ExecutionQueueItems.SingleAsync()).ProgressPercent);
    }

    private static ApplicationConnectorAccountRecipientAccessService Service(SataxisDbContext db, SysUser requester)
        => new(db, new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, new Actor(requester)));

    private static async Task RequestAsync(SataxisDbContext db, ApplicationConnectorAccountRecipientAccessService service, Account account)
    {
        var personId = await db.Persons.Where(x => x.Id == account.PersonId).Select(x => x.PublicId).SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Created, (await service.DeleteAccountAsync(personId, account.PublicId, new("Retirar la Cuenta lógica"))).Status);
        Assert.False(account.IsDeleted);
    }

    private static async Task AssertUnchangedAsync(PartialUpdateSqlFixture fixture, long accountId)
    {
        await using var db = fixture.CreateContext();
        Assert.False((await db.Accounts.SingleAsync(x => x.Id == accountId)).IsDeleted);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    private static async Task<(Account Account, Account Other, SysUser Requester, SysUser Approver)> SeedAsync(SataxisDbContext db, bool approvals = true)
    {
        var person = new Person { EmployeeNumber = "BAJA", FirstName = "Cuenta", LastName = "Lógica" };
        var platform = new TechnicalPlatform { Code = "BAJA", Name = "Plataforma de prueba" };
        var application = new BusinessApplication { Code = "BAJA", Name = "Aplicación" };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var requester = new SysUser { Username = "solicitante", Email = "solicitante@example.invalid", DisplayName = "Solicitante", IsActive = true };
        var approver = new SysUser { Username = "aprobador", Email = "aprobador@example.invalid", DisplayName = "Aprobador", IsActive = true };
        db.AddRange(person, platform, application, role, requester, approver); await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "retirar", Status = "Inactive" };
        var other = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "conservar", Status = "Inactive" };
        var connection = new TechnicalConnection { Code = "BAJA", Name = "Conexión", TechnicalPlatformId = platform.Id };
        db.AddRange(account, other, connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "BAJA", Name = "Conector", TechnicalConnectionId = connection.Id };
        db.Add(connector); await db.SaveChangesAsync();
        var identity = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connection.Id };
        var relation = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
        db.AddRange(identity, relation); await db.SaveChangesAsync();
        db.ApplicationConnectorAccountRecipients.Add(new() { PersonId = person.Id, AccountTechnicalConnectionId = identity.Id,
            BusinessApplicationConnectorId = relation.Id, Status = "Inactive", SelectionSource = "Manual" });
        db.ActionGovernancePolicies.Add(new ActionGovernancePolicy { Code = "BAJA", Name = "Baja lógica de Cuenta", EntityType = nameof(Account),
            OperationType = ExecutionOperationTypes.Delete, ExecutionMode = "Governed", Status = "Active", RequiredApprovalCount = approvals ? 1 : 0,
            ApprovalLevels = approvals ? [new() { UserId = approver.PublicId }] : [] });
        await db.SaveChangesAsync();
        return (account, other, requester, approver);
    }

    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de baja lógica gobernada";
        public string CorrelationId => "baja-logica";
        public string RequestPath => "/api/accesschangetasks";
        public string HttpMethod => "POST";
    }
}
