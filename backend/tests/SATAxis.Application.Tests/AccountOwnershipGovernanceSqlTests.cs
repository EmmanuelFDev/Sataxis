using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountOwnershipGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualOwnershipRequiresApprovalAndAppliesOnceWithoutTransferringThePrincipalSelection()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, true);
        var service = Service(db, data);
        Assert.Equal(OperationStatus.Success, (await service.LinkPersonAsync(data.Account.PublicId, data.Next.PublicId,
            operationReason: "Asignar la nueva titularidad de la Cuenta")).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(OperationStatus.Conflict, (await ApplyAsync(db, service, task)).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(db, service, task));
        await AssertOriginalAsync(fixture, data);
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).ToArrayAsync();
        Assert.Equal(2, flows.Length);
        foreach (var flow in flows)
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(data.Approver))
                .ApproveAsync(task.PublicId, new("Operación confirmada", flow.PublicId))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(OperationStatus.Success, (await ApplyAsync(db, service, task)).Status);
        db.ChangeTracker.Clear();
        var account = await db.Accounts.SingleAsync(); Assert.Equal(data.Next.Id, account.PersonId); Assert.False(account.IsMainAccount);
        var version = account.RowVersion.ToArray();
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(OperationStatus.Success, (await ApplyAsync(db, service, task)).Status);
        Assert.Equal(version, (await db.Accounts.AsNoTracking().SingleAsync()).RowVersion);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualOwnershipRejectionDoesNotChangeTheAccount()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, true); var service = Service(db, data);
        await service.UnlinkPersonAsync(data.Account.PublicId, operationReason: "Retirar la titularidad de la Cuenta"); var task = await db.ExecutionQueueItems.SingleAsync();
        var flow = await db.ApprovalWorkflows.FirstAsync(x => x.SourceId == task.PublicId);
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(data.Approver))
            .RejectAsync(task.PublicId, new("Titularidad rechazada", flow.PublicId))).Status);
        Assert.Equal(OperationStatus.Conflict, (await ApplyAsync(db, service, task)).Status);
        await AssertOriginalAsync(fixture, data);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ManualOwnershipRejectsAChangedAccount() => VerifyStaleAsync("account");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ManualOwnershipRejectsAChangedTargetPerson() => VerifyStaleAsync("person");
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ManualOwnershipContinuesAfterAuthorizedConnectorMaintenance() => VerifyStaleAsync("connector", true);
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ManualOwnershipContinuesAfterAuthorizedConnectionMaintenance() => VerifyStaleAsync("connection", true);
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ManualOwnershipRejectsAnExpandedConnectorSelection() => VerifyStaleAsync("selection");

    private static async Task VerifyStaleAsync(string change, bool shouldApply = false)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, false); var service = Service(db, data);
        await service.LinkPersonAsync(data.Account.PublicId, data.Next.PublicId,
            operationReason: "Asignar la nueva titularidad de la Cuenta");
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await using (var concurrent = fixture.CreateContext())
        {
            switch (change)
            {
                case "account": (await concurrent.Accounts.SingleAsync()).Notes = "Cambio posterior"; break;
                case "person": (await concurrent.Persons.SingleAsync(x => x.Id == data.Next.Id)).LastName = "Otro apellido"; break;
                case "connector": (await concurrent.Connectors.SingleAsync(x => x.Id == data.First.Id)).Description = "Configuración posterior"; break;
                case "connection": (await concurrent.TechnicalConnections.SingleAsync(x => x.Id == data.Connection.Id)).ConfigurationJson = "{\"server\":\"corregido\"}"; break;
                case "selection": concurrent.Add(new AccountTechnicalConnection { AccountId = data.Account.Id,
                    ConnectorId = data.Other.Id, TechnicalConnectionId = data.Connection.Id }); break;
                default: throw new InvalidOperationException("Cambio de prueba desconocido.");
            }
            await concurrent.SaveChangesAsync();
        }
        Assert.Equal(shouldApply ? OperationStatus.Success : OperationStatus.Conflict, (await ApplyAsync(db, service, task)).Status);
        if (shouldApply)
        {
            await using var verify = fixture.CreateContext();
            Assert.Equal(data.Next.Id, (await verify.Accounts.SingleAsync()).PersonId);
        }
        else await AssertOriginalAsync(fixture, data);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualOwnershipKeepsThePendingProposalAndRejectsAnotherAccountVariant()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, false); var service = Service(db, data);
        Assert.Equal(OperationStatus.Success, (await service.LinkPersonAsync(data.Account.PublicId, data.Next.PublicId,
            operationReason: "Asignar la nueva titularidad de la Cuenta")).Status);
        Assert.Equal(OperationStatus.Success, (await service.LinkPersonAsync(data.Account.PublicId, data.Next.PublicId,
            operationReason: "Asignar la nueva titularidad de la Cuenta")).Status);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(OperationStatus.Conflict, (await service.UnlinkPersonAsync(data.Account.PublicId,
            operationReason: "Retirar la titularidad de la Cuenta")).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.PayloadJson = task.PayloadJson.Replace("AccountOwnershipChange", "MainAccountSelection");
        await db.SaveChangesAsync();
        Assert.Equal(OperationStatus.Conflict, (await service.LinkPersonAsync(data.Account.PublicId, data.Next.PublicId,
            operationReason: "Asignar la nueva titularidad de la Cuenta")).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualOwnershipAuditFailureRollsBackThePrincipalAndCheckpoint()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Seeded data; ExecutionQueueItem task;
        await using (var db = fixture.CreateContext())
        {
            data = await SeedAsync(db, false);
            await Service(db, data).LinkPersonAsync(data.Account.PublicId, data.Next.PublicId,
                operationReason: "Asignar la nueva titularidad de la Cuenta");
            task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        }
        await using (var applying = fixture.CreateContext())
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(applying, Service(applying, data, new FailingAudit()), task));
        await AssertOriginalAsync(fixture, data);
        await using var retry = fixture.CreateContext();
        Assert.Equal(OperationStatus.Success, (await ApplyAsync(retry, Service(retry, data), task)).Status);
        Assert.NotNull((await retry.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualOwnershipApplicationAllowsItsHeartbeatAndProgressBeforeCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Seeded data; ExecutionQueueItem task; const string worker = "Worker de titularidad manual";
        await using (var setup = fixture.CreateContext())
        {
            data = await SeedAsync(setup, false);
            await Service(setup, data).LinkPersonAsync(data.Account.PublicId, data.Next.PublicId,
                operationReason: "Asignar la nueva titularidad de la Cuenta");
            task = await setup.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running;
            task.LockedByWorkerName = worker; task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await setup.SaveChangesAsync();
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            Assert.Equal(OperationStatus.Success, (await ApplyAsync(business, Service(business, data), task)).Status);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(task.Id, worker, TimeSpan.FromMinutes(10), deadline.Token);
            Assert.Equal(80, (await queue.UpdateOwnedProgressByInternalIdAsync(task.Id, worker, TimeSpan.FromMinutes(10),
                new(80, 1, 1, "Titularidad aplicada"), deadline.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualOwnershipDoesNotAdvancePastAPendingLogicalCreationPlan()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, false);
        db.Add(new ExecutionQueueItem { EntityType = nameof(Person), EntityId = data.Next.Id,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.Create, Status = ExecutionQueueStatuses.Paused });
        await db.SaveChangesAsync();
        Assert.Equal(OperationStatus.Conflict, (await Service(db, data).LinkPersonAsync(data.Account.PublicId, data.Next.PublicId,
            operationReason: "Asignar la nueva titularidad de la Cuenta")).Status);
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync()); await AssertOriginalAsync(fixture, data);
    }

    private static Task<OperationResult<Account>> ApplyAsync(SataxisDbContext db, AccountIdentityApplicationService service, ExecutionQueueItem task)
    {
        using var payload = JsonDocument.Parse(task.PayloadJson);
        return service.ApplyPersonChangeByInternalIdAsync(task.EntityId!.Value, payload.RootElement.GetProperty("afterJson").GetString()!, task.Id);
    }

    private static AccountIdentityApplicationService Service(SataxisDbContext db, Seeded data, IAuditWriter? audit = null)
        => new(db, audit ?? PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, new Actor(data.Requester)));

    private static async Task<Seeded> SeedAsync(SataxisDbContext db, bool approvals)
    {
        var previous = new Person { EmployeeNumber = "ANTERIOR", FirstName = "Titular", LastName = "Anterior" };
        var next = new Person { EmployeeNumber = "NUEVO", FirstName = "Titular", LastName = "Nuevo" };
        var platform = new TechnicalPlatform { Code = "OWN", Name = "Titularidad" };
        var requester = new SysUser { Username = "solicitante", DisplayName = "Solicitante", Email = "solicitante@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "aprobador", DisplayName = "Aprobador", Email = "aprobador@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador IAM", IsActive = true };
        db.AddRange(previous, next, platform, requester, approver, role, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        var account = new Account { PersonId = previous.Id, Username = "cuenta", TechnicalPlatformId = platform.Id, IsMainAccount = true };
        var connection = new TechnicalConnection { Code = "OWN", Name = "Conexión compartida", TechnicalPlatformId = platform.Id, Type = "SqlServer" };
        db.AddRange(account, connection); await db.SaveChangesAsync();
        var first = new Connector { Code = "OWN-A", Name = "Conector de la Cuenta", TechnicalConnectionId = connection.Id };
        var other = new Connector { Code = "OWN-B", Name = "Otro Conector", TechnicalConnectionId = connection.Id };
        db.AddRange(first, other); await db.SaveChangesAsync();
        db.AddRange(new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = first.Id, TechnicalConnectionId = connection.Id },
            new ActionGovernancePolicy { Code = "OWN", Name = "Titularidad", EntityType = nameof(Account), OperationType = ExecutionOperationTypes.UpdateOwnership,
                Status = "Active", ExecutionMode = ActionExecutionModes.Governed, RequiredApprovalCount = approvals ? 1 : 0,
                ApprovalLevels = approvals ? [new() { UserId = approver.PublicId }] : [] });
        db.Add(new ActionGovernancePolicy { Code = "MAIN", Name = "Cuenta principal", EntityType = nameof(Account), OperationType = ExecutionOperationTypes.UpdateMainAccount,
            Status = "Active", ExecutionMode = ActionExecutionModes.Governed, RequiredApprovalCount = approvals ? 1 : 0,
            ApprovalLevels = approvals ? [new() { UserId = approver.PublicId }] : [] });
        await db.SaveChangesAsync(); return new(account, previous, next, connection, first, other, requester, approver);
    }

    private static async Task AssertOriginalAsync(PartialUpdateSqlFixture fixture, Seeded data)
    {
        await using var verify = fixture.CreateContext(); var account = await verify.Accounts.SingleAsync();
        Assert.Equal(data.Previous.Id, account.PersonId); Assert.True(account.IsMainAccount);
        Assert.DoesNotContain(await verify.AccessChangeEntitySnapshots.ToArrayAsync(), x => x.AppliedAt.HasValue);
    }

    private sealed record Seeded(Account Account, Person Previous, Person Next, TechnicalConnection Connection,
        Connector First, Connector Other, SysUser Requester, SysUser Approver);
    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL de titularidad"; public string CorrelationId => "titularidad";
        public string RequestPath => "/api/accounts"; public string HttpMethod => "POST";
    }
    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría de prueba.");
    }
}
