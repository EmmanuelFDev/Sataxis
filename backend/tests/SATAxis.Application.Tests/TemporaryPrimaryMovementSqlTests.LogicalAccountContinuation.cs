using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LogicalAccountSelectionContinuesOnlyTheAuthorizedFormalCauseAfterApproval(bool expiredBeforeApproval)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture);
        await using var db = fixture.CreateContext();
        var personId = scenario.Person.Id;
        var source = await db.ExecutionQueueItems.SingleAsync(item => item.Id == scenario.OriginId);
        source.JobType = ExecutionQueueTypes.AccessModelReconciliation;
        source.RequestSource = FormalLogicalAccountCause.FormalLifecycleSource;
        source.EntityId = scenario.Target.Id;
        source.PayloadJson = """{"reason":"Asignación formal de prueba"}""";
        var scope = new PolicyAccessReconciliationScope([], [], [scenario.TargetPermission.Id],
            AccountIds: [scenario.Account.Id], ReconcileAccountSelection: true,
            GrantTechnicalPermissionIds: [scenario.TargetPermission.Id]);
        source.ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(PersonOrganizationalAssignment), scenario.Target.Id,
            new Dictionary<long, PolicyAccessReconciliationScope> { [personId] = scope }).Write("{}");
        await TemporalAccessDestinationBinding.CaptureAsync(db, source, default);
        var frozenJson = source.ResultJson;
        (await db.Accounts.SingleAsync(account => account.Id == scenario.Account.Id)).Status = "Inactive";
        var otherRole = new TechnicalRole
        {
            Code = "FUERA-CAUSA", Name = "Otro Rol del mismo destino",
            BusinessApplicationId = scenario.TargetRelation.BusinessApplicationId, ConnectorId = scenario.Identity.ConnectorId,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly
        };
        db.Add(otherRole);
        await db.SaveChangesAsync();
        var additionalRoleId = await db.PersonAdditionalLaborRoleAssignments.Where(row => row.PersonId == personId)
            .Select(row => row.LaborRoleId).SingleAsync();
        db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = additionalRoleId, TechnicalRoleId = otherRole.Id });
        await db.SaveChangesAsync();

        var applicationOwner = new Person { EmployeeNumber = "CAUSA-APP", FirstName = "Responsable", LastName = "Aplicación" };
        var platformOwner = new Person { EmployeeNumber = "CAUSA-PLAT", FirstName = "Responsable", LastName = "Plataforma" };
        var requester = new SysUser { Username = "solicitante.causa", Email = "solicitante@example.invalid", IsActive = true };
        var approver = new SysUser { Username = "decisor.causa", Email = "decisor@example.invalid", IsActive = true };
        var primary = new SysUser { Username = "tecnico.app", Email = "app@example.invalid", IsActive = true };
        var fallback = new SysUser { Username = "tecnico.plat", Email = "plat@example.invalid", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administración", IsActive = true };
        db.AddRange(applicationOwner, platformOwner, role, requester, approver);
        await db.SaveChangesAsync();
        primary.PersonId = applicationOwner.Id;
        fallback.PersonId = platformOwner.Id;
        db.AddRange(primary, fallback);
        var application = await db.BusinessApplications.SingleAsync(row => row.Id == scenario.TargetRelation.BusinessApplicationId);
        application.TechnicalOwnerPersonId = applicationOwner.Id;
        var platform = await db.TechnicalPlatforms.SingleAsync(row => row.Id == scenario.Account.TechnicalPlatformId);
        platform.TechnicalOwnerPersonId = platformOwner.Id;
        await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id },
            new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id },
            new SysUserRole { SysUserId = fallback.Id, SysRoleId = role.Id });
        if (expiredBeforeApproval)
        {
            var group = new SysGroup { Code = "RESOLVER-CTA", Name = "Resolución de Cuentas", IsActive = true };
            db.SysGroups.Add(group);
            await db.SaveChangesAsync();
            db.SysUserGroups.Add(new SysUserGroup { SysUserId = primary.Id, SysGroupId = group.Id });
            db.SysGroupRoles.Add(new SysGroupRole { SysGroupId = group.Id, SysRoleId = role.Id });
            db.SystemParameters.Add(new SystemParameter { Key = LogicalAccountRecipientPolicy.PrimaryKey, Value = $"User:{primary.PublicId:D}" });
        }
        await db.SaveChangesAsync();

        var reconciler = RecipientService(db);
        var evaluation = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = personId, ParentExecutionQueueItemId = source.Id,
            Status = ExecutionQueueStatuses.Running, LockedByWorkerName = "evaluar-causa-formal",
            LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10)
        };
        db.ExecutionQueueItems.Add(evaluation);
        await db.SaveChangesAsync();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var result = await reconciler.ReconcilePolicyAccountsByInternalIdAsync(personId,
                    "Asignación formal de prueba", ct, internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
                Assert.Equal("PendingAccountResolution", result.Outcome);
                Assert.False(result.IsBlocked);
                Assert.Equal(0, result.GeneratedTasks);
                Assert.Single(result.Deviations);
                var detected = await db.AccessDeviations.SingleAsync(ct);
                Assert.Equal(expiredBeforeApproval ? primary.Id : fallback.Id, detected.AssignedSysUserId);
                if (attempt == 0)
                {
                    detected.Status = AccessDeviationStatuses.InReview;
                    detected.ResolutionNotes = "Revisión de Cuenta iniciada";
                    await db.SaveChangesAsync(ct);
                }
                else
                {
                    Assert.Equal(AccessDeviationStatuses.InReview, detected.Status);
                    Assert.Equal("Revisión de Cuenta iniciada", detected.ResolutionNotes);
                }
            }
            if (!expiredBeforeApproval)
            {
                fallback.IsActive = false;
                await db.SaveChangesAsync(ct);
                await reconciler.ReconcilePolicyAccountsByInternalIdAsync(personId, "Cambio de elegibilidad", ct,
                    internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
                var unassigned = await db.AccessDeviations.SingleAsync(ct);
                Assert.Null(unassigned.AssignedSysUserId);
                Assert.Equal(AccessDeviationStatuses.InReview, unassigned.Status);
                var reviewVersion = unassigned.RowVersion;
                await reconciler.ReconcilePolicyAccountsByInternalIdAsync(personId, "Evaluación acotada independiente", ct,
                    reconciliationScope: scope);
                Assert.Equal(AccessDeviationStatuses.InReview, unassigned.Status);
                Assert.Equal(reviewVersion, unassigned.RowVersion);
            }
            else
            {
                (await db.SysGroups.SingleAsync(ct)).IsActive = false;
                await db.SaveChangesAsync(ct);
                await reconciler.ReconcilePolicyAccountsByInternalIdAsync(personId, "Responsable sin permiso vigente", ct,
                    internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
                Assert.Equal(fallback.Id, (await db.AccessDeviations.SingleAsync(ct)).AssignedSysUserId);
            }
            await using var runtime = fixture.CreateContext();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await new ExecutionQueueService(runtime).HeartbeatByInternalIdAsync(evaluation.Id, evaluation.LockedByWorkerName,
                TimeSpan.FromMinutes(10), timeout.Token);
        }, isolationLevel: IsolationLevel.Serializable);
        await db.Entry(evaluation).ReloadAsync();
        evaluation.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        var registration = await db.ExecutionQueueItems.SingleAsync(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement);
        Assert.Equal(source.Id, registration.ParentExecutionQueueItemId);
        Assert.Equal(frozenJson, source.ResultJson);
        var assignment = FormalLogicalAccountCause.Read(registration).Assignment!;
        Assert.Equal(expiredBeforeApproval ? primary.Id : fallback.Id, assignment.UserId);
        Assert.Equal(expiredBeforeApproval ? LogicalAccountRecipientSource.ExplicitUser : LogicalAccountRecipientPolicy.DefaultFallback, assignment.Source);
        Assert.Equal(expiredBeforeApproval ? null : (LogicalAccountRecipientSource?)LogicalAccountRecipientPolicy.DefaultPrimary, assignment.PrimaryUnavailable);
        var incident = await db.AccessDeviations.SingleAsync();
        var recorded = Assert.Single(await new AccessDeviationQueryService(db, null!).GetRecipientCausesAsync(incident.PublicId));
        Assert.Equal(source.PublicId, recorded.OriginTaskId);
        Assert.Equal(1, recorded.GrantTargetCount);

        if (!expiredBeforeApproval)
        {
            var commands = new AccessReconciliationService(db, PartialUpdateSqlFixture.Audit(db));
            var invalid = new AccessDeviationActionRequest(primary.PublicId, "Revisar la Cuenta") { RowVersion = incident.RowVersion };
            await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => commands.AssignAccessDeviationAsync(
                incident.PublicId, invalid));
            var current = await db.AccessDeviations.SingleAsync();
            var reassigned = await commands.AssignAccessDeviationAsync(current.PublicId,
                new AccessDeviationActionRequest(requester.PublicId, "Reasignar la revisión de Cuenta") { RowVersion = current.RowVersion });
            Assert.Equal(requester.Id, reassigned!.AssignedSysUserId);
            Assert.Equal(AccessDeviationStatuses.InReview, reassigned.Status);
            Assert.Equal(recorded.Id, Assert.Single(await new AccessDeviationQueryService(db, null!).GetRecipientCausesAsync(current.PublicId)).Id);
            Assert.Single(await db.ExecutionQueueItems.Where(item => item.JobType == ExecutionQueueTypes.LogicalAccountRequirement).ToArrayAsync());
            await commands.AssignAccessDeviationAsync(reassigned.PublicId,
                new AccessDeviationActionRequest(Comment: "Dejar sin responsable hasta resolver la revisión") { RowVersion = reassigned.RowVersion });
            (await db.SysUsers.SingleAsync(user => user.Id == fallback.Id)).IsActive = true;
            await db.SaveChangesAsync();
            await reconciler.ReconcilePolicyAccountsByInternalIdAsync(personId, "Revisión posterior a la asignación",
                internalOriginExecutionQueueItemId: evaluation.Id, reconciliationScope: scope);
            incident = await db.AccessDeviations.SingleAsync();
            Assert.Null(incident.AssignedSysUserId);
        }

        var candidate = await AddRecipientCandidateAsync(db, personId, scenario.Account.TechnicalPlatformId,
            scenario.Identity.ConnectorId, scenario.Identity.TechnicalConnectionId, "receptora_posterior");
        Assert.DoesNotContain(candidate.AccountId, scope.AccountIds!);
        var accountId = await db.Accounts.Where(row => row.Id == candidate.AccountId).Select(row => row.PublicId).SingleAsync();
        db.ActionGovernancePolicies.Add(new ActionGovernancePolicy
        {
            Code = "VINC-RESOLUCION-CAUSAL", Name = "Aprobar receptor", EntityType = nameof(Account),
            OperationType = ExecutionOperationTypes.UpdateConnectors, ExecutionMode = ActionExecutionModes.Governed,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }], Status = "Active"
        });
        await db.SaveChangesAsync();
        var model = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, new LogicalContinuationActor(requester)),
            requester: new LogicalContinuationActor(requester));
        var response = await model.ResolveRecipientAccountDeviationAsync(incident.PublicId,
            new ResolveRecipientAccountDeviationRequest(accountId, "Seleccionar la Cuenta receptora") { RowVersion = incident.RowVersion });
        Assert.True(response.Status == UseCaseHttpStatus.Ok, System.Text.Json.JsonSerializer.Serialize(response.Value));
        var proposal = await db.ExecutionQueueItems.SingleAsync(item => item.EntityType == nameof(Account)
            && item.OperationType == ExecutionOperationTypes.UpdateConnectors);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        if (expiredBeforeApproval)
        {
            (await db.PersonOrganizationalAssignments.SingleAsync(item => item.Id == scenario.Target.Id)).ValidTo = DateTimeOffset.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }
        var approval = await db.ApprovalWorkflows.SingleAsync();
        var decision = await new AccessChangeTaskApplicationService(db, new LogicalContinuationActor(approver))
            .ApproveAsync(proposal.PublicId, new("Autorizar receptor", approval.PublicId));
        Assert.Equal(UseCaseHttpStatus.Ok, decision.Status);
        proposal.Status = ExecutionQueueStatuses.Running;
        proposal.LockedByWorkerName = "aplicar-receptor";
        proposal.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await model.ApplyModelByInternalIdAsync(proposal.Id, ct);
            await using var runtime = fixture.CreateContext();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await new ExecutionQueueService(runtime).HeartbeatByInternalIdAsync(proposal.Id, proposal.LockedByWorkerName,
                TimeSpan.FromMinutes(10), timeout.Token);
        }, isolationLevel: IsolationLevel.Serializable);
        await model.ApplyModelByInternalIdAsync(proposal.Id);

        await using var verify = fixture.CreateContext();
        var continuation = await verify.ExecutionQueueItems.SingleAsync(item => item.RequestSource == FormalLogicalAccountCause.ContinuationSource);
        Assert.Equal(registration.Id, continuation.ParentExecutionQueueItemId);
        Assert.Equal(frozenJson, (await verify.ExecutionQueueItems.FindAsync(source.Id))!.ResultJson);
        Assert.Equal(AccessDeviationStatuses.Closed, (await verify.AccessDeviations.SingleAsync()).Status);
        Assert.Empty(await new AccessDeviationQueryService(verify, null!).GetRecipientCausesAsync(incident.PublicId));
        var grants = await verify.AccessRemediationTasks.Where(task => task.RemediationType.EndsWith("Grant")).ToArrayAsync();
        if (expiredBeforeApproval) Assert.Empty(grants);
        else
        {
            var grant = Assert.Single(grants);
            Assert.Equal(candidate.AccountId, grant.AccountId);
            Assert.Equal(scenario.TargetPermission.Id, grant.TechnicalPermissionId);
            Assert.Equal("Asignación formal de prueba", grant.Justification);
            var authority = new PolicyAccessReconciliationExecutionScopeService(verify);
            Assert.Null(await authority.ValidateAsync(grant, personId, ExecutionOperationTypes.Grant, default));
            (await verify.PersonOrganizationalAssignments.SingleAsync(item => item.Id == scenario.Target.Id)).ValidTo = DateTimeOffset.UtcNow.AddSeconds(-1);
            await verify.SaveChangesAsync();
            Assert.NotNull(await authority.ValidateAsync(grant, personId, ExecutionOperationTypes.Grant, default));
        }
    }

    private sealed class LogicalContinuationActor(SysUser user) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => [SysRoleCodes.SuperAdministrator];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de causa formal";
        public string CorrelationId => "prueba-causa-formal";
        public string RequestPath => "/api/accessdeviations";
        public string HttpMethod => "POST";
    }
}
