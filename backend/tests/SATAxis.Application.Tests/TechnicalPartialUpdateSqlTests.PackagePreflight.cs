using Microsoft.EntityFrameworkCore;
using System.Reflection;
using System.Text.Json;
using SATAxis.Application.Access;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    private static async Task<List<ApprovalLevelDefinition>> PackageApprovalLevelsAsync(SATAxis.Infrastructure.Data.SataxisDbContext db)
    {
        var role = await db.SysRoles.FirstOrDefaultAsync(x => x.Code == SysRoleCodes.SuperAdministrator);
        if (role is null)
        {
            role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador de prueba", IsActive = true };
            db.SysRoles.Add(role);
        }
        var users = Enumerable.Range(1, 3).Select(index => new SysUser { Username = $"package-approver-{index}",
            Email = $"package-approver-{index}@example.invalid", DisplayName = $"Aprobador {index}", IsActive = true }).ToArray();
        db.SysUsers.AddRange(users);
        await db.SaveChangesAsync();
        db.SysUserRoles.AddRange(users.Select(user => new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }));
        await db.SaveChangesAsync();
        return users.Select(user => new ApprovalLevelDefinition { UserId = user.PublicId }).ToList();
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FrozenPackageRetirementPreservesOtherOriginsAndDoesNotExpandChangedRoot()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var local = await db.TechnicalPermissions.SingleAsync();
        local.Name = "Permiso conservado";
        var root = await db.TechnicalRoles.SingleAsync();
        var connector = await db.Connectors.SingleAsync();
        connector.SupportsRemediation = true;
        connector.ReadOnlyMode = false;
        var platform = await db.TechnicalPlatforms.SingleAsync();
        var application = new BusinessApplication { Code = "REMOTE", Name = "Aplicación remota" };
        var person = new Person { EmployeeNumber = "RETIRE", FirstName = "Persona", LastName = "Retiro" };
        var labor = new LaborRole { Code = "PRESERVE", Name = "Otro origen vigente" };
        db.AddRange(application, person, labor);
        await db.SaveChangesAsync();
        var relation = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
        var resource = new TechnicalAccessResource { Code = "REMOTE", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "GRUPO_REMOTO_FICTICIO", ExternalReferenceType = "SamAccountName",
            TechnicalConnectionId = connector.TechnicalConnectionId, BusinessApplicationId = application.Id };
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "cuenta_ficticia" };
        db.AddRange(relation, resource, account);
        await db.SaveChangesAsync();
        var remote = new TechnicalPermission { Code = "REMOTE", Name = "Permiso remoto", BusinessApplicationId = application.Id,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Action = "AdGroupMembership" };
        var identity = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
            TechnicalConnectionId = connector.TechnicalConnectionId, ExternalAccountId = Guid.NewGuid().ToString(),
            ExternalAccountIdType = "ObjectGuid", ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
        db.AddRange(remote, identity,
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id, TechnicalPermissionId = local.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = labor.Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        await db.SaveChangesAsync();
        var localRelation = await db.BusinessApplicationConnectors.SingleAsync(value => value.BusinessApplicationId == local.BusinessApplicationId);
        db.AddRange(new ApplicationConnectorAccountRecipient { PersonId = person.Id, BusinessApplicationConnectorId = localRelation.Id, AccountTechnicalConnectionId = identity.Id },
            new ApplicationConnectorAccountRecipient { PersonId = person.Id, BusinessApplicationConnectorId = relation.Id, AccountTechnicalConnectionId = identity.Id },
            new AccountTechnicalPermissionAssignment { AccountId = account.Id, TechnicalPermissionId = local.Id,
                ObservedState = TechnicalAccessAssignmentStates.Present, DesiredState = TechnicalAccessAssignmentStates.Present },
            new AccountTechnicalPermissionAssignment { AccountId = account.Id, TechnicalPermissionId = remote.Id,
                ObservedState = TechnicalAccessAssignmentStates.Present, DesiredState = TechnicalAccessAssignmentStates.Absent });
        foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
            db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = remote.Id, OperationType = operation,
                ExecutionMode = operation == "Revoke" ? "Unavailable" : "InheritConnector" });
        (await db.TechnicalPermissionOperations.SingleAsync(value => value.TechnicalPermissionId == local.Id && value.OperationType == "Revoke")).ExecutionMode = "Unavailable";
        var frozen = new PolicyAccessReconciliationScope([], [], [local.Id, remote.Id],
            RemovedTechnicalPermissionIds: [local.Id, remote.Id], GrantTechnicalRoleIds: [], GrantTechnicalPermissionIds: []);
        var origin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.LaborRoleRemoval, EntityType = nameof(Person), EntityId = person.Id,
            Status = ExecutionQueueStatuses.Completed, ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), person.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = frozen }).Write("{}") };
        var task = new AccessRemediationTask { PersonId = person.Id, AccountId = account.Id, TechnicalPermissionId = remote.Id,
            RemediationType = "GovernedPermissionRevoke", Status = AccessRemediationStatuses.PendingExecution,
            Justification = "Retirar el paquete congelado conservando otros orígenes vigentes.",
            IsAutomatic = true, IsDryRunOnly = false };
        db.AddRange(origin, task);
        await db.SaveChangesAsync();
        task.ApplicationConnectorAccountRecipientId = await db.ApplicationConnectorAccountRecipients
            .Where(value => value.BusinessApplicationConnectorId == relation.Id).Select(value => value.Id).SingleAsync();
        task.AccountTechnicalConnectionId = identity.Id;
        task.ConnectorId = connector.Id;
        task.BusinessApplicationId = application.Id;
        task.TechnicalPlatformId = platform.Id;
        db.Add(new AccessRemediationTaskOrigin { ExecutionQueueItemId = origin.Id, AccessRemediationTaskId = task.Id });
        // La raíz ya no representa el paquete retirado: un reintento no debe consultarla.
        root.Status = "Inactive";
        var unrelated = new TechnicalRole { Code = "UNRELATED", Name = "Contenedor ajeno" };
        db.Add(unrelated);
        await db.SaveChangesAsync();
        db.AddRange(new TechnicalRoleComposition { ReceivingTechnicalRoleId = root.Id, ContributingTechnicalRoleId = unrelated.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = unrelated.Id, ContributingTechnicalRoleId = root.Id });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var preflight = new TechnicalRolePackagePreflightService(db);
        var issues = await preflight.ValidateTaskAsync(task, true, default);
        Assert.Single(issues);
        Assert.Contains("Revocar de Permiso remoto", issues[0], StringComparison.Ordinal);
        Assert.DoesNotContain(issues, issue => issue.Contains(local.Name, StringComparison.Ordinal));
        (await db.AccountTechnicalPermissionAssignments.SingleAsync(value => value.TechnicalPermissionId == remote.Id)).ObservedState = TechnicalAccessAssignmentStates.Unknown;
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Contains(await preflight.ValidateTaskAsync(task, true, default), issue => issue.Contains("Revocar de Permiso remoto", StringComparison.Ordinal));
        (await db.AccountTechnicalPermissionAssignments.SingleAsync(value => value.TechnicalPermissionId == remote.Id)).ObservedState = TechnicalAccessAssignmentStates.Present;
        (await db.TechnicalPermissionOperations.SingleAsync(value => value.TechnicalPermissionId == remote.Id && value.OperationType == "Revoke")).ExecutionMode = "InheritConnector";
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Empty(await preflight.ValidateTaskAsync(task, true, default));
        var levels = await PackageApprovalLevelsAsync(db);
        var targetPolicy = new AccessGovernancePolicy { Code = "REMOTE-REVOKE", Name = "Gobierno del permiso retirado",
            TechnicalPermissionId = remote.Id, RequiredApprovalCount = 1, ApprovalLevels = levels.Take(1).ToList(), Status = "Active" };
        db.AddRange(targetPolicy, new AccountTechnicalPermissionAssignmentSource
        {
            AccountTechnicalPermissionAssignmentId = await db.AccountTechnicalPermissionAssignments
                .Where(value => value.TechnicalPermissionId == remote.Id).Select(value => value.Id).SingleAsync(),
            RequestedTechnicalRoleId = root.Id, SourceReference = "Paquete retirado", SourceName = "Paquete retirado", SourceRouteKey = "historical-package",
            ClosedAt = DateTimeOffset.UtcNow, Status = TechnicalAccessAssignmentSourceStatuses.Closed,
            ResolutionPathsJson = JsonSerializer.Serialize(new[] { new[] { new TechnicalRoleResolutionStep(root.Id, null) } })
        });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db));
        await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Retiro congelado",
            internalOriginExecutionQueueItemId: origin.Id, reconciliationScope: frozen);
        Assert.DoesNotContain(await db.AccessRemediationTasks.ToArrayAsync(), value => value.TechnicalPermissionId == local.Id);
        task = await db.AccessRemediationTasks.SingleAsync(value => value.Id == task.Id);
        Assert.Equal(1, task.RequiredApprovalCount);
        Assert.Contains(targetPolicy.PublicId.ToString(), task.GovernancePolicyIds);
        Assert.Contains(root.Id.ToString(), task.AssignmentSourcesSnapshotJson);
        Assert.Empty(await preflight.ValidateTaskAsync(task, true, default));
        var changedPolicy = await db.AccessGovernancePolicies.SingleAsync(value => value.Id == targetPolicy.Id);
        changedPolicy.RequiredApprovalCount = 2;
        changedPolicy.ApprovalLevels = levels.Take(2).ToList();
        await Assert.ThrowsAsync<GovernancePolicyChangeBlockedException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        var approver = await db.SysUsers.SingleAsync(user => user.PublicId == levels[0].UserId);
        var approvals = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, new GovernanceActor(approver));
        task = (await approvals.ApproveAsync(task.PublicId, "Aprobar el retiro congelado."))!;
        Assert.Equal(AccessRemediationStatuses.Approved, task.Status);
        changedPolicy = await db.AccessGovernancePolicies.SingleAsync(value => value.Id == targetPolicy.Id);
        changedPolicy.RequiredApprovalCount = 2;
        changedPolicy.ApprovalLevels = levels.Take(2).ToList();
        (await db.AccountTechnicalPermissionAssignments.SingleAsync(value => value.TechnicalPermissionId == remote.Id)).ObservedState = TechnicalAccessAssignmentStates.Unknown;
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Equal(1, task.RequiredApprovalCount);
        // La política nueva no sustituye una autorización ya completada.
        Assert.Empty(await preflight.ValidateTaskAsync(task, true, default));
        await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Gobierno actualizado del retiro",
            internalOriginExecutionQueueItemId: origin.Id, reconciliationScope: frozen);
        task = await db.AccessRemediationTasks.SingleAsync(value => value.Id == task.Id);
        Assert.Equal(1, task.RequiredApprovalCount);
        Assert.Empty(await preflight.ValidateTaskAsync(task, true, default));
        var otherDestinationPolicy = new AccessGovernancePolicy { Code = "PACKAGE-DESTINATION", Name = "Gobierno de otro destino congelado",
            TechnicalPermissionId = local.Id, RequiredApprovalCount = 3, ApprovalLevels = levels, RequiresEvidence = true, Status = "Active" };
        db.Add(otherDestinationPolicy);
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Empty(await preflight.ValidateTaskAsync(task, true, default));
        await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Gobierno del paquete congelado completo",
            internalOriginExecutionQueueItemId: origin.Id, reconciliationScope: frozen);
        task = await db.AccessRemediationTasks.SingleAsync(value => value.Id == task.Id);
        Assert.Equal(1, task.RequiredApprovalCount);
        Assert.False(task.RequiresEvidence);
        Assert.Contains(targetPolicy.PublicId.ToString(), task.GovernancePolicyIds);
        Assert.DoesNotContain(otherDestinationPolicy.PublicId.ToString(), task.GovernancePolicyIds);
        Assert.Empty(await preflight.ValidateTaskAsync(task, true, default));
        Assert.DoesNotContain(await db.AccessRemediationTasks.ToArrayAsync(), value => value.TechnicalPermissionId == local.Id);
        var secondScope = new PolicyAccessReconciliationScope([], [], [remote.Id], RemovedTechnicalPermissionIds: [remote.Id],
            GrantTechnicalRoleIds: [], GrantTechnicalPermissionIds: []);
        var secondOrigin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.LaborRoleRemoval, EntityType = nameof(Person), EntityId = person.Id,
            Status = ExecutionQueueStatuses.Completed, ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), person.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = secondScope }).Write("{}") };
        db.Add(secondOrigin);
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Segundo origen sobre el mismo acceso",
            internalOriginExecutionQueueItemId: secondOrigin.Id, reconciliationScope: secondScope);
        task = await db.AccessRemediationTasks.SingleAsync(value => value.Id == task.Id);
        Assert.Equal(1, task.RequiredApprovalCount);
        Assert.DoesNotContain(otherDestinationPolicy.PublicId.ToString(), task.GovernancePolicyIds);
        Assert.Equal(2, await db.Set<AccessRemediationTaskOrigin>().CountAsync(value => value.AccessRemediationTaskId == task.Id));
        Assert.Empty(await preflight.ValidateTaskAsync(task, true, default));
        Assert.Equal(frozen.TechnicalPermissionIds,
            PolicyAccessReconciliationCheckpoint.Read((await db.ExecutionQueueItems.SingleAsync(value => value.Id == origin.Id)).ResultJson)!.PersonScopes[person.Id].TechnicalPermissionIds);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var disappearance = await db.Database.BeginTransactionAsync();
            (await db.Accounts.SingleAsync(value => value.Id == account.Id)).IsDeleted = true;
            await db.SaveChangesAsync(); db.ChangeTracker.Clear();
            Assert.Contains(await preflight.ValidateTaskAsync(task, true, default), issue => issue.Contains("no está operable", StringComparison.Ordinal));
            await disappearance.RollbackAsync(); db.ChangeTracker.Clear();
        });
        var completed = await db.AccessRemediationTasks.SingleAsync(value => value.Id == task.Id);
        completed.Status = AccessRemediationStatuses.Verified;
        var observedRetirement = await db.AccountTechnicalPermissionAssignments.SingleAsync(value => value.TechnicalPermissionId == remote.Id);
        observedRetirement.ObservedState = TechnicalAccessAssignmentStates.Absent;
        observedRetirement.LastVerifiedAt = DateTimeOffset.UtcNow;
        (await db.TechnicalPermissionOperations.SingleAsync(value => value.TechnicalPermissionId == remote.Id && value.OperationType == "Revoke")).ExecutionMode = "Unavailable";
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Empty(await preflight.ValidateTaskAsync(completed, true, default));
        var retry = await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Reintento después del retiro verificado",
            internalOriginExecutionQueueItemId: origin.Id, reconciliationScope: frozen);
        Assert.Equal(0, retry.GeneratedTasks);
        Assert.Equal(AccessRemediationStatuses.Verified, (await db.AccessRemediationTasks.SingleAsync(value => value.Id == task.Id)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task LogicalPackageBlocksEveryTaskUntilRecipientsAndOperationsAreAvailable() => VerifyLogicalPackageAsync(false);

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task ReconciledLogicalPackageFreezesTheResponsibilityOfEachDestination() => VerifyLogicalPackageAsync(true);

    private static async Task VerifyLogicalPackageAsync(bool contextual)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var root = await db.TechnicalRoles.SingleAsync();
        var local = await db.TechnicalPermissions.SingleAsync();
        var connector = await db.Connectors.SingleAsync();
        connector.SupportsRemediation = true;
        connector.ReadOnlyMode = false;
        var platform = await db.TechnicalPlatforms.SingleAsync();
        var application = new BusinessApplication { Code = "REMOTE", Name = "Aplicación remota" };
        var person = new Person { EmployeeNumber = "PACKAGE", FirstName = "Persona", LastName = "Paquete" };
        var labor = new LaborRole { Code = "PACKAGE", Name = "Rol Laboral del paquete" };
        db.AddRange(application, person, labor);
        await db.SaveChangesAsync();
        var remoteRelation = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
        var resource = new TechnicalAccessResource
        {
            Code = "REMOTE", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "GRUPO_REMOTO_FICTICIO", ExternalReferenceType = "SamAccountName",
            TechnicalConnectionId = connector.TechnicalConnectionId, BusinessApplicationId = application.Id
        };
        var firstAccount = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "cuenta_ficticia_a" };
        var secondAccount = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "cuenta_ficticia_b" };
        db.AddRange(remoteRelation, resource, firstAccount, secondAccount);
        await db.SaveChangesAsync();
        var remote = new TechnicalPermission { Code = "REMOTE", Name = "Permiso remoto", BusinessApplicationId = application.Id,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Action = "AdGroupMembership" };
        var identities = new[] { firstAccount, secondAccount }.Select(account => new AccountTechnicalConnection
        {
            AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId,
            ExternalAccountId = Guid.NewGuid().ToString(), ExternalAccountIdType = "ObjectGuid",
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified
        }).ToArray();
        db.Add(remote); db.AddRange(identities);
        db.AddRange(new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = root.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = labor.Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        await db.SaveChangesAsync();
        db.AddRange(new TechnicalRolePermission { TechnicalRoleId = root.Id, TechnicalPermissionId = local.Id },
            new TechnicalRolePermission { TechnicalRoleId = root.Id, TechnicalPermissionId = remote.Id },
            new ApplicationConnectorAccountRecipient { PersonId = person.Id, AccountTechnicalConnectionId = identities[0].Id,
                BusinessApplicationConnectorId = (await db.BusinessApplicationConnectors.SingleAsync(value => value.BusinessApplicationId == local.BusinessApplicationId)).Id });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var graph = new TechnicalRoleGraphResolutionService(db);
        var resolution = await graph.ResolveAsync([root.Id], "Grant");
        var preflight = new TechnicalRolePackagePreflightService(db);
        var issues = await preflight.ValidateAsync(person.Id, resolution, true, default);
        Assert.Contains(issues, issue => issue.UnavailableRecipient == (application.PublicId, connector.PublicId)
            && issue.Message.Contains("Cuenta receptora", StringComparison.Ordinal));
        Assert.Contains(issues, issue => issue.UnavailableRecipient is null
            && issue.Message.Contains("Asignar de Permiso remoto", StringComparison.Ordinal));

        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db));
        var result = await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Prueba del paquete",
            reconciliationScope: new PolicyAccessReconciliationScope([root.Id], [], [], AccountIds: [firstAccount.Id, secondAccount.Id]));
        Assert.Equal("NeedsAttention", result.Outcome);
        Assert.Equal(1, result.MissingRecipients);
        Assert.Equal(0, result.GeneratedTasks);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.DoesNotContain(await db.ExecutionQueueItems.ToArrayAsync(), item => item.JobType == ExecutionQueueTypes.AccessRemediationExecution);
        var expected = (await new EffectiveAccessCalculationService(db).CalculateAsync(person.Id, DateTimeOffset.UtcNow))!;
        Assert.Contains(expected.Roles, access => access.AccessId == root.Id && access.Expected);
        Assert.Contains(expected.Permissions, access => access.AccessId == remote.Id && access.Expected);

        db.Add(new ApplicationConnectorAccountRecipient { PersonId = person.Id, BusinessApplicationConnectorId = remoteRelation.Id,
            AccountTechnicalConnectionId = identities[1].Id });
        foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
            db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = remote.Id, OperationType = operation,
                ExecutionMode = operation == "Grant" ? "Unavailable" : "InheritConnector" });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        result = await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Operación ausente",
            reconciliationScope: new PolicyAccessReconciliationScope([root.Id], [], []));
        Assert.Equal("NeedsAttention", result.Outcome);
        Assert.Equal(0, result.MissingRecipients);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());

        (await db.TechnicalPermissionOperations.SingleAsync(value => value.TechnicalPermissionId == remote.Id && value.OperationType == "Grant")).ExecutionMode = "InheritConnector";
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Empty(await preflight.ValidateAsync(person.Id, resolution, true, default));
        var levels = await PackageApprovalLevelsAsync(db);
        var localPolicy = new AccessGovernancePolicy { Code = "LOCAL", Name = "Política local", TechnicalPermissionId = local.Id,
            RequiredApprovalCount = 1, ApprovalLevels = levels.Take(1).ToList(), Status = "Active" };
        var remotePolicy = new AccessGovernancePolicy { Code = "REMOTE", Name = "Política remota", TechnicalPermissionId = remote.Id,
            RequiredApprovalCount = 2, ApprovalLevels = levels.Take(2).ToList(), RequiresEvidence = true, Status = "Active" };
        if (contextual)
        {
            var owners = new[]
            {
                new Person { EmployeeNumber = "PAQUETE-LOCAL", FirstName = "Responsable", LastName = "Local" },
                new Person { EmployeeNumber = "PAQUETE-REMOTO", FirstName = "Responsable", LastName = "Remoto" }
            };
            db.AddRange(owners);
            await db.SaveChangesAsync();
            (await db.BusinessApplications.SingleAsync(x => x.Id == local.BusinessApplicationId)).FunctionalOwnerPersonId = owners[0].Id;
            (await db.BusinessApplications.SingleAsync(x => x.Id == application.Id)).FunctionalOwnerPersonId = owners[1].Id;
            (await db.SysUsers.SingleAsync(x => x.PublicId == levels[0].UserId)).PersonId = owners[0].Id;
            (await db.SysUsers.SingleAsync(x => x.PublicId == levels[1].UserId)).PersonId = owners[1].Id;
            var functional = new ApprovalLevelDefinition { SourceId = "Targets.ApplicationFunctional", Label = "Responsable funcional" };
            localPolicy.Flows = [new(Guid.NewGuid(), "Local", ["Grant", "Revoke"], [functional])];
            remotePolicy.Flows = [new(Guid.NewGuid(), "Remoto", ["Grant", "Revoke"], [functional, levels[2]])];
            db.Add(new AccessGovernancePolicy { Code = "ROOT", Name = "Política del contenedor", TechnicalRoleId = root.Id,
                RequiredApprovalCount = 1, ApprovalLevels = levels.Take(1).ToList(), Status = "Active" });
        }
        db.AddRange(localPolicy, remotePolicy);
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        result = await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Paquete válido",
            reconciliationScope: new PolicyAccessReconciliationScope([root.Id], [], []));
        Assert.Equal(2, result.GeneratedTasks);
        var plannedIds = await db.AccessRemediationTasks.OrderBy(task => task.Id).Select(task => task.Id).ToArrayAsync();
        Assert.Equal(2, plannedIds.Length);
        var plannedTasks = await db.AccessRemediationTasks.ToArrayAsync();
        Assert.All(plannedTasks, planned => Assert.Equal(AccessRemediationStatuses.PendingApproval, planned.Status));
        var localTask = Assert.Single(plannedTasks, planned => planned.TechnicalPermissionId == local.Id);
        Assert.Equal(1, localTask.RequiredApprovalCount);
        Assert.True(localTask.RequiresJustification);
        Assert.False(localTask.RequiresEvidence);
        Assert.Equal(localPolicy.PublicId.ToString(), localTask.GovernancePolicyIds);
        var remoteTask = Assert.Single(plannedTasks, planned => planned.TechnicalPermissionId == remote.Id);
        Assert.Equal(2, remoteTask.RequiredApprovalCount);
        Assert.True(remoteTask.RequiresJustification);
        Assert.True(remoteTask.RequiresEvidence);
        Assert.Equal(remotePolicy.PublicId.ToString(), remoteTask.GovernancePolicyIds);
        if (contextual)
        {
            var workflows = await db.ApprovalWorkflows.AsNoTracking().Where(x => x.IsCurrent && x.SourceType == "Access").ToArrayAsync();
            var localResolution = Assert.Single(workflows, x => x.SourceId == localTask.PublicId).Resolution!;
            var remoteResolution = Assert.Single(workflows, x => x.SourceId == remoteTask.PublicId).Resolution!;
            Assert.Null(localResolution.BlockReason);
            Assert.Null(remoteResolution.BlockReason);
            Assert.Equal(levels[0].UserId, Assert.Single(localResolution.Obligations).UserId);
            Assert.Equal(levels[1].UserId, Assert.Single(remoteResolution.Obligations, x => x.Level == 1).UserId);
            Assert.Equal(levels[2].UserId, Assert.Single(remoteResolution.Obligations, x => x.Level == 2).UserId);
            Assert.DoesNotContain(await db.ExecutionQueueItems.ToArrayAsync(), item => item.JobType == ExecutionQueueTypes.AccessRemediationExecution);
            return;
        }
        Assert.Empty(await preflight.ValidateTaskAsync(localTask, true, default));
        Assert.Empty(await preflight.ValidateTaskAsync(remoteTask, true, default));
        var capabilityTask = await db.AccessRemediationTasks.SingleAsync(planned => planned.TechnicalPermissionId == local.Id);
        capabilityTask.Status = AccessRemediationStatuses.PendingExecution;
        capabilityTask.ApprovalCount = capabilityTask.RequiredApprovalCount;
        var remoteRecipient = await db.ApplicationConnectorAccountRecipients.SingleAsync(value =>
            value.BusinessApplicationConnectorId == remoteRelation.Id);
        remoteRecipient.IsDeleted = true;
        remoteRecipient.DeletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var capabilityRow = await new AccessRemediationTaskService(db, null!, null!, null!)
            .GetOperationalAsync(capabilityTask.PublicId);
        Assert.Contains("Cuenta receptora", capabilityRow!.QueueBlockReason, StringComparison.Ordinal);
        capabilityTask = await db.AccessRemediationTasks.SingleAsync(value => value.Id == capabilityTask.Id);
        capabilityTask.Status = AccessRemediationStatuses.PendingApproval;
        capabilityTask.ApprovalCount = 0;
        remoteRecipient = await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync(value =>
            value.Id == remoteRecipient.Id);
        remoteRecipient.IsDeleted = false;
        remoteRecipient.DeletedAt = null;
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var changedPolicy = await db.AccessGovernancePolicies.SingleAsync(policy => policy.Id == remotePolicy.Id);
        changedPolicy.RequiredApprovalCount = 3;
        changedPolicy.ApprovalLevels = levels;
        await Assert.ThrowsAsync<GovernancePolicyChangeBlockedException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        Assert.Empty(await preflight.ValidateTaskAsync(await db.AccessRemediationTasks.SingleAsync(value => value.Id == remoteTask.Id), true, default));
        await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Revalidación del gobierno",
            reconciliationScope: new PolicyAccessReconciliationScope([root.Id], [], []));
        Assert.Equal(plannedIds, await db.AccessRemediationTasks.OrderBy(task => task.Id).Select(task => task.Id).ToArrayAsync());
        Assert.Equal(1, (await db.AccessRemediationTasks.SingleAsync(value => value.Id == localTask.Id)).RequiredApprovalCount);
        Assert.Equal(2, (await db.AccessRemediationTasks.SingleAsync(value => value.Id == remoteTask.Id)).RequiredApprovalCount);
        Assert.Empty(await preflight.ValidateTaskAsync(await db.AccessRemediationTasks.SingleAsync(value => value.Id == remoteTask.Id), true, default));
        foreach (var (taskId, approverIndex) in new[] { (localTask.PublicId, 0), (remoteTask.PublicId, 0), (remoteTask.PublicId, 1) })
        {
            var approver = await db.SysUsers.SingleAsync(user => user.PublicId == levels[approverIndex].UserId);
            var approvals = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, new GovernanceActor(approver));
            Assert.NotNull(await approvals.ApproveAsync(taskId, "Aprobar el destino del paquete de prueba."));
        }
        db.ChangeTracker.Clear();
        changedPolicy = await db.AccessGovernancePolicies.SingleAsync(policy => policy.Id == remotePolicy.Id);
        changedPolicy.RequiredApprovalCount = 3;
        changedPolicy.ApprovalLevels = levels;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(2, (await db.AccessRemediationTasks.SingleAsync(value => value.Id == remoteTask.Id)).RequiredApprovalCount);
        Assert.Empty(await preflight.ValidateTaskAsync(await db.AccessRemediationTasks.SingleAsync(value => value.Id == remoteTask.Id), true, default));
        (await db.Connectors.SingleAsync()).SupportsRemediation = false;
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Empty(await preflight.ValidateAsync(person.Id, resolution, true, default));
        (await db.AccountTechnicalConnections.SingleAsync(value => value.Id == identities[1].Id)).ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution;
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Contains(await preflight.ValidateAsync(person.Id, resolution, true, default),
            issue => issue.Message.Contains("todavía no está verificada", StringComparison.Ordinal));
        Assert.Empty(await preflight.ValidateAsync(person.Id, resolution, false, default));
        // La segunda comprobación ocurre después de preparar la tarea, justo antes del efecto externo.
        var worker = new AccessImpactService(db, null!, null!, null!);
        var task = new AccessRemediationTask
        {
            PersonId = person.Id, AccountId = firstAccount.Id, TechnicalPermissionId = local.Id,
            RemediationType = "GovernedPermissionGrant", Status = AccessRemediationStatuses.PendingExecution,
            IsAutomatic = true, IsDryRunOnly = false,
            EffectiveOperationSnapshotJson = JsonSerializer.Serialize(new { RoleResolution = resolution })
        };
        var request = new AutomatedRemediationRequest(IsDryRun: false, Operation: "Grant");
        var identity = typeof(AccessImpactService).GetMethod("CreateAccessRemediationExecutionIdentity", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [task, request]);
        var validate = typeof(AccessImpactService).GetMethod("ValidateReloadedAccessRemediationBeforePlatformAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var validation = (Task)validate.Invoke(worker, [task, identity, request, false, CancellationToken.None])!;
        var blocked = await Assert.ThrowsAsync<SataxisExecutionException>(() => validation);
        Assert.Contains("contenedor está bloqueado", blocked.Message, StringComparison.Ordinal);
        Assert.Equal(plannedIds, await db.AccessRemediationTasks.OrderBy(value => value.Id).Select(value => value.Id).ToArrayAsync());
        var manual = await db.AccessRemediationTasks.SingleAsync(value => value.TechnicalPermissionId == local.Id);
        manual.IsAutomatic = false;
        manual.Status = AccessRemediationStatuses.PendingExecution;
        manual.ApprovalCount = manual.RequiredApprovalCount;
        await db.SaveChangesAsync();
        var operatorUser = await db.SysUsers.SingleAsync(user => user.PublicId == levels[0].UserId);
        var remediation = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), worker, new GovernanceActor(operatorUser));
        var manualRequest = new AccessRemediationManualCompletionRequest("Ejecución manual informada", "Prueba aislada del recorrido manual", "evidencia-ficticia");
        var manualError = await Assert.ThrowsAsync<InvalidOperationException>(() => remediation.CompleteManualByInternalIdAsync(manual.Id, manualRequest));
        Assert.Contains("todavía no está verificada", manualError.Message, StringComparison.Ordinal);
        Assert.Equal(AccessRemediationStatuses.PendingExecution, (await db.AccessRemediationTasks.SingleAsync(value => value.Id == manual.Id)).Status);
        (await db.AccountTechnicalConnections.SingleAsync(value => value.Id == identities[1].Id)).ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
        await db.SaveChangesAsync();
        var completion = await remediation.CompleteManualByInternalIdAsync(manual.Id, manualRequest);
        Assert.Equal(AccessRemediationStatuses.VerificationPending, completion!.Status);
        Assert.Null(completion.VerifiedAt);
    }
}
