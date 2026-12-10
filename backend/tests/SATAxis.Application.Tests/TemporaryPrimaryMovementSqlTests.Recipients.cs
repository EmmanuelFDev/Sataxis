using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FormalMovementPlansNewRecipientAndReturnWithinFrozenScope()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, automaticExistingLink: true);
        await using var db = fixture.CreateContext();
        var service = RecipientService(db);
        var result = await service.ReconcilePolicyAccountsByInternalIdAsync(scenario.Person.Id,
            "Planificar el movimiento", internalOriginExecutionQueueItemId: scenario.OriginId, reconciliationScope: scenario.Scope);
        Assert.Equal(2, result.GeneratedTasks);
        Assert.Empty(result.Issues);
        db.ChangeTracker.Clear();
        var selected = Assert.Single(await db.ApplicationConnectorAccountRecipients
            .Where(x => x.BusinessApplicationConnectorId == scenario.TargetRelation.Id).ToArrayAsync());
        Assert.Equal(scenario.Identity.Id, selected.AccountTechnicalConnectionId);
        Assert.Equal(ApplicationConnectorAccountRecipientSelectionSources.AutomaticUniqueCandidate, selected.SelectionSource);
        var tasks = await db.AccessRemediationTasks.ToArrayAsync();
        Assert.Equal(2, tasks.Length);
        Assert.Contains(tasks, x => x.TechnicalPermissionId == scenario.TargetPermission.Id
            && x.RemediationType == "GovernedPermissionGrant");
        Assert.Contains(tasks, x => x.TechnicalPermissionId == scenario.SourcePermission.Id
            && x.RemediationType == "GovernedPermissionRevoke");
        Assert.All(tasks, x => Assert.Equal(scenario.Account.Id, x.AccountId));
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == scenario.UnrelatedRelation.Id));
        Assert.DoesNotContain(tasks, x => x.TechnicalPermissionId == scenario.UnrelatedPermission.Id);
        var taskIds = tasks.Select(x => x.Id).Order().ToArray();
        await service.ReconcilePolicyAccountsByInternalIdAsync(scenario.Person.Id,
            "Repetir la misma planificación", internalOriginExecutionQueueItemId: scenario.OriginId, reconciliationScope: scenario.Scope);
        db.ChangeTracker.Clear();
        Assert.Equal(taskIds, await db.AccessRemediationTasks.OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
        Assert.Equal(1, await db.ApplicationConnectorAccountRecipients.CountAsync(x => x.BusinessApplicationConnectorId == scenario.TargetRelation.Id));

        // Evidencia de entrada para probar la planificación inversa; no se contacta AD.
        var sourceObservation = await db.AccountTechnicalPermissionAssignments
            .SingleAsync(x => x.TechnicalPermissionId == scenario.SourcePermission.Id);
        sourceObservation.ObservedState = "Absent";
        sourceObservation.LastVerifiedAt = DateTimeOffset.UtcNow;
        var targetObservation = await db.AccountTechnicalPermissionAssignments
            .SingleOrDefaultAsync(x => x.TechnicalPermissionId == scenario.TargetPermission.Id);
        if (targetObservation is null)
        {
            targetObservation = new AccountTechnicalPermissionAssignment { AccountId = scenario.Account.Id,
                ApplicationConnectorAccountRecipientId = selected.Id, TechnicalPermissionId = scenario.TargetPermission.Id };
            db.Add(targetObservation);
        }
        targetObservation.DesiredState = "Present";
        targetObservation.ObservedState = "Present";
        targetObservation.LastObservedAt = DateTimeOffset.UtcNow;
        targetObservation.LastVerifiedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var (returnScope, returnOriginId) = await CaptureRecipientReturnAsync(db, scenario);
        Assert.True(returnScope.ReconcileAccountSelection);
        result = await service.ReconcilePolicyAccountsByInternalIdAsync(scenario.Person.Id,
            "Planificar la vuelta", internalOriginExecutionQueueItemId: returnOriginId, reconciliationScope: returnScope);
        Assert.Empty(result.Issues);
        db.ChangeTracker.Clear();
        var active = await db.AccessRemediationTasks.Where(x => x.Status != AccessRemediationStatuses.Cancelled).ToArrayAsync();
        Assert.Contains(active, x => x.TechnicalPermissionId == scenario.SourcePermission.Id
            && x.RemediationType == "GovernedPermissionGrant");
        Assert.Contains(active, x => x.TechnicalPermissionId == scenario.TargetPermission.Id
            && x.RemediationType == "GovernedPermissionRevoke");
        Assert.DoesNotContain(active, x => x.TechnicalPermissionId == scenario.UnrelatedPermission.Id);
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == scenario.UnrelatedRelation.Id));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FormalMovementIgnoresAccountsAddedAfterScopeCapture()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, automaticExistingLink: true);
        await using var db = fixture.CreateContext();
        var extra = await AddRecipientCandidateAsync(db, scenario.Person.Id, scenario.Account.TechnicalPlatformId,
            scenario.Identity.ConnectorId, scenario.Identity.TechnicalConnectionId, "cuenta_posterior_ficticia");
        Assert.DoesNotContain(extra.AccountId, scenario.Scope.AccountIds!);
        var result = await RecipientService(db).ReconcilePolicyAccountsByInternalIdAsync(scenario.Person.Id,
            "Respetar las Cuentas congeladas", reconciliationScope: scenario.Scope);
        Assert.Empty(result.Issues);
        db.ChangeTracker.Clear();
        var selected = Assert.Single(await db.ApplicationConnectorAccountRecipients
            .Where(x => x.BusinessApplicationConnectorId == scenario.TargetRelation.Id).ToArrayAsync());
        Assert.Equal(scenario.Identity.Id, selected.AccountTechnicalConnectionId);
        Assert.DoesNotContain(await db.AccessRemediationTasks.ToArrayAsync(), x => x.AccountId == extra.AccountId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FormalMovementCannotSelectOnlyCandidateOutsideFrozenAccounts()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, automaticExistingLink: true);
        await using var db = fixture.CreateContext();
        await AddRecipientCandidateAsync(db, scenario.Person.Id, scenario.Account.TechnicalPlatformId,
            scenario.Identity.ConnectorId, scenario.Identity.TechnicalConnectionId, "cuenta_externa_al_alcance_ficticia");
        (await db.Accounts.SingleAsync(x => x.Id == scenario.Account.Id)).Status = "Inactive";
        await db.SaveChangesAsync();
        var result = await RecipientService(db).ReconcilePolicyAccountsByInternalIdAsync(scenario.Person.Id,
            "No sustituir la Cuenta autorizada", reconciliationScope: scenario.Scope);
        Assert.Equal("NeedsAttention", result.Outcome);
        db.ChangeTracker.Clear();
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == scenario.TargetRelation.Id));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FormalMovementBlocksAmbiguousRecipientWithoutCreatingAccessTasks()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, ambiguous: true, automaticExistingLink: true);
        await using var db = fixture.CreateContext();
        var origin = await db.ExecutionQueueItems.SingleAsync(item => item.Id == scenario.OriginId);
        var connector = await db.Connectors.SingleAsync(row => row.Id == scenario.Identity.ConnectorId);
        var application = await db.BusinessApplications.SingleAsync(row => row.Id == scenario.TargetRelation.BusinessApplicationId);
        var result = await RecipientService(db).ReconcilePolicyAccountsByInternalIdAsync(scenario.Person.Id,
            "Mantener el bloqueo por ambigüedad", internalOriginExecutionQueueItemId: origin.Id, reconciliationScope: scenario.Scope);
        Assert.Equal("NeedsAttention", result.Outcome);
        Assert.Equal(0, result.GeneratedTasks);
        var requirement = Assert.IsType<LogicalAccountRequirementEvidence>(Assert.Single(result.Deviations).LogicalAccountRequirement);
        Assert.Equal(LogicalAccountRequirementStatus.AmbiguousAccount, requirement.Status);
        Assert.Equal(origin.PublicId, requirement.OriginTaskId);
        Assert.Equal(application.PublicId, requirement.ApplicationId);
        Assert.Equal(connector.PublicId, requirement.ConnectorId);
        Assert.Empty(requirement.GrantRoleIds);
        Assert.Equal(new[] { scenario.TargetPermission.PublicId }, requirement.GrantPermissionIds);
        db.ChangeTracker.Clear();
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == scenario.TargetRelation.Id));
        Assert.Equal(scenario.Identity.Id, (await db.ApplicationConnectorAccountRecipients.SingleAsync()).AccountTechnicalConnectionId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FormalMovementDoesNotLinkAUniqueCandidateWithConflictingIdentity()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, automaticExistingLink: true);
        await using var db = fixture.CreateContext();
        var identity = await db.AccountTechnicalConnections.SingleAsync(row => row.Id == scenario.Identity.Id);
        identity.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Conflict;
        await db.SaveChangesAsync();

        var result = await RecipientService(db).ReconcilePolicyAccountsByInternalIdAsync(scenario.Person.Id,
            "Resolver la identidad antes de vincular", internalOriginExecutionQueueItemId: scenario.OriginId, reconciliationScope: scenario.Scope);
        Assert.Equal(LogicalAccountRequirementStatus.UnavailableRecipient,
            Assert.Single(result.Deviations).LogicalAccountRequirement?.Status);
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.ApplicationConnectorAccountRecipients.AnyAsync(row => row.BusinessApplicationConnectorId == scenario.TargetRelation.Id));
        Assert.False(await verify.AccessRemediationTasks.AnyAsync(row => row.TechnicalPermissionId == scenario.TargetPermission.Id));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FormalMovementDoesNotReplaceExplicitlyRetiredRecipient()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, automaticExistingLink: true);
        await using var db = fixture.CreateContext();
        var retired = new ApplicationConnectorAccountRecipient
        {
            PersonId = scenario.Person.Id, BusinessApplicationConnectorId = scenario.TargetRelation.Id,
            AccountTechnicalConnectionId = scenario.Identity.Id, IsDeleted = true,
            DeletedAt = DateTimeOffset.UtcNow, RetirementSnapshotJson = "{\"retired\":true}"
        };
        db.Add(retired);
        await db.SaveChangesAsync();
        var result = await RecipientService(db).ReconcilePolicyAccountsByInternalIdAsync(scenario.Person.Id,
            "Conservar el retiro explícito", reconciliationScope: scenario.Scope);
        Assert.Equal("NeedsAttention", result.Outcome);
        Assert.Contains(result.Issues, x => x.Contains("fue retirado", StringComparison.Ordinal));
        db.ChangeTracker.Clear();
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        var preserved = Assert.Single(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            .Where(x => x.BusinessApplicationConnectorId == scenario.TargetRelation.Id).ToArrayAsync());
        Assert.Equal(retired.Id, preserved.Id);
        Assert.True(preserved.IsDeleted);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FormalReturnDoesNotSelectReceiverForUnknownRemoval()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, automaticExistingLink: true);
        await using var db = fixture.CreateContext();
        var (returnScope, returnOriginId) = await CaptureRecipientReturnAsync(db, scenario);
        Assert.True(returnScope.ReconcileAccountSelection);
        Assert.Contains(scenario.TargetPermission.Id, returnScope.RemovedTechnicalPermissionIds!);
        var result = await RecipientService(db).ReconcilePolicyAccountsByInternalIdAsync(scenario.Person.Id,
            "No convertir un retiro desconocido en selección", internalOriginExecutionQueueItemId: returnOriginId, reconciliationScope: returnScope);
        Assert.Equal("NeedsAttention", result.Outcome);
        Assert.Equal(0, result.GeneratedTasks);
        db.ChangeTracker.Clear();
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == scenario.TargetRelation.Id));
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == scenario.UnrelatedRelation.Id));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AccountBoundScopeWithoutSelectionIntentCannotCreateRecipient()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, automaticExistingLink: true);
        await using var db = fixture.CreateContext();
        var result = await RecipientService(db).ReconcilePolicyAccountsByInternalIdAsync(scenario.Person.Id,
            "Conservar una causa que no autoriza selección",
            reconciliationScope: scenario.Scope with { ReconcileAccountSelection = false });
        Assert.Equal("NeedsAttention", result.Outcome);
        db.ChangeTracker.Clear();
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == scenario.TargetRelation.Id));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentFormalReconciliationsDoNotDuplicateRecipientsOrTasks()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var scenario = await SeedRecipientMovementAsync(fixture, automaticExistingLink: true);
        async Task Reconcile()
        {
            await using var context = fixture.CreateContext();
            var result = await RecipientService(context).ReconcilePolicyAccountsByInternalIdAsync(scenario.Person.Id,
                "Reconciliación concurrente del mismo cambio", reconciliationScope: scenario.Scope);
            Assert.Empty(result.Issues);
        }
        await Task.WhenAll(Reconcile(), Reconcile());
        await using var db = fixture.CreateContext();
        Assert.Equal(1, await db.ApplicationConnectorAccountRecipients.CountAsync(x => x.BusinessApplicationConnectorId == scenario.TargetRelation.Id));
        Assert.Equal(2, await db.AccessRemediationTasks.CountAsync());
        Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.BusinessApplicationConnectorId == scenario.UnrelatedRelation.Id));
    }

    private static ApplicationConnectorAccountRecipientAccessService RecipientService(SataxisDbContext db)
        => new(db, new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db));

    private static async Task<RecipientMovementScenario> SeedRecipientMovementAsync(
        PartialUpdateSqlFixture fixture, bool ambiguous = false, bool applyMovement = true, bool directTarget = false, bool automaticExistingLink = false)
    {
        var organization = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        if (automaticExistingLink)
            db.SystemParameters.Add(new SystemParameter { Key = LogicalAccountRecipientPolicy.ExistingLinkKey,
                Value = LogicalAccountRecipientPolicy.AutomaticLink });
        var person = await db.Persons.SingleAsync();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var sourcePair = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == source.OrganizationUnitPositionId);
        var targetPair = await db.OrganizationUnitPositions.SingleAsync(x => x.PublicId == organization.Target);
        var platform = new TechnicalPlatform { Code = "REC-PLATFORM", Name = "Plataforma de prueba" };
        var applications = new[] { "ORIGEN", "DESTINO", "AJENA" }
            .Select(code => new BusinessApplication { Code = "REC-" + code, Name = "Aplicación " + code }).ToArray();
        var laborRoles = new[] { "ORIGEN", "DESTINO", "AJENO" }
            .Select(code => new LaborRole { Code = "REC-" + code, Name = "Rol Laboral " + code }).ToArray();
        db.Add(platform); db.AddRange(applications); db.AddRange(laborRoles);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "REC-CONNECTION", Name = "Conexión ficticia",
            TechnicalPlatformId = platform.Id, Type = TechnicalConnectionTypes.ActiveDirectoryLdap };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "REC-CONNECTOR", Name = "Conector ficticio", TechnicalConnectionId = connection.Id,
            SupportsRemediation = true, ReadOnlyMode = false };
        db.Add(connector);
        await db.SaveChangesAsync();
        var relations = applications.Select(app => new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id }).ToArray();
        var resources = applications.Select(app => new TechnicalAccessResource { Code = app.Code,
            ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup, ExternalReference = "GRUPO_FICTICIO_" + app.Code,
            ExternalReferenceType = "SamAccountName", TechnicalConnectionId = connection.Id, BusinessApplicationId = app.Id }).ToArray();
        db.AddRange(relations); db.AddRange(resources);
        await db.SaveChangesAsync();
        var permissions = applications.Select((app, index) => new TechnicalPermission { Code = app.Code, Name = "Permiso " + app.Name,
            BusinessApplicationId = app.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resources[index].Id,
            Action = "AdGroupMembership" }).ToArray();
        var container = new TechnicalRole { Code = "REC-CONTAINER", Name = "Contenedor del destino" };
        db.AddRange(permissions); db.Add(container);
        await db.SaveChangesAsync();
        foreach (var permission in permissions)
            foreach (var operation in new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" })
                db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = operation, ExecutionMode = "InheritConnector" });
        db.AddRange(new PositionLaborRole { PositionId = sourcePair.PositionId, LaborRoleId = laborRoles[0].Id },
            new PositionLaborRole { PositionId = targetPair.PositionId, LaborRoleId = laborRoles[1].Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRoles[0].Id, TechnicalPermissionId = permissions[0].Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRoles[2].Id, TechnicalPermissionId = permissions[2].Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = laborRoles[2].Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        if (directTarget)
            db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRoles[1].Id, TechnicalPermissionId = permissions[1].Id });
        else
            db.AddRange(new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborRoles[1].Id, TechnicalRoleId = container.Id },
                new TechnicalRolePermission { TechnicalRoleId = container.Id, TechnicalPermissionId = permissions[1].Id });
        var identity = await AddRecipientCandidateAsync(db, person.Id, platform.Id, connector.Id, connection.Id, "cuenta_receptora_ficticia");
        if (ambiguous)
            await AddRecipientCandidateAsync(db, person.Id, platform.Id, connector.Id, connection.Id, "segunda_cuenta_ficticia");
        var account = await db.Accounts.SingleAsync(x => x.Id == identity.AccountId);
        var selected = new ApplicationConnectorAccountRecipient { PersonId = person.Id, BusinessApplicationConnectorId = relations[0].Id,
            AccountTechnicalConnectionId = identity.Id };
        db.Add(selected);
        await db.SaveChangesAsync();
        db.Add(new AccountTechnicalPermissionAssignment { AccountId = account.Id, ApplicationConnectorAccountRecipientId = selected.Id,
            TechnicalPermissionId = permissions[0].Id, DesiredState = "Present", ObservedState = "Present",
            LastObservedAt = DateTimeOffset.UtcNow, LastVerifiedAt = DateTimeOffset.UtcNow });
        var origin = new ExecutionQueueItem { EntityType = nameof(PersonOrganizationalAssignment), EntityId = source.Id,
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, OperationType = ExecutionOperationTypes.Move, Status = ExecutionQueueStatuses.Completed };
        db.Add(origin);
        await db.SaveChangesAsync();
        var effectiveAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        var definition = JsonSerializer.Serialize(new { TargetOrganizationUnitPositionId = targetPair.Id, EffectiveAt = effectiveAt, ReturnAt = (DateTimeOffset?)null, Reason = "Movimiento de prueba SQL" });
        await new OrganizationalMovementReconciliationCheckpoint(db).CaptureAsync(origin,
            new(nameof(PersonOrganizationalAssignment), source.Id, ExecutionQueueTypes.FormalOrganizationLifecycle,
                ExecutionOperationTypes.Move, "Trasladar Unidad/Posición", "Prueba SQL", "{}", "{}", [person.Id],
                OperationVariant: OrganizationalPlanOperations.Move, ModelDefinitionJson: definition), CancellationToken.None);
        var scope = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson)!.PersonScopes[person.Id];
        Assert.True(scope.ReconcileAccountSelection);
        Assert.Contains(identity.AccountId, scope.AccountIds!);
        Assert.Equal(new[] { permissions[1].Id }, scope.GrantTechnicalPermissionIds);
        Assert.Equal(new[] { permissions[0].Id }, scope.RemovedTechnicalPermissionIds);
        Assert.DoesNotContain(permissions[2].Id, scope.TechnicalPermissionIds);
        // Estado aplicado del modelo como entrada de la reconciliación; el fixture no ejecuta plataformas.
        var target = new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = targetPair.Id,
            IsPrimary = true, ValidFrom = effectiveAt, AssignmentSource = "Manual" };
        if (applyMovement)
        {
            source.ValidTo = effectiveAt;
            db.Add(target);
            await db.SaveChangesAsync();
        }
        return new(person, account, identity, source, target, permissions[0], permissions[1], permissions[2],
            relations[0], relations[1], relations[2], scope, origin.Id);
    }

    private static async Task<AccountTechnicalConnection> AddRecipientCandidateAsync(SataxisDbContext db, long personId,
        long platformId, long connectorId, long connectionId, string username)
    {
        var account = new Account { PersonId = personId, TechnicalPlatformId = platformId, Username = username };
        db.Add(account);
        await db.SaveChangesAsync();
        var identity = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connectorId, TechnicalConnectionId = connectionId,
            ExternalAccountId = Guid.NewGuid().ToString(), ExternalAccountIdType = "ObjectGuid",
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
        db.Add(identity);
        await db.SaveChangesAsync();
        return identity;
    }

    private static async Task<(PolicyAccessReconciliationScope Scope, long OriginId)> CaptureRecipientReturnAsync(SataxisDbContext db, RecipientMovementScenario scenario)
    {
        var target = await db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == scenario.Target.Id);
        var effectiveAt = DateTimeOffset.UtcNow.AddTicks(-1);
        target.ValidTo = effectiveAt;
        var restored = new PersonOrganizationalAssignment { PersonId = scenario.Person.Id,
            OrganizationUnitPositionId = scenario.Source.OrganizationUnitPositionId, IsPrimary = true,
            ValidFrom = effectiveAt, AssignmentSource = "Manual" };
        db.Add(restored);
        await db.SaveChangesAsync();
        var origin = new ExecutionQueueItem { EntityType = nameof(PersonOrganizationalAssignment), EntityId = restored.Id,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.Move, Status = ExecutionQueueStatuses.Completed };
        db.Add(origin);
        await db.SaveChangesAsync();
        await new OrganizationalAssignmentReconciliationCheckpointService(db).CaptureAsync(origin, scenario.Person.Id,
            restored.Id, target.Id, CancellationToken.None);
        return (PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson)!.PersonScopes[scenario.Person.Id], origin.Id);
    }

    private sealed record RecipientMovementScenario(Person Person, Account Account, AccountTechnicalConnection Identity,
        PersonOrganizationalAssignment Source, PersonOrganizationalAssignment Target,
        TechnicalPermission SourcePermission, TechnicalPermission TargetPermission, TechnicalPermission UnrelatedPermission,
        BusinessApplicationConnector SourceRelation, BusinessApplicationConnector TargetRelation,
        BusinessApplicationConnector UnrelatedRelation, PolicyAccessReconciliationScope Scope, long OriginId);
}
