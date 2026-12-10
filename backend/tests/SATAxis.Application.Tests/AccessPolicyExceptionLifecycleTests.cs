using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AccessPolicyExceptionLifecycleTests
{
    [Fact]
    public void RiskEntitiesUseTheConfirmedForeignKeysAndRevocationPolicy()
    {
        using var db = CreateDbContext();
        var deviation = db.Model.FindEntityType(typeof(AccessDeviation))!;
        var exception = db.Model.FindEntityType(typeof(AccessPolicyException))!;

        AssertForeignKey<AccessDeviation, AccessReconciliationRun>(deviation, nameof(AccessDeviation.AccessReconciliationRunId));
        AssertForeignKey<AccessDeviation, CertificationCampaign>(deviation, nameof(AccessDeviation.CertificationCampaignId));
        AssertForeignKey<AccessDeviation, CertificationItem>(deviation, nameof(AccessDeviation.CertificationItemId));
        AssertForeignKey<AccessDeviation, Person>(deviation, nameof(AccessDeviation.PersonId));
        AssertForeignKey<AccessDeviation, Account>(deviation, nameof(AccessDeviation.AccountId));
        AssertForeignKey<AccessDeviation, TechnicalPlatform>(deviation, nameof(AccessDeviation.TechnicalPlatformId));
        AssertForeignKey<AccessDeviation, BusinessApplication>(deviation, nameof(AccessDeviation.BusinessApplicationId));
        AssertForeignKey<AccessDeviation, BusinessApplicationConnector>(deviation, nameof(AccessDeviation.BusinessApplicationConnectorId));
        AssertForeignKey<AccessDeviation, TechnicalRole>(deviation, nameof(AccessDeviation.TechnicalRoleId));
        AssertForeignKey<AccessDeviation, TechnicalPermission>(deviation, nameof(AccessDeviation.TechnicalPermissionId));
        AssertForeignKey<AccessDeviation, SysUser>(deviation, nameof(AccessDeviation.AssignedSysUserId));
        AssertForeignKey<AccessPolicyException, CertificationCampaign>(exception, nameof(AccessPolicyException.CertificationCampaignId));
        AssertForeignKey<AccessPolicyException, CertificationItem>(exception, nameof(AccessPolicyException.CertificationItemId));
        AssertForeignKey<AccessPolicyException, AccessDeviation>(exception, nameof(AccessPolicyException.AccessDeviationId));
        AssertForeignKey<AccessPolicyException, SysUser>(exception, nameof(AccessPolicyException.ApprovedBySysUserId));
        Assert.Contains(exception.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { nameof(AccessPolicyException.Status), nameof(AccessPolicyException.ExpiresAt) })
            && index.GetFilter() == "[IsDeleted] = 0");

        foreach (var operation in new[]
                 {
                     ExecutionOperationTypes.Grant,
                     ExecutionOperationTypes.UpdateAttributes,
                     ExecutionOperationTypes.ExtendValidity,
                     ExecutionOperationTypes.Revoke
                 })
        {
            var policy = ModelActionExecutionPolicies.Find(
                ModelActionExecutionPolicies.AccessPolicyExceptionEntityType,
                operation);
            Assert.NotNull(policy);
            Assert.Equal(ActionExecutionModes.Governed, policy!.Mode);
            Assert.Equal(0, policy.RequiredApprovalCount);
            Assert.Equal(ActionExecutionModes.All, policy.AllowedModes);
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task GrantAndExtensionRemainIneffectiveUntilTheApprovedSnapshotIsApplied()
    {
        var requester = new TestCurrentSysUserService("solicitante-excepcion");
        var approver = new TestCurrentSysUserService("aprobador-excepcion");
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = new SataxisDbContext(fixture.Options, requester);
        var requesterUser = new SysUser
        {
            PublicId = requester.SysUserPublicId!.Value,
            Username = requester.Username,
            Email = "solicitante-excepcion@example.invalid",
            DisplayName = "Solicitante",
            IsActive = true
        };
        var approverUser = new SysUser
        {
            PublicId = approver.SysUserPublicId!.Value,
            Username = approver.Username,
            Email = "aprobador-excepcion@example.invalid",
            DisplayName = "Aprobador",
            IsActive = true
        };
        var approverRole = new SysRole
        {
            Code = SysRoleCodes.SuperAdministrator,
            Name = "Administrador",
            IsActive = true
        };
        db.SysUsers.AddRange(requesterUser, approverUser);
        db.SysRoles.Add(approverRole);
        db.SystemParameters.Add(new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = approverUser.Id, SysRoleId = approverRole.Id });
        await db.SaveChangesAsync();
        db.ActionGovernancePolicies.AddRange(
            Policy(ExecutionOperationTypes.Grant, 1, approverUser.PublicId),
            Policy(ExecutionOperationTypes.ExtendValidity, 1, approverUser.PublicId));
        await db.SaveChangesAsync();

        var requesterTasks = new AccessChangeTaskApplicationService(db, requester);
        var lifecycle = new AccessPolicyExceptionLifecycleService(db, requesterTasks, new NullAuditWriter());
        var firstExpiry = DateTimeOffset.UtcNow.AddDays(5);
        var request = await lifecycle.SaveAsync(null, new AccessPolicyException
        {
            Justification = "Concesión gobernada de prueba",
            ExpiresAt = firstExpiry
        });

        Assert.Equal(UseCaseHttpStatus.Created, request.Status);
        var proposal = await db.AccessPolicyExceptions.SingleAsync();
        Assert.Equal("PendingApproval", proposal.Status);
        Assert.Null(proposal.ApprovedBySysUserId);
        var grant = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Grant);
        Assert.Equal(ExecutionQueueStatuses.Paused, grant.Status);

        var approverTasks = new AccessChangeTaskApplicationService(db, approver);
        Assert.Equal(UseCaseHttpStatus.Ok, (await approverTasks.ApproveAsync(
            grant.PublicId,
            new AccessChangeApprovalDecisionRequest("Concesión revisada"))).Status);
        Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyChangeByInternalIdAsync(proposal.Id, grant.Id)).Status);
        grant.Status = ExecutionQueueStatuses.Completed;
        grant.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var active = await db.AccessPolicyExceptions.SingleAsync();
        Assert.Equal("Active", active.Status);
        Assert.Equal(approverUser.Id, active.ApprovedBySysUserId);
        var extendedExpiry = firstExpiry.AddDays(10);
        var extension = await lifecycle.SaveAsync(active.PublicId, new AccessPolicyException
        {
            Justification = "Prórroga gobernada de prueba",
            ExpiresAt = extendedExpiry,
            RowVersion = active.RowVersion
        }, operationReason: "Se extiende la excepción tras revisión");
        Assert.Equal(UseCaseHttpStatus.Created, extension.Status);
        Assert.Equal(firstExpiry, (await db.AccessPolicyExceptions.AsNoTracking().SingleAsync()).ExpiresAt);
        var extensionTask = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == ExecutionOperationTypes.ExtendValidity);
        await approverTasks.ApproveAsync(extensionTask.PublicId, new AccessChangeApprovalDecisionRequest("Prórroga revisada"));
        Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyChangeByInternalIdAsync(active.Id, extensionTask.Id)).Status);
        Assert.Equal(extendedExpiry, (await db.AccessPolicyExceptions.AsNoTracking().SingleAsync()).ExpiresAt);
    }

    [Fact]
    public async Task DefaultZeroApprovalGrantUsesTheRequesterOnlyWhenTheWorkerAppliesIt()
    {
        var requester = new TestCurrentSysUserService("solicitante-sin-aprobaciones");
        await using var db = CreateDbContext(requester);
        var requesterUser = new SysUser
        {
            PublicId = requester.SysUserPublicId!.Value,
            Username = requester.Username,
            DisplayName = "Solicitante sin aprobaciones",
            IsActive = true
        };
        db.SysUsers.Add(requesterUser);
        await db.SaveChangesAsync();

        var lifecycle = new AccessPolicyExceptionLifecycleService(
            db,
            new AccessChangeTaskApplicationService(db, requester));
        var requested = await lifecycle.SaveAsync(null, new AccessPolicyException
        {
            Justification = "Concesión con política predeterminada",
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(2)
        });

        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var proposal = await db.AccessPolicyExceptions.SingleAsync();
        Assert.Equal("PendingApplication", proposal.Status);
        Assert.Null(proposal.ApprovedBySysUserId);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Grant);
        Assert.Contains(task.Status, new[] { ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Queued });
        Assert.Equal(requesterUser.Id, task.RequestedBySysUserId);

        var applied = await lifecycle.ApplyChangeByInternalIdAsync(proposal.Id, task.Id);

        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        db.ChangeTracker.Clear();
        var active = await db.AccessPolicyExceptions.SingleAsync();
        Assert.Equal("Active", active.Status);
        Assert.Equal(requesterUser.Id, active.ApprovedBySysUserId);
    }

    [Fact]
    public async Task CancelledGrantDoesNotBlockANewProposalForTheSameTarget()
    {
        await using var db = CreateDbContext();
        var lifecycle = CreateLifecycleService(db);
        var first = await lifecycle.SaveAsync(null, new AccessPolicyException
        {
            AccessDeviationId = 77,
            Justification = "Primera propuesta cancelada",
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(2)
        });
        Assert.Equal(UseCaseHttpStatus.Created, first.Status);
        var cancelled = await db.AccessPolicyExceptions.SingleAsync();
        cancelled.Status = "Cancelled";
        var oldTask = await db.ExecutionQueueItems.SingleAsync();
        oldTask.Status = ExecutionQueueStatuses.Cancelled;
        await db.SaveChangesAsync();

        var second = await lifecycle.SaveAsync(null, new AccessPolicyException
        {
            AccessDeviationId = 77,
            Justification = "Nueva propuesta después de cancelar",
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(3)
        });

        Assert.Equal(UseCaseHttpStatus.Created, second.Status);
        Assert.Equal(2, await db.AccessPolicyExceptions.CountAsync());
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
    }

    [Fact]
    public async Task ExpiredRemediationExceptionCreatesANewGrantInsteadOfTryingToReactivateHistory()
    {
        var requester = new TestCurrentSysUserService("solicitante-remediacion-vencida");
        await using var db = CreateDbContext(requester);
        var requesterUser = new SysUser
        {
            PublicId = requester.SysUserPublicId!.Value,
            Username = requester.Username,
            DisplayName = "Solicitante",
            IsActive = true
        };
        db.SysUsers.Add(requesterUser);
        await db.SaveChangesAsync();
        var remediation = new AccessRemediationTask
        {
            TaskNumber = "REM-EXPIRED-EXCEPTION",
            Status = AccessRemediationStatuses.Created,
            AccessDeviationId = 701
        };
        var expired = new AccessPolicyException
        {
            AccessDeviationId = remediation.AccessDeviationId,
            ApprovedBySysUserId = requesterUser.Id,
            Justification = "Excepción histórica vencida",
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1),
            Status = "Active"
        };
        db.AddRange(remediation, expired);
        await db.SaveChangesAsync();
        var changeTasks = new AccessChangeTaskApplicationService(db, requester);
        var service = new AccessRemediationTaskService(
            db,
            new NullAuditWriter(),
            null!,
            requester,
            changeTasks: changeTasks);

        var result = await service.RegisterExceptionByInternalIdAsync(
            remediation.Id,
            new AccessRemediationExceptionRequest(
                "Nueva excepción temporal gobernada",
                DateTimeOffset.UtcNow.AddDays(3)));

        Assert.NotNull(result);
        Assert.Equal(2, await db.AccessPolicyExceptions.CountAsync());
        Assert.Equal("Active", (await db.AccessPolicyExceptions.SingleAsync(x => x.Id == expired.Id)).Status);
        var proposal = await db.AccessPolicyExceptions.SingleAsync(x => x.Id != expired.Id);
        Assert.Equal("PendingApplication", proposal.Status);
        Assert.Null(proposal.ApprovedBySysUserId);
        Assert.Equal(
            ExecutionOperationTypes.Grant,
            (await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == proposal.Id)).OperationType);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GovernedRevocationKeepsTheExceptionEffectiveUntilWorkerApplication()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = new SysUser { Username = "autoriza", Email = "autoriza@example.invalid", DisplayName = "Autorizante", IsActive = true };
        var campaign = new CertificationCampaign { Code = "CAMPANA", Name = "Campaña original", Type = "ByManager", Status = "Draft", Schedule = "Draft", ScopeJson = "{}" };
        db.AddRange(user, campaign); await db.SaveChangesAsync();
        var exception = CreateException(DateTimeOffset.UtcNow.AddDays(5));
        exception.CertificationCampaignId = campaign.Id; exception.CertificationItemId = null;
        exception.AccessDeviationId = null; exception.ApprovedBySysUserId = user.Id;
        db.AccessPolicyExceptions.Add(exception);
        await db.SaveChangesAsync();
        var service = CreateLifecycleService(db);

        var requested = await service.RevokeAsync(exception.PublicId, null);

        Assert.Equal(UseCaseHttpStatus.Created, requested.Status);
        var current = await db.AccessPolicyExceptions.IgnoreQueryFilters().SingleAsync(x => x.Id == exception.Id);
        Assert.Equal("Active", current.Status);
        Assert.False(current.IsDeleted);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ValidateMutationAsync(exception.PublicId))!.Status);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.RevokeAsync(exception.PublicId, null)).Status);

        var boundary = new AccessCatalogPublicBoundaryService(db);
        var pendingResponse = await boundary.ToResponseAsync(current);
        Assert.True(pendingResponse.IsEffective);
        Assert.True(pendingResponse.RevocationPending);
        Assert.False(pendingResponse.CanRevoke);
        Assert.NotNull(pendingResponse.RevocationTaskId);
        var pendingOperation = Assert.Single(pendingResponse.GovernedOperations);
        Assert.Equal(pendingResponse.RevocationTaskId, pendingOperation.TaskId);
        Assert.Equal(ExecutionOperationTypes.Revoke, pendingOperation.OperationType);

        var task = await db.ExecutionQueueItems.IgnoreQueryFilters()
            .SingleAsync(x => x.EntityType == ModelActionExecutionPolicies.AccessPolicyExceptionEntityType);
        var snapshot = await db.AccessChangeEntitySnapshots.IgnoreQueryFilters()
            .SingleAsync(x => x.ExecutionQueueItemId == task.Id);
        var approvedChange = JsonSerializer.Deserialize<AccessPolicyExceptionChangeSnapshot>(snapshot.AfterJson)!;
        Assert.Null(approvedChange.RevocationReason);
        Assert.DoesNotContain("Revocación administrativa", task.PayloadJson);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var applied = await service.ApplyRevokeByInternalIdAsync(exception.Id, task.Id);
        Assert.Equal(UseCaseHttpStatus.Ok, applied.Status);
        db.ChangeTracker.Clear();

        var revoked = await db.AccessPolicyExceptions.IgnoreQueryFilters().SingleAsync(x => x.Id == exception.Id);
        Assert.Equal("Revoked", revoked.Status);
        Assert.False(revoked.IsDeleted);
        Assert.Equal(exception.CertificationCampaignId, revoked.CertificationCampaignId);
        Assert.Equal(exception.CertificationItemId, revoked.CertificationItemId);
        Assert.Equal(exception.AccessDeviationId, revoked.AccessDeviationId);
        Assert.Equal(exception.ApprovedBySysUserId, revoked.ApprovedBySysUserId);
    }

    [Fact]
    public async Task NaturalExpiryIsAutomaticAndDoesNotCreateARevocationTask()
    {
        await using var db = CreateDbContext();
        var exception = CreateException(DateTimeOffset.UtcNow.AddMinutes(-1));
        db.AccessPolicyExceptions.Add(exception);
        await db.SaveChangesAsync();

        var response = await new AccessCatalogPublicBoundaryService(db).ToResponseAsync(exception);
        var revocation = await CreateLifecycleService(db).RevokeAsync(exception.PublicId, null);

        Assert.True(response.IsExpired);
        Assert.False(response.IsEffective);
        Assert.False(response.RevocationPending);
        Assert.False(response.CanRevoke);
        Assert.Equal(UseCaseHttpStatus.Conflict, revocation.Status);
        Assert.Empty(await db.ExecutionQueueItems.IgnoreQueryFilters().ToListAsync());
        Assert.Equal("Active", exception.Status);
        Assert.False(exception.IsDeleted);
    }

    [Fact]
    public async Task ActiveReconciliationIsProjectedAndBlocksAnotherExceptionMutation()
    {
        await using var db = CreateDbContext();
        var exception = CreateException(DateTimeOffset.UtcNow.AddDays(5));
        db.AccessPolicyExceptions.Add(exception);
        await db.SaveChangesAsync();
        var reconciliation = new ExecutionQueueItem
        {
            EntityType = ModelActionExecutionPolicies.AccessPolicyExceptionEntityType,
            EntityId = exception.Id,
            JobType = ExecutionQueueTypes.AccessModelReconciliation,
            OperationType = ExecutionOperationTypes.Reconcile,
            QueueName = ExecutionQueueNames.IamAccess,
            Status = ExecutionQueueStatuses.Queued,
            PayloadJson = "{}",
            ResultJson = "{}"
        };
        db.ExecutionQueueItems.Add(reconciliation);
        await db.SaveChangesAsync();

        var response = await new AccessCatalogPublicBoundaryService(db).ToResponseAsync(exception);
        var blocked = await CreateLifecycleService(db).ValidateMutationAsync(exception.PublicId);

        var operation = Assert.Single(response.GovernedOperations);
        Assert.Equal(reconciliation.PublicId, operation.TaskId);
        Assert.Equal(ExecutionOperationTypes.Reconcile, operation.OperationType);
        Assert.True(response.ChangePending);
        Assert.False(response.CanRevoke);
        Assert.NotNull(blocked);
        Assert.Equal(UseCaseHttpStatus.Conflict, blocked!.Status);
    }

    [Fact]
    public void WorkerAcceptsGovernedChangesAndRevocationForAccessPolicyExceptions()
    {
        var root = FindRepositoryRoot();
        var worker = File.ReadAllText(Path.Combine(
            root,
            "backend",
            "src",
            "SATAxis.Worker",
            "QueueProcessing",
            "AccessImpactQueueJobHandler.cs"));

        Assert.Contains("var isDeletion = !isAccessPolicyException", worker, StringComparison.Ordinal);
        Assert.Contains("ExecutionOperationTypes.Revoke", worker, StringComparison.Ordinal);
        Assert.Contains("ApplyRevokeByInternalIdAsync", worker, StringComparison.Ordinal);
        Assert.Contains("ExecutionOperationTypes.ExtendValidity", worker, StringComparison.Ordinal);
        Assert.Contains("ApplyChangeByInternalIdAsync", worker, StringComparison.Ordinal);
    }

    [Fact]
    public void PendingLifecycleQueriesDoNotCallLocalMethodsInsideEfPredicates()
    {
        var root = FindRepositoryRoot();
        var files = new[]
        {
            Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "AccessPolicyExceptionLifecycleService.cs"),
            Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "SoDRuleLifecycleService.cs"),
            Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "MatrixGroupManagementService.cs"),
            Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "SysUserSecurityAssignmentService.cs"),
            Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "SysSecurityCatalogService.cs"),
            Path.Combine(root, "backend", "src", "SATAxis.Infrastructure", "Operations", "SysSecurityLifecycleRules.cs")
        };

        Assert.All(files, file =>
            Assert.DoesNotContain("IsPendingStatus(x.Status)", File.ReadAllText(file), StringComparison.Ordinal));
    }

    private static void AssertForeignKey<TEntity, TPrincipal>(
        Microsoft.EntityFrameworkCore.Metadata.IEntityType entityType,
        string propertyName
    )
    {
        var foreignKey = Assert.Single(entityType.GetForeignKeys(), candidate =>
            candidate.Properties.Select(property => property.Name).SequenceEqual(new[] { propertyName }));
        Assert.Equal(typeof(TPrincipal), foreignKey.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior);
    }

    private static AccessPolicyExceptionLifecycleService CreateLifecycleService(SataxisDbContext db)
    {
        return new(db, new AccessChangeTaskApplicationService(db, new TestCurrentSysUserService()));
    }

    private static AccessPolicyException CreateException(DateTimeOffset expiresAt)
    {
        return new()
        {
            CertificationCampaignId = 101,
            CertificationItemId = 202,
            AccessDeviationId = 303,
            ApprovedBySysUserId = 404,
            Justification = "Excepción de prueba",
            ExpiresAt = expiresAt,
            Status = "Active"
        };
    }

    private static ActionGovernancePolicy Policy(string operationType, int approvals, Guid? approverId = null) => new()
    {
        Code = $"EXCEPTION_{operationType.ToUpperInvariant()}",
        Name = $"Excepción {operationType}",
        EntityType = ModelActionExecutionPolicies.AccessPolicyExceptionEntityType,
        OperationType = operationType,
        ExecutionMode = ActionExecutionModes.Governed,
        RequiredApprovalCount = approvals,
        ApprovalLevels = approverId.HasValue ? [new ApprovalLevelDefinition { UserId = approverId.Value }] : [],
        Status = GovernancePolicyStatuses.Active
    };

    private static SataxisDbContext CreateDbContext(ICurrentSysUserService? current = null)
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"access-policy-exception-lifecycle-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options, current ?? new TestCurrentSysUserService());
    }

    private static string FindRepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "backend"))
                && Directory.Exists(Path.Combine(current.FullName, "frontend"))) return current.FullName;
            current = current.Parent;
        }
        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio.");
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public TestCurrentSysUserService(string username = "prueba-excepciones-acceso")
        {
            Username = username;
        }

        public Guid? SysUserPublicId { get; } = Guid.NewGuid();
        public string Username { get; }
        public IReadOnlyList<string> Roles => new[] { "SUPER_ADMIN" };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "access-policy-exception-lifecycle-test";
        public string RequestPath => "/tests/access-policy-exception-lifecycle";
        public string HttpMethod => "POST";
    }

    private sealed class NullAuditWriter : IAuditWriter
    {
        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null) => Task.CompletedTask;
    }
}
