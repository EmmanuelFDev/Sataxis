using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task PolicyExceptionWritersAreAtomicPreserveHistoryAndRejectUnknownRecipientsSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Excepciones de certificación y remediación en SQL aislado");
            var db = fixture.Db;
            var permission = await db.TechnicalPermissions.AsNoTracking().FirstAsync(x => !x.IsDeleted && x.Status == "Active");
            var role = await db.TechnicalRoles.AsNoTracking().FirstAsync(x => !x.IsDeleted && x.Status == "Active");
            var platformId = await db.Connectors.Where(x => x.Id == permission.ConnectorId)
                .Select(x => x.TechnicalConnection.TechnicalPlatformId).SingleAsync();
            var admin = await db.SysUsers.AsNoTracking().SingleAsync(x => x.Username == "admin");
            var actor = new TestCurrentSysUserService { SysUserPublicId = admin.PublicId };
            var person = new Person { EmployeeNumber = "EXC-WRITERS", FirstName = "Persona", LastName = "Excepciones" };
            var campaign = new CertificationCampaign { Code = "EXC-WRITERS", Name = "Excepciones aisladas" };
            db.AddRange(person, campaign);
            await db.SaveChangesAsync();
            var account = new Account { PersonId = person.Id, TechnicalPlatformId = platformId, Username = "EXC-WRITERS" };
            var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "EXC-WRITERS-1" };
            db.AddRange(account, run);
            await db.SaveChangesAsync();
            var items = Enumerable.Range(1, 3).Select(index => new CertificationItem
            {
                CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, SequenceNumber = index,
                PersonId = person.Id, AccountId = index == 3 ? null : account.Id,
                TechnicalPlatformId = platformId, BusinessApplicationId = index == 1 ? role.BusinessApplicationId : permission.BusinessApplicationId,
                TechnicalRoleId = index == 1 ? role.Id : null, TechnicalPermissionId = index == 1 ? null : permission.Id,
                AccessDisplayName = index == 1 ? role.Name : permission.Name, CanonicalAccessKey = "EXC-WRITERS-" + index
            }).ToArray();
            db.CertificationItems.AddRange(items);
            await db.SaveChangesAsync();
            var historicalAt = DateTimeOffset.UtcNow.AddDays(-1);
            var tasks = items.Take(2).Select((item, index) => new AccessRemediationTask
            {
                TaskNumber = "EXC-WRITER-TASK-" + index, CertificationCampaignId = campaign.Id, CertificationItemId = item.Id,
                PersonId = person.Id, AccountId = account.Id, TechnicalPlatformId = platformId,
                TechnicalRoleId = item.TechnicalRoleId, TechnicalPermissionId = item.TechnicalPermissionId,
                Status = AccessRemediationStatuses.Created, RemediationType = "Revoke"
            }).ToArray();
            var history = new AccessRemediationTask
            {
                TaskNumber = "EXC-HISTORY", CertificationCampaignId = campaign.Id, CertificationItemId = items[0].Id,
                PersonId = person.Id, AccountId = account.Id, TechnicalRoleId = role.Id,
                Status = AccessRemediationStatuses.Verified, RemediationType = "Revoke",
                ExecutedAt = historicalAt, VerifiedAt = historicalAt, ResultSummary = "Evidencia anterior conservada", EvidenceReference = "HISTORY"
            };
            db.AccessRemediationTasks.AddRange(tasks.Append(history));
            await db.SaveChangesAsync();
            CertificationCampaignApplicationService CampaignService(SATAxis.Infrastructure.Data.SataxisDbContext context, TestCurrentSysUserService current)
                // Crear la excepción no consulta conectores ni ejecuta remediaciones.
                => new(context, new CertificationEvaluationEngine(), new NullAuditWriter(), null!, null!, current);
            var request = new CertificationExceptionRequest("Aceptar temporalmente el acceso exacto", [items[0].PublicId]);
            await using (var failingDb = CreateTriggerFailureDatabase(db))
                await Assert.ThrowsAsync<InvalidOperationException>(() => CampaignService(failingDb, actor).CreateExceptionsAsync(run.PublicId, request));
            db.ChangeTracker.Clear();
            Assert.False(await db.AccessPolicyExceptions.AnyAsync(x => x.CertificationItemId == items[0].Id));
            Assert.Equal(AccessRemediationStatuses.Created, await db.AccessRemediationTasks.Where(x => x.Id == tasks[0].Id).Select(x => x.Status).SingleAsync());
            var service = CampaignService(db, actor);
            var noActor = CampaignService(db, new TestCurrentSysUserService { SysUserPublicId = Guid.NewGuid() });
            await Assert.ThrowsAsync<InvalidOperationException>(() => noActor.CreateExceptionsAsync(run.PublicId, request));
            db.ChangeTracker.Clear();
            var queuedExecution = new ExecutionQueueItem
            {
                JobType = ExecutionQueueTypes.AccessRemediationExecution, EntityType = nameof(AccessRemediationTask),
                EntityId = tasks[0].Id, Status = ExecutionQueueStatuses.Queued
            };
            db.ExecutionQueueItems.Add(queuedExecution);
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateExceptionsAsync(run.PublicId, request));
            db.ChangeTracker.Clear();
            var savedQueue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queuedExecution.Id);
            savedQueue.Status = ExecutionQueueStatuses.Cancelled;
            await db.SaveChangesAsync();
            await service.CreateExceptionsAsync(run.PublicId, request);
            db.ChangeTracker.Clear();
            var proposal = await db.AccessPolicyExceptions.SingleAsync(x => x.CertificationItemId == items[0].Id);
            Assert.Equal("PendingApplication", proposal.Status);
            Assert.Null(proposal.ApprovedBySysUserId);
            Assert.Equal(AccessRemediationStatuses.Created, await db.AccessRemediationTasks
                .Where(x => x.Id == tasks[0].Id).Select(x => x.Status).SingleAsync());
            var exception = (await ApplyPendingPolicyExceptionChangeAsync(db, actor, proposal.PublicId)).Exception;
            Assert.Equal(3, await db.ExecutionQueueItems.CountAsync(x => x.EntityId == exception.Id
                && (x.EntityType == nameof(AccessPolicyException) || x.EntityType.StartsWith("AccessPolicyExceptionExpiration:"))));
            var closed = await db.AccessRemediationTasks.SingleAsync(x => x.Id == tasks[0].Id);
            Assert.Equal(AccessRemediationStatuses.Closed, closed.Status);
            Assert.Null(closed.ExecutedAt);
            Assert.Null(closed.VerifiedAt);
            var retained = await db.AccessRemediationTasks.SingleAsync(x => x.Id == history.Id);
            Assert.Equal(AccessRemediationStatuses.Verified, retained.Status);
            Assert.Equal(historicalAt, retained.VerifiedAt);
            Assert.Equal("HISTORY", retained.EvidenceReference);
            Assert.Equal("Evidencia anterior conservada", retained.ResultSummary);
            await service.CreateExceptionsAsync(run.PublicId, request);
            Assert.Equal(3, await db.ExecutionQueueItems.CountAsync(x => x.EntityId == exception.Id
                && (x.EntityType == nameof(AccessPolicyException) || x.EntityType.StartsWith("AccessPolicyExceptionExpiration:"))));
            var expected = await new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, DateTimeOffset.UtcNow);
            Assert.Contains(expected!.Roles, x => x.AccessId == role.Id && x.ExpectedOrigins.Any(origin => origin.AccountId == account.Id && origin.AccessPolicyExceptionId == exception.Id));

            var unknown = new CertificationExceptionRequest("La identidad desconocida no concede acceso", [items[2].PublicId]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateExceptionsAsync(run.PublicId, unknown));
            db.ChangeTracker.Clear();
            Assert.False(await db.AccessPolicyExceptions.AnyAsync(x => x.CertificationItemId == items[2].Id));

            AccessRemediationTaskService RemediationService(SATAxis.Infrastructure.Data.SataxisDbContext context)
                => new(context, new NullAuditWriter(), new RejectingAccessImpactService(), actor);
            var remediationRequest = new AccessRemediationExceptionRequest("Aceptar el permiso con fecha de vencimiento", DateTimeOffset.UtcNow.AddDays(1));
            await using (var failingDb = CreateTriggerFailureDatabase(db))
                await Assert.ThrowsAsync<InvalidOperationException>(() => RemediationService(failingDb).RegisterExceptionByInternalIdAsync(tasks[1].Id, remediationRequest));
            db.ChangeTracker.Clear();
            Assert.False(await db.AccessPolicyExceptions.AnyAsync(x => x.CertificationItemId == items[1].Id));
            Assert.Equal(AccessRemediationStatuses.Created, await db.AccessRemediationTasks.Where(x => x.Id == tasks[1].Id).Select(x => x.Status).SingleAsync());
            await RemediationService(db).RegisterExceptionByInternalIdAsync(tasks[1].Id, remediationRequest);
            db.ChangeTracker.Clear();
            var remediationProposal = await db.AccessPolicyExceptions.SingleAsync(x => x.CertificationItemId == items[1].Id);
            Assert.Equal("PendingApplication", remediationProposal.Status);
            Assert.Equal(AccessRemediationStatuses.Created, await db.AccessRemediationTasks
                .Where(x => x.Id == tasks[1].Id).Select(x => x.Status).SingleAsync());
            var remediationException = (await ApplyPendingPolicyExceptionChangeAsync(db, actor, remediationProposal.PublicId)).Exception;
            Assert.Equal(3, await db.ExecutionQueueItems.CountAsync(x => x.EntityId == remediationException.Id
                && (x.EntityType == nameof(AccessPolicyException) || x.EntityType.StartsWith("AccessPolicyExceptionExpiration:"))));
            var exceptedTask = await db.AccessRemediationTasks.SingleAsync(x => x.Id == tasks[1].Id);
            Assert.Null(exceptedTask.ExecutedAt);
            Assert.Null(exceptedTask.VerifiedAt);
            Assert.Equal(AccessRemediationStatuses.Closed, exceptedTask.Status);
            var directRoleDeviation = new AccessDeviation
            {
                DeviationNumber = "EXC-DIRECT-ROLE", PersonId = person.Id, AccountId = account.Id,
                TechnicalRoleId = role.Id, BusinessApplicationId = role.BusinessApplicationId, TechnicalPlatformId = platformId
            };
            db.AccessDeviations.Add(directRoleDeviation);
            await db.SaveChangesAsync();
            var lifecycle = new AccessPolicyExceptionLifecycleService(db, new AccessChangeTaskApplicationService(db, actor), new NullAuditWriter());
            var directRoleRequest = await lifecycle.SaveAsync(null, new AccessPolicyException
            {
                AccessDeviationId = directRoleDeviation.Id,
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(1), Justification = "Excepción de Rol desde desvío"
            });
            var directRequest = Assert.IsType<AccessPolicyExceptionChangeRequestResult>(directRoleRequest.Value);
            var directProposal = await db.AccessPolicyExceptions.SingleAsync(x => x.PublicId == directRequest.Id);
            Assert.Equal("PendingApplication", directProposal.Status);
            Assert.Null(directProposal.ApprovedBySysUserId);
            var directRole = (await ApplyPendingPolicyExceptionChangeAsync(db, actor, directRequest.Id)).Exception;
            var directExpected = await new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, DateTimeOffset.UtcNow);
            Assert.Contains(directExpected!.Roles, x => x.AccessId == role.Id
                && x.ExpectedOrigins.Any(origin => origin.AccountId == account.Id && origin.AccessPolicyExceptionId == directRole.Id));
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task PolicyExceptionsReevaluateExactAccountsOnRevocationAndNaturalExpirySql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Impacto de excepciones en una base aislada");
            var db = fixture.Db;
            var permission = await db.TechnicalPermissions.AsNoTracking().FirstAsync(x => !x.IsDeleted && x.Status == "Active");
            var applicationConnector = await db.BusinessApplicationConnectors.AsNoTracking()
                .Where(x => x.BusinessApplicationId == permission.BusinessApplicationId && x.ConnectorId == permission.ConnectorId)
                .Select(x => new { x.Id, x.ConnectorId, x.Connector.TechnicalConnectionId, x.Connector.TechnicalConnection.TechnicalPlatformId }).SingleAsync();
            var admin = await db.SysUsers.AsNoTracking().SingleAsync(x => x.Username == "admin");
            var actor = new TestCurrentSysUserService { SysUserPublicId = admin.PublicId };
            foreach (var mode in new[] { "REVOKE", "EXPIRE", "EXTEND", "SHARED" })
            {
                var expire = mode == "EXPIRE";
                var extend = mode == "EXTEND";
                var suffix = mode;
                var person = new Person { EmployeeNumber = "EXC-" + suffix, FirstName = "Persona", LastName = "Excepción " + suffix };
                db.Persons.Add(person);
                await db.SaveChangesAsync();
                var accounts = Enumerable.Range(1, 2).Select(index => new Account
                {
                    PersonId = person.Id, TechnicalPlatformId = applicationConnector.TechnicalPlatformId, Username = $"EXC-{suffix}-{index}"
                }).ToArray();
                db.Accounts.AddRange(accounts);
                await db.SaveChangesAsync();
                var connection = new AccountTechnicalConnection
                { ConnectorId = applicationConnector.ConnectorId,
                    AccountId = accounts[0].Id, TechnicalConnectionId = applicationConnector.TechnicalConnectionId,
                    ExternalAccountId = accounts[0].Username, ExternalAccountIdType = "Username"
                };
                db.AccountTechnicalConnections.Add(connection);
                await db.SaveChangesAsync();
                var recipient = new ApplicationConnectorAccountRecipient
                {
                    PersonId = person.Id, AccountTechnicalConnectionId = connection.Id,
                    BusinessApplicationConnectorId = applicationConnector.Id, Status = "Active"
                };
                var deviation = new AccessDeviation
                {
                    DeviationNumber = "EXC-DEV-" + suffix, PersonId = person.Id, AccountId = accounts[0].Id,
                    TechnicalPermissionId = permission.Id, BusinessApplicationId = permission.BusinessApplicationId,
                    BusinessApplicationConnectorId = applicationConnector.Id, TechnicalPlatformId = applicationConnector.TechnicalPlatformId
                };
                db.AddRange(recipient, deviation);
                await db.SaveChangesAsync();
                await new TechnicalAccessAssignmentStateService(db).RecordVerifiedPermissionStateAsync(accounts[0].Id,
                    recipient.Id, permission.Id, true, [], "Precondición simulada para validar causas de excepción en SQL temporal");
                await db.SaveChangesAsync();
                var expiresAt = DateTimeOffset.UtcNow.AddSeconds(expire || extend ? 15 : 3600);
                AccessPolicyException Draft(long? accessDeviationId = null) => new()
                {
                    AccessDeviationId = accessDeviationId ?? deviation.Id,
                    ExpiresAt = expiresAt, Justification = "Acceso exceptuado para la Cuenta exacta"
                };
                await using (var failingDb = CreateTriggerFailureDatabase(db))
                {
                    var failing = new AccessPolicyExceptionLifecycleService(failingDb,
                        new AccessChangeTaskApplicationService(failingDb, actor), new NullAuditWriter());
                    await Assert.ThrowsAsync<InvalidOperationException>(() => failing.SaveAsync(null, Draft()));
                }
                db.ChangeTracker.Clear();
                Assert.False(await db.AccessPolicyExceptions.AnyAsync(x => x.AccessDeviationId == deviation.Id));
                var lifecycle = new AccessPolicyExceptionLifecycleService(db, new AccessChangeTaskApplicationService(db, actor), new NullAuditWriter());
                var saved = await lifecycle.SaveAsync(null, Draft());
                Assert.Equal(UseCaseHttpStatus.Created, saved.Status);
                var requestResult = Assert.IsType<AccessPolicyExceptionChangeRequestResult>(saved.Value);
                var proposal = await db.AccessPolicyExceptions.SingleAsync(x => x.PublicId == requestResult.Id);
                Assert.Equal("PendingApplication", proposal.Status);
                Assert.Null(proposal.ApprovedBySysUserId);
                var appliedGrant = await ApplyPendingPolicyExceptionChangeAsync(db, actor, proposal.PublicId);
                var exception = appliedGrant.Exception;
                var queues = await db.ExecutionQueueItems.AsNoTracking().Where(x => x.EntityId == exception.Id
                    && (x.EntityType == nameof(AccessPolicyException) || x.EntityType.StartsWith("AccessPolicyExceptionExpiration:"))).ToArrayAsync();
                Assert.Equal(3, queues.Length);
                var governance = Assert.Single(queues, x => x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle);
                var creation = Assert.Single(queues, x => x.JobType == ExecutionQueueTypes.AccessModelReconciliation
                    && x.EntityType == nameof(AccessPolicyException));
                var expiry = Assert.Single(queues, x => x.EntityType.StartsWith("AccessPolicyExceptionExpiration:"));
                Assert.Equal(ExecutionQueueStatuses.Completed, governance.Status);
                var expiryScope = AccessPolicyExceptionImpactService.ReadScope(expiry.PayloadJson, person.Id);
                Assert.Empty(expiryScope.GrantTechnicalRoleIds!);
                Assert.Empty(expiryScope.GrantTechnicalPermissionIds!);
                Assert.Equal(expiresAt.AddTicks(1), expiry.AvailableAt);
                Assert.Equal(ExecutionQueueStatuses.Scheduled, expiry.Status);
                var publicResponse = await new AccessCatalogPublicBoundaryService(db).ToResponseAsync(exception);
                Assert.True(publicResponse.ChangePending);
                Assert.False(publicResponse.CanRevoke);
                Assert.Equal(creation.PublicId, publicResponse.ReconciliationTaskId);
                Assert.Equal(expiry.PublicId, publicResponse.ExpirationReconciliationTaskId);
                var page = await new AccessChangeTaskApplicationService(db, actor).ListAsync(1, 100, null, null);
                var publicCause = Assert.Single(page.Items, x => x.Id == creation.PublicId);
                using (var payload = JsonDocument.Parse(publicCause.PayloadJson))
                {
                    Assert.False(payload.RootElement.TryGetProperty("reconciliationScopes", out _));
                    Assert.Equal(exception.PublicId, payload.RootElement.GetProperty("exceptionId").GetGuid());
                    using var after = JsonDocument.Parse(payload.RootElement.GetProperty("afterJson").GetString()!);
                    Assert.Equal(deviation.PublicId, after.RootElement.GetProperty("accessDeviationId").GetGuid());
                    Assert.Equal(admin.PublicId, after.RootElement.GetProperty("approvedBySysUserId").GetGuid());
                }
                var executionQueue = new ExecutionQueueService(db);
                var dispatch = await new AccessChangeTaskApplicationService(db, actor).ApplyNowAsync(new AccessChangeTaskSelectionRequest([expiry.PublicId]));
                Assert.Equal(UseCaseHttpStatus.BadRequest, dispatch.Status);
                var scheduledJob = await executionQueue.GetAsync(expiry.PublicId);
                Assert.NotNull(scheduledJob);
                var handler = new AccessImpactQueueJobHandler(new RejectingAccessImpactService(), null!, null!, null!, null!, null!, null!);
                var earlyExecution = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.HandleAsync(
                    new ExecutionQueueJobContext(scheduledJob, QueuePayload.Parse(scheduledJob.PayloadJson), null!), CancellationToken.None));
                Assert.Contains("todavía está vigente", earlyExecution.Message, StringComparison.Ordinal);
                await Assert.ThrowsAsync<InvalidOperationException>(() => executionQueue.RetryByInternalIdAsync(expiry.Id));
                db.ChangeTracker.Clear();
                Assert.Equal(ExecutionQueueStatuses.Scheduled, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == expiry.Id)).Status);
                await executionQueue.PauseByInternalIdAsync(expiry.Id, "Validar pausa sin anticipar el vencimiento");
                await executionQueue.ResumeByInternalIdAsync(expiry.Id, "Conservar la fecha programada");
                db.ChangeTracker.Clear();
                var resumed = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == expiry.Id);
                Assert.Equal(ExecutionQueueStatuses.Scheduled, resumed.Status);
                Assert.Equal(expiry.AvailableAt, resumed.AvailableAt);
                var calculation = new EffectiveAccessCalculationService(db);
                var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculation,
                    new AccessGovernancePolicyService(db), new NullAuditWriter(), new ExecutionQueueService(db));
                var impact = new AccessImpactService(db, new NullAuditWriter(), calculation, new PassThroughSecretProtector(), recipients);
                var initial = await impact.ReconcilePersonAccessByInternalIdAsync(person.Id,
                    new AccessImpactRequest(true, false, "Materializar fuente exceptuada", false, InternalOriginExecutionQueueItemId: creation.Id));
                Assert.True(initial!.Reconciliation!.GeneratedTasks == 0, $"{suffix}: {JsonSerializer.Serialize(initial.Reconciliation)}");
                var completedCreation = await db.ExecutionQueueItems.SingleAsync(x => x.Id == creation.Id);
                completedCreation.Status = ExecutionQueueStatuses.Completed;
                completedCreation.FinishedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
                Assert.False((await new AccessCatalogPublicBoundaryService(db).ToResponseAsync(exception)).ChangePending);
                var unchanged = Draft();
                unchanged.Justification = "Sólo cambió el texto de la justificación";
                unchanged.RowVersion = await db.AccessPolicyExceptions.Where(x => x.Id == exception.Id).Select(x => x.RowVersion).SingleAsync();
                var attributeRequest = await lifecycle.SaveAsync(exception.PublicId, unchanged);
                Assert.Equal(UseCaseHttpStatus.Created, attributeRequest.Status);
                Assert.Equal("Acceso exceptuado para la Cuenta exacta", await db.AccessPolicyExceptions
                    .Where(x => x.Id == exception.Id).Select(x => x.Justification).SingleAsync());
                await ApplyPendingPolicyExceptionChangeAsync(db, actor, exception.PublicId);
                Assert.Equal("Sólo cambió el texto de la justificación", await db.AccessPolicyExceptions
                    .Where(x => x.Id == exception.Id).Select(x => x.Justification).SingleAsync());
                var expected = await calculation.CalculateAsync(person.Id, DateTimeOffset.UtcNow);
                var expectedPermission = Assert.Single(expected!.Permissions, x => x.AccessId == permission.Id && x.Expected);
                Assert.All(expectedPermission.ExpectedOrigins, x => Assert.Equal(accounts[0].Id, x.AccountId));
                Assert.True(expectedPermission.TryResolveExpectedExpiresAt(accounts[0].Id, out var until));
                Assert.Equal(expiresAt, until);
                Assert.False(expectedPermission.TryResolveExpectedExpiresAt(accounts[1].Id, out _));
                AccessPolicyException? companion = null;
                if (mode == "SHARED")
                {
                    var companionDeviation = new AccessDeviation
                    {
                        DeviationNumber = "EXC-DEV-SHARED-COMPANION", PersonId = person.Id, AccountId = accounts[0].Id,
                        TechnicalPermissionId = permission.Id, BusinessApplicationId = permission.BusinessApplicationId,
                        BusinessApplicationConnectorId = applicationConnector.Id, TechnicalPlatformId = applicationConnector.TechnicalPlatformId
                    };
                    db.AccessDeviations.Add(companionDeviation);
                    await db.SaveChangesAsync();
                    var companionRequest = await lifecycle.SaveAsync(null, Draft(companionDeviation.Id));
                    Assert.Equal(UseCaseHttpStatus.Created, companionRequest.Status);
                    var companionApplied = await ApplyPendingPolicyExceptionChangeAsync(db, actor,
                        Assert.IsType<AccessPolicyExceptionChangeRequestResult>(companionRequest.Value).Id);
                    companion = companionApplied.Exception;
                    var companionImpact = await impact.ReconcilePersonAccessByInternalIdAsync(person.Id,
                        new AccessImpactRequest(true, false, "Materializar excepción compartida", false,
                            InternalOriginExecutionQueueItemId: companionApplied.ReconciliationTask.Id));
                    Assert.Equal(0, companionImpact!.Reconciliation!.GeneratedTasks);
                    var completedCompanion = await db.ExecutionQueueItems.SingleAsync(x => x.Id == companionApplied.ReconciliationTask.Id);
                    completedCompanion.Status = ExecutionQueueStatuses.Completed;
                    completedCompanion.FinishedAt = DateTimeOffset.UtcNow;
                    await db.SaveChangesAsync();
                    db.ChangeTracker.Clear();
                }
                if (extend)
                {
                    var oldExpiresAt = expiresAt;
                    expiresAt = DateTimeOffset.UtcNow.AddHours(1);
                    var extension = Draft();
                    extension.RowVersion = await db.AccessPolicyExceptions.Where(x => x.Id == exception.Id).Select(x => x.RowVersion).SingleAsync();
                    var extended = await lifecycle.SaveAsync(exception.PublicId, extension);
                    Assert.Equal(UseCaseHttpStatus.Created, extended.Status);
                    Assert.Equal(oldExpiresAt, await db.AccessPolicyExceptions.Where(x => x.Id == exception.Id)
                        .Select(x => x.ExpiresAt).SingleAsync());
                    var extensionCause = (await ApplyPendingPolicyExceptionChangeAsync(db, actor, exception.PublicId)).ReconciliationTask;
                    Assert.Equal(expiresAt, await db.AccessPolicyExceptions.Where(x => x.Id == exception.Id)
                        .Select(x => x.ExpiresAt).SingleAsync());
                    Assert.NotEqual(creation.Id, extensionCause.Id);
                    var extendedImpact = await impact.ReconcilePersonAccessByInternalIdAsync(person.Id,
                        new AccessImpactRequest(true, false, "Propagar prórroga de excepción", false, InternalOriginExecutionQueueItemId: extensionCause.Id));
                    Assert.Equal(0, extendedImpact!.Reconciliation!.GeneratedTasks);
                    var completedExtension = await db.ExecutionQueueItems.SingleAsync(x => x.Id == extensionCause.Id);
                    completedExtension.Status = ExecutionQueueStatuses.Completed;
                    completedExtension.FinishedAt = DateTimeOffset.UtcNow;
                    await db.SaveChangesAsync();
                    db.ChangeTracker.Clear();
                    Assert.Contains(await db.AccountTechnicalPermissionAssignmentSources.Where(x => x.SourceType == TechnicalAccessAssignmentSourceTypes.EffectiveAccessOrigin
                        && x.SourceReference == exception.Id.ToString()).ToArrayAsync(), x => x.ValidUntil == expiresAt && x.ClosedAt == null);
                    var delay = oldExpiresAt.AddMilliseconds(50) - DateTimeOffset.UtcNow;
                    if (delay > TimeSpan.Zero)
                        await Task.Delay(delay);
                    var oldExpiryImpact = await impact.ReconcilePersonAccessByInternalIdAsync(person.Id,
                        new AccessImpactRequest(true, false, "Reevaluar vencimiento anterior después de prórroga", false, InternalOriginExecutionQueueItemId: expiry.Id));
                    Assert.Equal(0, oldExpiryImpact!.Reconciliation!.GeneratedTasks);
                    Assert.False(await db.AccessRemediationTasks.AnyAsync(x => x.AccountId == accounts[0].Id && x.TechnicalPermissionId != null));
                }
                long causeId;
                if (expire)
                {
                    var delay = expiresAt.AddMilliseconds(50) - DateTimeOffset.UtcNow;
                    if (delay > TimeSpan.Zero)
                        await Task.Delay(delay);
                    causeId = expiry.Id;
                    Assert.True(expiry.AvailableAt <= DateTimeOffset.UtcNow);
                    Assert.Equal("Active", await db.AccessPolicyExceptions.AsNoTracking().Where(x => x.Id == exception.Id).Select(x => x.Status).SingleAsync());
                    Assert.False(await db.ExecutionQueueItems.AnyAsync(x => x.EntityType == nameof(AccessPolicyException)
                        && x.EntityId == exception.Id && x.OperationType == ExecutionOperationTypes.Revoke));
                }
                else
                {
                    causeId = await RevokePolicyExceptionAndGetCauseAsync(db, lifecycle, exception);
                    Assert.NotEqual(creation.Id, causeId);
                }
                var removed = await impact.ReconcilePersonAccessByInternalIdAsync(person.Id,
                    new AccessImpactRequest(true, false, "Evaluar la finalización de la excepción", false, InternalOriginExecutionQueueItemId: causeId));
                if (companion is not null)
                {
                    Assert.Equal(0, removed!.Reconciliation!.GeneratedTasks);
                    Assert.False(await db.AccessRemediationTasks.AnyAsync(x => x.AccountId == accounts[0].Id && x.TechnicalPermissionId != null));
                    var lastCause = await RevokePolicyExceptionAndGetCauseAsync(db, lifecycle, companion);
                    removed = await impact.ReconcilePersonAccessByInternalIdAsync(person.Id,
                        new AccessImpactRequest(true, false, "Retirar la última excepción vigente", false, InternalOriginExecutionQueueItemId: lastCause));
                }
                Assert.NotNull(removed?.Reconciliation);
                var remediation = Assert.Single(await db.AccessRemediationTasks.Where(x => x.AccountId == accounts[0].Id
                    && (x.TechnicalPermissionId != null || x.TechnicalRoleId != null)).ToArrayAsync());
                Assert.EndsWith("Revoke", remediation.RemediationType, StringComparison.Ordinal);
                Assert.Equal(permission.Id, remediation.TechnicalPermissionId);
                Assert.False(await db.AccessRemediationTasks.AnyAsync(x => x.AccountId == accounts[1].Id));
                db.ChangeTracker.Clear();
                var state = await db.AccountTechnicalPermissionAssignments.SingleAsync(x => x.AccountId == accounts[0].Id && x.TechnicalPermissionId == permission.Id);
                Assert.Equal(TechnicalAccessAssignmentStates.Present, state.ObservedState);
                Assert.False(await db.AccountTechnicalPermissionAssignmentSources.AnyAsync(x => x.AccountTechnicalPermissionAssignmentId == state.Id
                    && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification && x.ClosedAt == null
                    && (x.ValidUntil == null || x.ValidUntil > DateTimeOffset.UtcNow)));
                Assert.False((await db.AccessPolicyExceptions.SingleAsync(x => x.Id == exception.Id)).IsDeleted);
            }
        });

    private static async Task<(AccessPolicyException Exception, ExecutionQueueItem ReconciliationTask)>
        ApplyPendingPolicyExceptionChangeAsync(
            SATAxis.Infrastructure.Data.SataxisDbContext db,
            TestCurrentSysUserService actor,
            Guid exceptionId)
    {
        var exception = await db.AccessPolicyExceptions.IgnoreQueryFilters()
            .SingleAsync(x => x.PublicId == exceptionId);
        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => x.EntityType == ModelActionExecutionPolicies.AccessPolicyExceptionEntityType
                        && x.EntityId == exception.Id
                        && x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry))
            .OrderByDescending(x => x.Id)
            .FirstAsync();
        if (task.OperationType == ExecutionOperationTypes.Grant)
        {
            Assert.NotEqual("Active", exception.Status);
            Assert.Null(exception.ApprovedBySysUserId);
        }

        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        var lifecycle = new AccessPolicyExceptionLifecycleService(
            db,
            new AccessChangeTaskApplicationService(db, actor),
            new NullAuditWriter());
        var queued = await new ExecutionQueueService(db).GetByInternalIdAsync(task.Id);
        Assert.NotNull(queued);
        var handler = new AccessImpactQueueJobHandler(
            new RejectingAccessImpactService(),
            null!, null!, null!, null!, null!, null!,
            accessPolicyExceptions: lifecycle);
        await handler.HandleAsync(
            new ExecutionQueueJobContext(
                queued!,
                QueuePayload.Parse(queued!.PayloadJson),
                new PolicyExceptionQueueRuntime()),
            CancellationToken.None);

        task.Status = ExecutionQueueStatuses.Completed;
        task.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var applied = await db.AccessPolicyExceptions.IgnoreQueryFilters()
            .SingleAsync(x => x.PublicId == exceptionId);
        Assert.Equal("Active", applied.Status);
        Assert.NotNull(applied.ApprovedBySysUserId);
        var reconciliation = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .Where(x => x.EntityId == applied.Id
                        && x.EntityType == nameof(AccessPolicyException)
                        && x.JobType == ExecutionQueueTypes.AccessModelReconciliation)
            .OrderByDescending(x => x.Id)
            .FirstAsync();
        return (applied, reconciliation);
    }

    private static async Task<long> RevokePolicyExceptionAndGetCauseAsync(
        SATAxis.Infrastructure.Data.SataxisDbContext db, AccessPolicyExceptionLifecycleService lifecycle, AccessPolicyException exception)
    {
        var requested = await lifecycle.RevokeAsync(exception.PublicId, "Fin del riesgo aceptado");
        if (requested.Status == UseCaseHttpStatus.Created)
        {
            var revoke = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(AccessPolicyException)
                && x.EntityId == exception.Id && x.OperationType == ExecutionOperationTypes.Revoke);
            revoke.Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyRevokeByInternalIdAsync(exception.Id, revoke.Id)).Status);
        }
        else
            Assert.Equal(UseCaseHttpStatus.Ok, requested.Status);
        db.ChangeTracker.Clear();
        Assert.Equal("Revoked", await db.AccessPolicyExceptions.Where(x => x.Id == exception.Id).Select(x => x.Status).SingleAsync());
        return await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessPolicyException)
                && x.EntityId == exception.Id && x.JobType == ExecutionQueueTypes.AccessModelReconciliation)
            .OrderByDescending(x => x.Id).Select(x => x.Id).FirstAsync();
    }

    private sealed class PolicyExceptionQueueRuntime : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => CancellationToken.None;

        public Task UpdateProgressAsync(
            int? percent,
            long? current,
            long? total,
            string message,
            CancellationToken cancellationToken,
            string? checkpointToken = null) => Task.CompletedTask;

        public Task EnsureCanContinueAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
