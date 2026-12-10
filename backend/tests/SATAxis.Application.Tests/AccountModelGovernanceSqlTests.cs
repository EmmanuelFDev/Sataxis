using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task CompleteAccountSaveWaitsForFourIndependentFlowsAndOnePersonCanApproveEach()
        => VerifyCompleteSaveAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task RejectingOneAccountFlowKeepsAttributesStatusMainAndRecipientsUnchanged()
        => VerifyCompleteSaveAsync(true);

    private static async Task VerifyCompleteSaveAsync(bool reject)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db, approvals: true);
        var model = Model(db, data.Requester);
        var request = CompleteRequest(data);
        var response = await model.SaveModelAsync(data.Person.PublicId, data.Account.PublicId, request);
        Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
        Assert.NotNull(Assert.IsType<AccountModelSaveResponse>(response.Value).Task);
        var task = await db.ExecutionQueueItems.SingleAsync();
        var flows = await db.ApprovalWorkflows.OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(4, flows.Length);
        Assert.Equal(4, ModelChangeApprovalRequirements.Read(task.PayloadJson).Count);
        await AssertOriginalAsync(fixture, data);
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(data.Approver));
        for (var index = 0; index < flows.Length - 1; index++)
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApproveAsync(task.PublicId, new("Aprobar esta operación", flows[index].PublicId))).Status);
            await AssertOriginalAsync(fixture, data);
            Assert.Equal(ExecutionQueueStatuses.Paused, task.Status);
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (reject
            ? await decisions.RejectAsync(task.PublicId, new("No autorizar el cambio completo", flows[^1].PublicId))
            : await decisions.ApproveAsync(task.PublicId, new("Aprobar la última operación", flows[^1].PublicId))).Status);
        if (!reject)
            Assert.Equal(UseCaseHttpStatus.Ok, (await decisions.ApplyNowAsync(new([task.PublicId]))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (reject)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyModelByInternalIdAsync(task.Id));
            await AssertOriginalAsync(fixture, data);
            return;
        }
        var item = await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id);
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, accountModels: model);
        await handler.HandleAsync(new(item!, QueuePayload.Parse(task.PayloadJson), new Runtime()), default);
        db.ChangeTracker.Clear();
        var saved = await db.Accounts.SingleAsync(x => x.Id == data.Account.Id);
        Assert.Equal("Active", saved.Status); Assert.True(saved.IsMainAccount); Assert.True(saved.IsPrivileged);
        Assert.Equal("Cambio completo", saved.Notes);
        Assert.False((await db.Accounts.SingleAsync(x => x.Id == data.Previous.Id)).IsMainAccount);
        var recipient = await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.AccountTechnicalConnection.AccountId == data.Account.Id);
        Assert.Equal(data.NewRelation.Id, recipient.BusinessApplicationConnectorId);
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(4, await db.ApprovalWorkflowDecisions.CountAsync(x => x.SysUserId == data.Approver.Id));
        var version = saved.RowVersion;
        var count = await db.AccessRemediationTasks.CountAsync();
        await model.ApplyModelByInternalIdAsync(task.Id);
        Assert.Equal(version, (await db.Accounts.SingleAsync(x => x.Id == data.Account.Id)).RowVersion);
        Assert.Equal(count, await db.AccessRemediationTasks.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountModelBlocksConcurrentEditsAndCannotApplyWithPendingApprovals()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, approvals: true);
        var model = Model(db, data.Requester); var request = CompleteRequest(data);
        Assert.Equal(UseCaseHttpStatus.Ok, (await model.SaveModelAsync(data.Person.PublicId, data.Account.PublicId, request)).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await model.SaveModelAsync(data.Person.PublicId, data.Account.PublicId, request)).Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await model.DeleteAccountAsync(data.Person.PublicId, data.Account.PublicId, new("Eliminar Cuenta"))).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => model.ApplyModelByInternalIdAsync(task.Id));
        await AssertOriginalAsync(fixture, data);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CompleteAccountApplicationAllowsItsHeartbeatAndProgressBeforeCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Seeded data; long taskId; const string worker = "Worker del modelo completo de Cuenta";
        await using (var seed = fixture.CreateContext())
        {
            data = await SeedAsync(seed, approvals: false);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Model(seed, data.Requester).SaveModelAsync(data.Person.PublicId, data.Account.PublicId, CompleteRequest(data))).Status);
            var task = await seed.ExecutionQueueItems.SingleAsync();
            task.Status = ExecutionQueueStatuses.Running; task.LockedByWorkerName = worker;
            task.StartedAt = DateTimeOffset.UtcNow; task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
            task.LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-1); await seed.SaveChangesAsync(); taskId = task.Id;
        }
        await using (var business = fixture.CreateContext())
            await SataxisEfTransaction.ExecuteAsync(business, async ct =>
            {
                await Model(business, data.Requester).ApplyModelByInternalIdAsync(taskId, ct);
                Assert.NotNull(business.Database.CurrentTransaction);
                await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await queue.HeartbeatByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10), timeout.Token);
                var progress = await queue.UpdateOwnedProgressByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10),
                    new(90, 1, 1, "Modelo de Cuenta aplicado"), timeout.Token);
                Assert.Equal(90, progress!.ProgressPercent);
            }, isolationLevel: System.Data.IsolationLevel.Serializable);
        await using var verify = fixture.CreateContext();
        Assert.True((await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id)).IsMainAccount);
        Assert.Equal(90, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == taskId)).ProgressPercent);
    }

    private static ApplicationConnectorAccountRecipientAccessService Model(SataxisDbContext db, SysUser requester, IAuditWriter? audit = null)
        => new(db, new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), audit ?? PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, new Actor(requester)));

    private static SaveAccountModelRequest CompleteRequest(Seeded data, string? reason = "Revisar el cambio completo") => new()
    {
        RowVersion = data.Account.RowVersion, Username = data.Account.Username, Domain = data.Account.Domain,
        IsPrivileged = true, Notes = "Cambio completo", Status = "Active", OperationReason = reason,
        MainAccountChange = new(true, data.Previous.PublicId, data.Previous.IdentityRevision), AddedConnectorIds = [data.NewConnector.PublicId],
        RemovedRecipients = [new(data.OldApplication.PublicId, data.OldConnector.PublicId, data.OldRecipient.RowVersion)]
    };

    private static async Task AssertOriginalAsync(PartialUpdateSqlFixture fixture, Seeded data)
    {
        await using var verify = fixture.CreateContext(); var account = await verify.Accounts.SingleAsync(x => x.Id == data.Account.Id);
        Assert.Equal("Inactive", account.Status); Assert.False(account.IsMainAccount); Assert.False(account.IsPrivileged);
        Assert.Equal("Original", account.Notes); Assert.Equal(data.Account.RowVersion, account.RowVersion);
        Assert.True((await verify.Accounts.SingleAsync(x => x.Id == data.Previous.Id)).IsMainAccount);
        Assert.Equal(data.OldRelation.Id, (await verify.ApplicationConnectorAccountRecipients.SingleAsync()).BusinessApplicationConnectorId);
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    private static async Task<Seeded> SeedAsync(SataxisDbContext db, bool approvals)
    {
        var person = new Person { EmployeeNumber = "MODELO", FirstName = "Cuenta", LastName = "Modelo" };
        var platform = new TechnicalPlatform { Code = "MODELO", Name = "Plataforma" };
        var oldApplication = new BusinessApplication { Code = "ANTERIOR", Name = "Aplicación anterior" };
        var newApplication = new BusinessApplication { Code = "NUEVA", Name = "Aplicación nueva" };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsActive = true };
        var requester = new SysUser { Username = "solicitante", Email = "solicitante@example.invalid", DisplayName = "Solicitante", IsActive = true };
        var approver = new SysUser { Username = "aprobador", Email = "aprobador@example.invalid", DisplayName = "Aprobador", IsActive = true };
        db.AddRange(person, platform, oldApplication, newApplication, role, requester, approver,
            new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id }, new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id });
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "cuenta", Status = "Inactive", Notes = "Original" };
        var previous = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "principal", IsMainAccount = true };
        var connection = new TechnicalConnection { Code = "MODELO", Name = "Conexión", TechnicalPlatformId = platform.Id };
        db.AddRange(account, previous, connection); await db.SaveChangesAsync();
        var oldConnector = new Connector { Code = "ANTERIOR", Name = "Conector anterior", TechnicalConnectionId = connection.Id };
        var newConnector = new Connector { Code = "NUEVO", Name = "Conector nuevo", TechnicalConnectionId = connection.Id };
        db.AddRange(oldConnector, newConnector); await db.SaveChangesAsync();
        var oldRelation = new BusinessApplicationConnector { BusinessApplicationId = oldApplication.Id, ConnectorId = oldConnector.Id };
        var newRelation = new BusinessApplicationConnector { BusinessApplicationId = newApplication.Id, ConnectorId = newConnector.Id };
        var identity = new AccountTechnicalConnection { AccountId = account.Id, TechnicalConnectionId = connection.Id, ConnectorId = oldConnector.Id };
        var laborRole = new LaborRole { Code = "MODELO", Name = "Rol Laboral" };
        var technicalRole = new TechnicalRole { Code = "MODELO", Name = "Rol esperado", BusinessApplicationId = newApplication.Id, ConnectorId = newConnector.Id,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
        db.AddRange(oldRelation, newRelation, identity, laborRole, technicalRole); await db.SaveChangesAsync();
        var recipient = new ApplicationConnectorAccountRecipient { PersonId = person.Id, BusinessApplicationConnectorId = oldRelation.Id,
            AccountTechnicalConnectionId = identity.Id, Status = "Inactive" };
        db.AddRange(recipient, new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRole.Id, TechnicalRoleId = technicalRole.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = laborRole.Id, AssignmentReason = "Prueba", AssignmentSource = "Test" });
        foreach (var operation in new[] { ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Activate,
            ExecutionOperationTypes.UpdateConnectors, ExecutionOperationTypes.UpdateMainAccount })
            db.ActionGovernancePolicies.Add(new() { Code = operation, Name = operation, EntityType = nameof(Account), OperationType = operation,
                ExecutionMode = "Governed", Status = "Active", RequiredApprovalCount = approvals ? 1 : 0,
                ApprovalLevels = approvals ? [new() { UserId = approver.PublicId }] : [] });
        await db.SaveChangesAsync();
        return new(person, account, previous, oldApplication, oldConnector, newConnector, oldRelation, newRelation, recipient, requester, approver);
    }

    private sealed record Seeded(Person Person, Account Account, Account Previous, BusinessApplication OldApplication, Connector OldConnector,
        Connector NewConnector, BusinessApplicationConnector OldRelation, BusinessApplicationConnector NewRelation,
        ApplicationConnectorAccountRecipient OldRecipient, SysUser Requester, SysUser Approver);
    private sealed class Actor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id; public Guid? SysUserPublicId => user.PublicId; public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator]; public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de modelo de Cuenta"; public string CorrelationId => "modelo-cuenta";
        public string RequestPath => "/api/accesschangetasks"; public string HttpMethod => "POST";
    }
    private sealed class Runtime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken, string? checkpointToken = null) => Task.CompletedTask;
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
