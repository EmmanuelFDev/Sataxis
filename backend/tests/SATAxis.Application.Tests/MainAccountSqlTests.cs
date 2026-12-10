using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text.Json;
using SATAxis.Api.Controllers;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class MainAccountSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task HttpMainAccountRequiresTheCompleteVersionedContractBeforeCreatingAGovernedRequest()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var ids = await Seed(fixture);
        Dictionary<string, object?> payload;
        await using (var db = fixture.CreateContext())
        {
            var account = await db.Accounts.SingleAsync(x => x.PublicId == ids.First);
            payload = new()
            {
                ["accountId"] = ids.First, ["isMainAccount"] = true, ["rowVersion"] = account.RowVersion,
                ["currentMainAccountId"] = null, ["currentMainAccountRevision"] = null,
                ["operationReason"] = "Seleccionar la Cuenta principal"
            };
        }
        await fixture.StartAsync(provider => new PersonApplicationConnectorAccountRecipientsController(null!,
            mainAccounts: Service(provider.GetRequiredService<SataxisDbContext>())));
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var route = $"/api/persons/{ids.Person}/applicationconnectoraccountrecipients/mainaccount";
        foreach (var key in payload.Keys.Where(key => key != "operationReason"))
        {
            var incomplete = new Dictionary<string, object?>(payload); incomplete.Remove(key);
            Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, JsonSerializer.Serialize(incomplete)));
        }
        var invalidVersion = new Dictionary<string, object?>(payload) { ["rowVersion"] = new byte[] { 1 } };
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, JsonSerializer.Serialize(invalidVersion)));
        var unknownMember = new Dictionary<string, object?>(payload) { ["otraPropiedad"] = true };
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, JsonSerializer.Serialize(unknownMember)));
        var legacyReason = new Dictionary<string, object?>(payload) { ["reason"] = "No pertenece al contrato" };
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.SendAsync(HttpMethod.Put, route, JsonSerializer.Serialize(legacyReason)));
        await using (var verify = fixture.CreateContext())
            Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());

        Assert.Equal(HttpStatusCode.Created, await fixture.SendAsync(HttpMethod.Put, route, JsonSerializer.Serialize(payload)));
        await using var persisted = fixture.CreateContext();
        Assert.Single(await persisted.ExecutionQueueItems.ToArrayAsync());
        Assert.False(await persisted.Accounts.AnyAsync(x => x.IsMainAccount));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ManualCreationDefaultsOnlyTheFirstIndividualAccountAndAllowsExplicitOptOut()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using (var db = fixture.CreateContext())
        {
            db.SystemParameters.Add(new() { Key = SATAxis.Application.Configuration.SystemTimeZoneParameter.Key, Value = "UTC" });
            var platform = new TechnicalPlatform { Code = "ALTA", Name = "Plataforma de altas" };
            var application = new BusinessApplication { Code = "ALTA", Name = "Aplicación de altas" };
            var laborRole = new LaborRole { Code = "ALTA", Name = "Rol de altas" };
            db.AddRange(platform, application, laborRole); await db.SaveChangesAsync();
            var connection = new TechnicalConnection { Code = "ALTA", Name = "Conexión", TechnicalPlatformId = platform.Id };
            db.Add(connection); await db.SaveChangesAsync();
            var connectors = new[] { "UNO", "DOS" }.Select(code => new Connector {
                Code = code, Name = code, TechnicalConnectionId = connection.Id }).ToArray();
            db.AddRange(connectors); await db.SaveChangesAsync();
            foreach (var connector in connectors)
            {
                var role = new TechnicalRole { Code = connector.Code, Name = connector.Name,
                    MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                    DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly,
                    BusinessApplicationId = application.Id, ConnectorId = connector.Id };
                db.AddRange(role, new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
                await db.SaveChangesAsync();
                db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRole.Id, TechnicalRoleId = role.Id });
            }
            await db.SaveChangesAsync();
            foreach (var operation in new[] { ExecutionOperationTypes.Create, ExecutionOperationTypes.AssignRelation, ExecutionOperationTypes.UpdateAttributes })
                db.ActionGovernancePolicies.Add(new() { Code = "ALTA_" + operation, Name = "Alta inmediata de prueba", EntityType = nameof(Account),
                    OperationType = operation, ExecutionMode = ActionExecutionModes.Immediate, Status = "Active" });
            foreach (var scenario in new[] { "primera", "desmarcada", "multiples", "historia" })
            {
                var person = new Person { EmployeeNumber = scenario, FirstName = scenario, LastName = "Alta" };
                db.Add(person); await db.SaveChangesAsync();
                db.Add(new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = laborRole.Id,
                    AssignmentReason = "Alta manual de prueba", AssignmentSource = "Test" });
                if (scenario == "historia") db.Add(new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id,
                    Username = "eliminada", IsDeleted = true, DeletedAt = DateTimeOffset.UtcNow });
                await db.SaveChangesAsync();
                var audit = PartialUpdateSqlFixture.Audit(db);
                var queue = new ExecutionQueueService(db);
                var actor = PartialUpdateSqlFixture.CurrentUser();
                var governance = new AccessChangeTaskApplicationService(db, actor, executionQueue: queue, audit: audit);
                var service = new ApplicationConnectorAccountRecipientAccessService(db,
                    new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), audit, queue,
                    modelTasks: governance, requester: actor);
                var decisions = connectors.Take(scenario == "multiples" ? 2 : 1).Select((connector, index) => new CreatePersonAccountConnectorDecisionRequest(
                    connector.PublicId, index == 0 || scenario == "multiples"
                        ? PersonAccountConnectorDecisionActions.Create : PersonAccountConnectorDecisionActions.Omit)).ToArray();
                var response = await service.CreateAccountsByConnectorAsync(person.PublicId, new(scenario, null,
                    connectors[0].PublicId, scenario == "multiples", decisions, false, null, "Crear cuentas de prueba",
                    scenario == "desmarcada" ? false : null));
                Assert.True(response.Status == UseCaseHttpStatus.Ok, $"{scenario}: {JsonSerializer.Serialize(response)}");
                var receipt = Assert.IsType<PersonAccountCreationResponse>(response.Value);
                if (receipt.Task is { } proposal)
                {
                    var job = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == proposal.Id);
                    job.Status = ExecutionQueueStatuses.Running;
                    await db.SaveChangesAsync();
                    await service.ApplyCreationPlanByInternalIdAsync(job.Id);
                    job = await db.ExecutionQueueItems.SingleAsync(x => x.PublicId == proposal.Id);
                    job.Status = ExecutionQueueStatuses.Completed;
                    await db.SaveChangesAsync();
                }
            }
        }
        await using var verify = fixture.CreateContext();
        foreach (var scenario in new[] { "primera", "desmarcada", "multiples", "historia" })
        {
            var accounts = await verify.Accounts.Where(x => x.Username == scenario).ToArrayAsync();
            Assert.Equal(scenario == "multiples" ? 2 : 1, accounts.Length);
            Assert.All(accounts, x => Assert.Equal(scenario == "primera", x.IsMainAccount));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnrelatedFormalProposalsDoNotBlockMainButIdentityProposalsDoUntilCancelled()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var ids = await Seed(fixture, true);
        await using var db = fixture.CreateContext();
        var account = await db.Accounts.SingleAsync(x => x.PublicId == ids.First);
        var task = new ExecutionQueueItem { EntityType = nameof(Account), EntityId = account.Id,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.UpdateAttributes,
            Status = ExecutionQueueStatuses.Queued, PayloadJson = JsonSerializer.Serialize(new {
                beforeJson = JsonSerializer.Serialize(new { account.Username, Notes = "Antes" }),
                afterJson = JsonSerializer.Serialize(new { account.Username, Notes = "Después" }) }) };
        db.Add(task); await db.SaveChangesAsync();
        Assert.True((await Service(db).ReadAsync(ids.Person)).CanUse);
        task.PayloadJson = JsonSerializer.Serialize(new {
            beforeJson = JsonSerializer.Serialize(new { account.Username }),
            afterJson = JsonSerializer.Serialize(new { Username = "nombre-propuesto" }) });
        await db.SaveChangesAsync();
        Assert.Equal("PendingMainAccountChange", (await Service(db).ReadAsync(ids.Person)).Status);
        task.Status = ExecutionQueueStatuses.Cancelled; await db.SaveChangesAsync();
        Assert.True((await Service(db).ReadAsync(ids.Person)).CanUse);
        Assert.Equal("principal", (await Service(db).ReadAsync(ids.Person)).Username);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SelectionIsOptionalAndUniqueInTheDatabase()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var ids = await Seed(fixture);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal("MissingMainAccount", (await Service(db).ReadAsync(ids.Person)).Status);
            var accounts = await db.Accounts.OrderBy(x => x.Id).ToArrayAsync();
            Assert.All(accounts, x => Assert.False(x.IsMainAccount));
            accounts[0].IsMainAccount = true; accounts[1].IsMainAccount = true;
            var error = await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
            var sql = Assert.IsType<Microsoft.Data.SqlClient.SqlException>(error.GetBaseException());
            Assert.Contains(sql.Number, new[] { 2601, 2627 });
            Assert.Contains("UX_Account_MainPerson", sql.Message);
        }
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.Accounts.AnyAsync(x => x.IsMainAccount));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RequestBlocksTheSourceAndWorkerAppliesAtomicallyWithAnIdempotentRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var ids = await Seed(fixture, true);
        long taskId;
        await using (var db = fixture.CreateContext())
        {
            var before = await Service(db).ReadAsync(ids.Person);
            Assert.True(before.CanUse); Assert.Equal("principal", before.Username);
            var response = await Request(db, ids.Person, ids.Second, true);
            Assert.Equal(UseCaseHttpStatus.Created, response.Status);
            var pending = await Service(db).ReadAsync(ids.Person);
            Assert.Equal("PendingMainAccountChange", pending.Status);
            Assert.Equal(ids.First, pending.AccountId); Assert.Single(pending.PendingTaskIds);
            Assert.Equal(ids.Second, Assert.Single(pending.PendingChanges).ProposedAccountId);
            Assert.Equal("otra", pending.PendingChanges[0].ProposedUsername);
            taskId = (await db.ExecutionQueueItems.SingleAsync()).Id;
        }
        await Apply(fixture, ids.Second, taskId);
        await using (var db = fixture.CreateContext())
        {
            var source = await Service(db).ReadAsync(ids.Person);
            Assert.True(source.CanUse); Assert.Equal(ids.Second, source.AccountId);
            Assert.Equal(1, await db.Accounts.CountAsync(x => x.IsMainAccount));
            Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            var second = await db.Accounts.SingleAsync(x => x.PublicId == ids.Second);
            second.IsMainAccount = false; await db.SaveChangesAsync();
        }
        await Apply(fixture, ids.Second, taskId);
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.Accounts.AnyAsync(x => x.IsMainAccount));
        Assert.Equal("MissingMainAccount", (await Service(verify).ReadAsync(ids.Person)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MainAccountNameUsesTheCurrentSelectionIncludingInactiveAndMetadataDoesNotInvalidateIt()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var ids = await Seed(fixture, true);
        Guid? revision;
        await using (var db = fixture.CreateContext())
        {
            revision = (await Service(db).ReadAsync(ids.Person)).IdentityRevision;
            var account = await db.Accounts.SingleAsync(x => x.PublicId == ids.First);
            account.Status = "Inactive"; account.Notes = "Cambió sólo la nota";
            await db.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var source = await Service(db).ReadAsync(ids.Person);
            Assert.True(source.CanUse); Assert.Equal(revision, source.IdentityRevision);
            var account = await db.Accounts.SingleAsync(x => x.PublicId == ids.First);
            account.Username = "renombrada"; await db.SaveChangesAsync();
            var renamed = await Service(db).ReadAsync(ids.Person);
            Assert.Equal("renombrada", renamed.Username); Assert.NotEqual(revision, renamed.IdentityRevision);
            account.Username = "principal"; await db.SaveChangesAsync();
            Assert.NotEqual(revision, (await Service(db).ReadAsync(ids.Person)).IdentityRevision);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SourceChangeAndReturnDoesNotResurrectAnApprovedSelection()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var ids = await Seed(fixture, true);
        long taskId;
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(UseCaseHttpStatus.Created, (await Request(db, ids.Person, ids.Second, true)).Status);
            taskId = (await db.ExecutionQueueItems.SingleAsync()).Id;
            var first = await db.Accounts.SingleAsync(x => x.PublicId == ids.First);
            first.IsMainAccount = false; await db.SaveChangesAsync();
            first.IsMainAccount = true; await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => Apply(fixture, ids.Second, taskId));
        await using var verify = fixture.CreateContext();
        Assert.Equal(ids.First, (await verify.Accounts.SingleAsync(x => x.IsMainAccount)).PublicId);
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnmarkAndDeleteNeverPromoteAnotherAccountAndOldVersionCannotBeUsed()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var ids = await Seed(fixture, true);
        await using (var db = fixture.CreateContext())
        {
            var account = await db.Accounts.SingleAsync(x => x.PublicId == ids.First);
            var stale = new ChangeMainAccountRequest
            {
                AccountId = ids.First, IsMainAccount = false, RowVersion = account.RowVersion,
                CurrentMainAccountId = ids.First, CurrentMainAccountRevision = account.IdentityRevision,
                OperationReason = "Retirar principal"
            };
            account.Notes = "Actualizar versión"; await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Conflict, (await Service(db).ChangeAsync(ids.Person, stale)).Status);
            Assert.Equal(UseCaseHttpStatus.Created, (await Request(db, ids.Person, ids.First, false)).Status);
            var task = await db.ExecutionQueueItems.SingleAsync();
            task.Status = ExecutionQueueStatuses.Cancelled; await db.SaveChangesAsync();
            Assert.True((await Service(db).ReadAsync(ids.Person)).CanUse);
            db.Accounts.Remove(account); await db.SaveChangesAsync();
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal("MissingMainAccount", (await Service(verify).ReadAsync(ids.Person)).Status);
        Assert.False((await verify.Accounts.SingleAsync(x => x.PublicId == ids.Second)).IsMainAccount);
        Assert.False((await verify.Accounts.IgnoreQueryFilters().SingleAsync(x => x.PublicId == ids.First)).IsMainAccount);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentRequestsCannotReserveTwoDifferentSelections()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var ids = await Seed(fixture);
        async Task<UseCaseResponse> Change(Guid accountId)
        {
            await using var db = fixture.CreateContext();
            return await Request(db, ids.Person, accountId, true);
        }
        var results = await Task.WhenAll(Change(ids.First), Change(ids.Second));
        Assert.Single(results.Where(x => x.Status == UseCaseHttpStatus.Created));
        Assert.Single(results.Where(x => x.Status == UseCaseHttpStatus.Conflict));
        await using var verify = fixture.CreateContext();
        Assert.Equal(1, await verify.ExecutionQueueItems.CountAsync());
        Assert.False(await verify.Accounts.AnyAsync(x => x.IsMainAccount));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ChangingTheExternalIdentityInvalidatesTheSourceButObservationMetadataDoesNot()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var ids = await Seed(fixture, true);
        await using var db = fixture.CreateContext();
        var account = await db.Accounts.SingleAsync(x => x.PublicId == ids.First);
        var connection = new TechnicalConnection { Code = "CON", Name = "Conexión", TechnicalPlatformId = account.TechnicalPlatformId };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "CON", Name = "Conector", TechnicalConnectionId = connection.Id };
        db.Add(connector); await db.SaveChangesAsync();
        var identity = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
            TechnicalConnectionId = connection.Id, ExternalAccountId = "sid-1", ExternalAccountIdType = "SID",
            ExternalScope = SATAxis.Infrastructure.Services.ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope,
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
        db.Add(identity); await db.SaveChangesAsync();
        var original = await Service(db).ReadAsync(ids.Person);
        Assert.True(original.CanUse);
        identity.LastReconciledAt = DateTimeOffset.UtcNow; identity.ObservedStatus = "Inactive";
        await db.SaveChangesAsync();
        Assert.Equal(original.IdentityRevision, (await Service(db).ReadAsync(ids.Person)).IdentityRevision);
        identity.ExternalAccountId = "sid-2"; await db.SaveChangesAsync();
        Assert.NotEqual(original.IdentityRevision, (await Service(db).ReadAsync(ids.Person)).IdentityRevision);
        identity.ExternalAccountId = "sid-1"; await db.SaveChangesAsync();
        Assert.NotEqual(original.IdentityRevision, (await Service(db).ReadAsync(ids.Person)).IdentityRevision);
        identity.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Conflict; await db.SaveChangesAsync();
        Assert.Equal("MainAccountIdentityConflict", (await Service(db).ReadAsync(ids.Person)).Status);
        var conflictRevision = account.IdentityRevision;
        identity.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified; await db.SaveChangesAsync();
        Assert.NotEqual(conflictRevision, (await Service(db).ReadAsync(ids.Person)).IdentityRevision);
        Assert.True((await Service(db).ReadAsync(ids.Person)).CanUse);
        connection.ConfigurationJson = "{\"server\":\"otro-directorio.invalid\"}"; await db.SaveChangesAsync();
        Assert.Equal("MainAccountIdentityConflict", (await Service(db).ReadAsync(ids.Person)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TransferringAnAccountDoesNotTransferTheMainSelectionToItsNewOwner()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var ids = await Seed(fixture, true);
        Guid nextId;
        await using (var db = fixture.CreateContext())
        {
            var next = new Person { EmployeeNumber = "SIGUIENTE", FirstName = "Otra", LastName = "Persona" };
            db.Add(next); await db.SaveChangesAsync(); nextId = next.PublicId;
            var account = await db.Accounts.SingleAsync(x => x.PublicId == ids.First);
            account.PersonId = next.Id; await db.SaveChangesAsync();
        }
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.Accounts.AnyAsync(x => x.IsMainAccount));
        Assert.Equal("MissingMainAccount", (await Service(verify).ReadAsync(ids.Person)).Status);
        Assert.Equal("MissingMainAccount", (await Service(verify).ReadAsync(nextId)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AnotherGovernedSelectionCanFollowAnAppliedSelectionOnTheSameAccount()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var ids = await Seed(fixture);
        long selectTask;
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(UseCaseHttpStatus.Created, (await Request(db, ids.Person, ids.First, true)).Status);
            selectTask = (await db.ExecutionQueueItems.SingleAsync()).Id;
        }
        await Apply(fixture, ids.First, selectTask);
        long clearTask;
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(UseCaseHttpStatus.Created, (await Request(db, ids.Person, ids.First, false)).Status);
            clearTask = await db.ExecutionQueueItems.MaxAsync(x => x.Id);
        }
        await Apply(fixture, ids.First, clearTask);
        await using var verify = fixture.CreateContext();
        Assert.Equal("MissingMainAccount", (await Service(verify).ReadAsync(ids.Person)).Status);
        Assert.Equal(2, await verify.AccessChangeEntitySnapshots.CountAsync(x => x.AppliedAt.HasValue));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task MainAccountNameAllowsHeartbeatAndProgressBeforeSerializableTransactionCommits()
        => VerifyReservationDuringMainAccountRead(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task PendingMainAccountChangeStillBlocksIdentityWithoutBlockingCertificationReservation()
        => VerifyReservationDuringMainAccountRead(true);

    private static async Task VerifyReservationDuringMainAccountRead(bool pendingChange)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var ids = await Seed(fixture, true);
        const string worker = "Worker de prueba de reserva";
        long jobId;
        Guid? pendingTaskId = null;
        await using (var seed = fixture.CreateContext())
        {
            if (pendingChange)
            {
                Assert.Equal(UseCaseHttpStatus.Created, (await Request(seed, ids.Person, ids.First, false)).Status);
                pendingTaskId = (await seed.ExecutionQueueItems.SingleAsync()).PublicId;
            }
            var job = new ExecutionQueueItem
            {
                QueueName = "certification", JobType = "CertificationCampaign.Execute",
                EntityType = nameof(CertificationCampaign), EntityId = 1,
                Status = ExecutionQueueStatuses.Running, LockedByWorkerName = worker,
                StartedAt = DateTimeOffset.UtcNow, LastHeartbeatAt = DateTimeOffset.UtcNow.AddMinutes(-1),
                LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10)
            };
            seed.Add(job);
            await seed.SaveChangesAsync();
            jobId = job.Id;
        }

        await using (var business = fixture.CreateContext())
        {
            await SataxisEfTransaction.ExecuteAsync(business, async token =>
            {
                using var performance = new CertificationPerformanceSession(Guid.NewGuid(), null);
                using var identityPerformance = IdentityPersistencePerformanceScope.Begin(business, Guid.NewGuid());
                using var measurement = CertificationPerformanceSession.Measure("prueba.dependencias");
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(business, token);
                var input = Assert.Single(await new AccountDiscoveryInputReader(business)
                    .ReadAsync(new AccountNamePolicy("{{MainAccountName}}"), token));
                Assert.NotNull(input.MainAccount);
                Assert.Equal(!pendingChange, input.MainAccount!.CanUse);
                if (pendingChange)
                {
                    Assert.Equal("PendingMainAccountChange", input.ErrorCode);
                    Assert.Null(input.Pattern);
                    Assert.Contains(pendingTaskId!.Value, input.MainAccount.PendingTaskIds);
                }
                else
                {
                    Assert.Null(input.ErrorCode);
                    Assert.NotNull(input.Pattern);
                }

                var person = await business.Persons.SingleAsync(token);
                person.Notes = "Guardado medido con la transacción abierta";
                await business.SaveChangesAsync(token);
                measurement!.Complete();
                measurement.Dispose();
                var report = performance.Finish(Guid.NewGuid(), "Completada");
                Assert.NotEmpty(report.IdentityGraphSamples);
                Assert.Equal(0, report.DroppedIdentityGraphSamples);
                Assert.Contains(report.Measurements, x => x.Phase == "identidad.persistencia.guardado" && x.InterruptedInvocations == 0);
                Assert.All(report.Measurements, x => Assert.Equal(0, x.InterruptedInvocations));
                Assert.NotNull(business.Database.CurrentTransaction);
                // Medir no publica nada: la transacción sigue abierta durante ambas escrituras.
                await using var runtime = fixture.CreateContext();
                var queue = new ExecutionQueueService(runtime);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await queue.HeartbeatByInternalIdAsync(jobId, worker, TimeSpan.FromMinutes(10), timeout.Token);
                var progress = await queue.UpdateOwnedProgressByInternalIdAsync(jobId, worker, TimeSpan.FromMinutes(10),
                    new(42, 2, 10, "Comparando accesos"), timeout.Token);
                Assert.NotNull(progress);
                Assert.Equal(42, progress!.ProgressPercent);
                Assert.Equal(ExecutionQueueStatuses.Running, progress.Status);
            }, isolationLevel: System.Data.IsolationLevel.Serializable);
        }
        await using var verify = fixture.CreateContext();
        var savedJob = await verify.ExecutionQueueItems.SingleAsync(x => x.Id == jobId);
        Assert.Equal(worker, savedJob.LockedByWorkerName);
        Assert.Equal(42, savedJob.ProgressPercent);
        Assert.Equal(2L, savedJob.ProgressCurrent);
        Assert.Equal(10L, savedJob.ProgressTotal);
        Assert.True(await verify.Accounts.AnyAsync(x => x.PublicId == ids.First && x.IsMainAccount));
        if (pendingChange)
            Assert.False(await verify.AccessChangeEntitySnapshots.AnyAsync(x => x.AppliedAt.HasValue));
    }

    private static MainAccountService Service(SataxisDbContext db) => new(db,
        new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: PartialUpdateSqlFixture.Audit(db)),
        PartialUpdateSqlFixture.Audit(db));

    private static async Task<UseCaseResponse> Request(SataxisDbContext db, Guid personId, Guid accountId, bool selected)
    {
        var source = await Service(db).ReadAsync(personId);
        var account = await db.Accounts.SingleAsync(x => x.PublicId == accountId);
        return await Service(db).ChangeAsync(personId, new ChangeMainAccountRequest
        {
            AccountId = accountId, IsMainAccount = selected, RowVersion = account.RowVersion,
            CurrentMainAccountId = source.AccountId, CurrentMainAccountRevision = source.IdentityRevision,
            OperationReason = "Selección explícita de la Cuenta principal"
        });
    }

    private static async Task Apply(PartialUpdateSqlFixture fixture, Guid accountId, long taskId)
    {
        await using var db = fixture.CreateContext();
        var queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == taskId);
        queue.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var account = await db.Accounts.SingleAsync(x => x.PublicId == accountId);
        var item = await new ExecutionQueueService(db).GetByInternalIdAsync(taskId);
        var runtime = new PrincipalRuntime();
        var handler = new AccessImpactQueueJobHandler(null!, null!, null!, null!, null!, null!, null!, mainAccounts: Service(db));
        Assert.True(handler.CanHandle(queue.JobType));
        var result = await handler.HandleAsync(new(item!, QueuePayload.Parse(queue.PayloadJson), runtime), default);
        var completed = await new ExecutionQueueService(db).CompleteByInternalIdAsync(taskId, new(true, ResultJson: JsonSerializer.Serialize(result)));
        Assert.Equal(100, completed!.ProgressPercent);
        Assert.Equal(1, await db.ExecutionQueueItems.CountAsync(x => x.Id == taskId));
    }

    private sealed class PrincipalRuntime : IExecutionQueueJobRuntime
    {
        public int? Percent { get; private set; }
        public CancellationToken Token => CancellationToken.None;
        public Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken cancellationToken,
            string? checkpointToken = null) { Percent = percent; return Task.CompletedTask; }
        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private static async Task<(Guid Person, Guid First, Guid Second)> Seed(PartialUpdateSqlFixture fixture, bool main = false)
    {
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "PRINCIPAL", FirstName = "Juan", LastName = "Pérez" };
        var platform = new TechnicalPlatform { Code = "PRINCIPAL", Name = "Plataforma de prueba" };
        db.AddRange(person, platform); await db.SaveChangesAsync();
        var first = new Account { Username = "principal", PersonId = person.Id, TechnicalPlatformId = platform.Id, IsMainAccount = main };
        var second = new Account { Username = "otra", PersonId = person.Id, TechnicalPlatformId = platform.Id };
        db.AddRange(first, second); await db.SaveChangesAsync();
        return (person.PublicId, first.PublicId, second.PublicId);
    }
}
