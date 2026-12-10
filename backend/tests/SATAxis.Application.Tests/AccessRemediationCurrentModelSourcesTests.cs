using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCurrentModelSourcesTests
{
    [Theory]
    [InlineData("SapRoles", false)]
    [InlineData("WindowsAd", false)]
    [InlineData("SqlEntitlementTable", true)]
    public async Task MissingAccessUsesCurrentFormalAuthorityWithoutPersistedAssignment(string connectorType, bool container)
    {
        await using var db = Database();
        var deviation = await SeedAsync(db, connectorType, container);
        var task = await PreviewAsync(db, deviation);
        var source = Assert.Single(Sources(task));
        Assert.Equal(TechnicalAccessAssignmentSourceTypes.PersonOrganizationalAssignment, source.SourceType);
        Assert.Equal((await db.PersonOrganizationalAssignments.SingleAsync()).Id.ToString(), source.SourceReference);
        Assert.Equal(container ? $"role:{(await db.TechnicalRoles.SingleAsync()).Id}" : $"permission:{deviation.TechnicalPermissionId}",
            source.SourceRouteKey);
        Assert.Equal(container, source.RequestedTechnicalRoleId.HasValue);
        if (container) Assert.False(string.IsNullOrEmpty(source.ResolutionFingerprint));
        Assert.Null(await ValidateOriginAsync(db, task));
        Assert.Empty(await db.AccountTechnicalPermissionAssignments.ToArrayAsync());
        Assert.Empty(await db.AccountTechnicalPermissionAssignmentSources.ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [Theory]
    [InlineData("ExpiredPosition")]
    [InlineData("RemovedRequirement")]
    [InlineData("InactivePerson")]
    [InlineData("InactiveLaborRole")]
    [InlineData("InactiveRecipient")]
    [InlineData("DeletedApplicationBinding")]
    [InlineData("OtherAccountOwner")]
    public async Task HistoricalCertificationAndPersistedModelSourceCannotAuthorizeAnObsoleteGrant(string change)
    {
        await using var db = Database();
        var deviation = await SeedAsync(db, "SapRoles", false);
        var approved = await PreviewAsync(db, deviation);
        // Incluso una proyección anterior pendiente de recalcular no reemplaza al modelo.
        await new TechnicalAccessAssignmentStateService(db).SynchronizePermissionJustificationsAsync(
            approved.AccountId!.Value, null, approved.TechnicalPermissionId!.Value, Sources(approved), "Modelo anterior");
        switch (change)
        {
            case "ExpiredPosition": (await db.PersonOrganizationalAssignments.SingleAsync()).ValidTo = DateTimeOffset.UtcNow.AddMinutes(-1); break;
            case "RemovedRequirement": (await db.LaborRoleTechnicalPermissionRequirements.SingleAsync()).IsDeleted = true; break;
            case "InactivePerson": (await db.Persons.SingleAsync()).EmploymentStatus = "Inactive"; break;
            case "InactiveLaborRole": (await db.LaborRoles.SingleAsync()).Status = "Inactive"; break;
            case "InactiveRecipient": (await db.ApplicationConnectorAccountRecipients.SingleAsync()).Status = "Inactive"; break;
            case "DeletedApplicationBinding": (await db.BusinessApplicationConnectors.SingleAsync()).IsDeleted = true; break;
            case "OtherAccountOwner": (await db.Accounts.SingleAsync()).PersonId = null; break;
        }
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => PreviewAsync(db, deviation));
        Assert.NotEmpty(error.Message);
        Assert.NotNull(await ValidateOriginAsync(db, approved));
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [Fact]
    public async Task ApprovalForAnOldOriginCannotUseAReplacementOriginAtExecution()
    {
        await using var db = Database();
        var deviation = await SeedAsync(db, "SapRoles", false);
        var approved = await PreviewAsync(db, deviation);
        var original = await db.PersonOrganizationalAssignments.SingleAsync();
        original.ValidTo = DateTimeOffset.UtcNow.AddMinutes(-1);
        db.Add(new PersonOrganizationalAssignment { PersonId = original.PersonId,
            OrganizationUnitPositionId = original.OrganizationUnitPositionId, ValidFrom = DateTimeOffset.UtcNow.AddMinutes(-1) });
        await db.SaveChangesAsync();
        var replacement = await PreviewAsync(db, deviation);
        Assert.NotEqual(Assert.Single(Sources(approved)).SourceReference, Assert.Single(Sources(replacement)).SourceReference);
        Assert.NotNull(await ValidateOriginAsync(db, approved));
        Assert.Null(await ValidateOriginAsync(db, replacement));
    }

    private static Task<AccessRemediationTask> PreviewAsync(SataxisDbContext db, AccessDeviation deviation)
        => new AccessRemediationTaskService(db, new Audit(), null!, null!)
            .PreviewCreationAsync(new(deviation.PublicId, null, null, "Grant", "Asignar", IsAutomatic: true,
                Justification: "Restituir acceso vigente"));

    [Fact]
    public async Task PhysicalCompositeAuthorizesOnlyTheParentUntilTheChildHasItsOwnRequirement()
    {
        await using var db = Database();
        var permissionDeviation = await SeedAsync(db, "SapRoles", false);
        var permission = await db.TechnicalPermissions.SingleAsync();
        (await db.LaborRoleTechnicalPermissionRequirements.SingleAsync()).IsDeleted = true;
        var parent = new TechnicalRole { Code = "PADRE", Name = "Compuesto", BusinessApplicationId = permission.BusinessApplicationId,
            ConnectorId = permission.ConnectorId, TechnicalAccessResourceId = permission.TechnicalAccessResourceId,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
        var child = new TechnicalRole { Code = "HIJO", Name = "Hijo", BusinessApplicationId = permission.BusinessApplicationId,
            ConnectorId = permission.ConnectorId, TechnicalAccessResourceId = permission.TechnicalAccessResourceId,
            MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
        db.AddRange(parent, child); await db.SaveChangesAsync();
        var laborId = (await db.LaborRoles.SingleAsync()).Id;
        db.AddRange(new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborId, TechnicalRoleId = parent.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = parent.Id, ContributingTechnicalRoleId = child.Id });
        var parentDeviation = new AccessDeviation { PersonId = permissionDeviation.PersonId, AccountId = permissionDeviation.AccountId,
            BusinessApplicationId = permission.BusinessApplicationId, ConnectorId = permission.ConnectorId,
            TechnicalPlatformId = permissionDeviation.TechnicalPlatformId, TechnicalRoleId = parent.Id, DeviationType = "MissingExpectedRole" };
        var childDeviation = new AccessDeviation { PersonId = permissionDeviation.PersonId, AccountId = permissionDeviation.AccountId,
            BusinessApplicationId = permission.BusinessApplicationId, ConnectorId = permission.ConnectorId,
            TechnicalPlatformId = permissionDeviation.TechnicalPlatformId, TechnicalRoleId = child.Id, DeviationType = "MissingExpectedRole" };
        db.AddRange(parentDeviation, childDeviation); await db.SaveChangesAsync();
        var parentTask = await PreviewAsync(db, parentDeviation);
        Assert.Equal(parent.Id, Assert.Single(Sources(parentTask)).RequestedTechnicalRoleId);
        Assert.Null(await ValidateOriginAsync(db, parentTask));
        await Assert.ThrowsAsync<InvalidOperationException>(() => PreviewAsync(db, childDeviation));
        db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = laborId, TechnicalRoleId = child.Id });
        await db.SaveChangesAsync();
        var childTask = await PreviewAsync(db, childDeviation);
        Assert.Equal(child.Id, Assert.Single(Sources(childTask)).RequestedTechnicalRoleId);
        Assert.Null(await ValidateOriginAsync(db, childTask));
    }

    [Fact]
    public async Task ExistingDirectManualAuthorizationKeepsItsIdentityAndDoesNotNeedAFormalRequirement()
    {
        await using var db = Database();
        var deviation = await SeedAsync(db, "SqlEntitlementTable", false);
        (await db.LaborRoleTechnicalPermissionRequirements.SingleAsync()).IsDeleted = true;
        await new TechnicalAccessAssignmentStateService(db).SynchronizePermissionJustificationsAsync(
            deviation.AccountId!.Value, null, deviation.TechnicalPermissionId!.Value,
            [TechnicalAccessAssignmentSourceContext.Justification(TechnicalAccessAssignmentSourceTypes.Manual,
                "autorizacion-original", "Autorización directa", sourceRouteKey: "manual:original")], "Prueba");
        await db.SaveChangesAsync();
        var task = await PreviewAsync(db, deviation);
        var source = Assert.Single(Sources(task));
        Assert.Equal(TechnicalAccessAssignmentSourceTypes.Manual, source.SourceType);
        Assert.Equal("autorizacion-original", source.SourceReference);
        Assert.Equal("manual:original", source.SourceRouteKey);
        Assert.Null(await ValidateOriginAsync(db, task));
    }

    private static TechnicalAccessAssignmentSourceContext[] Sources(AccessRemediationTask task)
        => JsonSerializer.Deserialize<TechnicalAccessAssignmentSourceContext[]>(task.AssignmentSourcesSnapshotJson)!;

    private static Task<string?> ValidateOriginAsync(SataxisDbContext db, AccessRemediationTask task)
    {
        var impact = new AccessImpactService(db, new Audit(), new EffectiveAccessCalculationService(db), null!);
        return (Task<string?>)typeof(AccessImpactService)
            .GetMethod("ValidateRemediationOriginAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(impact, [task, TechnicalPermissionOperationTypes.Grant, Sources(task), CancellationToken.None])!;
    }

    private static SataxisDbContext Database() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase($"remediation-current-model-{Guid.NewGuid():N}").Options);

    private static async Task<AccessDeviation> SeedAsync(SataxisDbContext db, string connectorType, bool container)
    {
        var person = new Person { EmployeeNumber = "QA", FirstName = "Persona", LastName = "Prueba", EmploymentStatus = "Active" };
        var platform = new TechnicalPlatform { Code = "QA", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "QA", Name = "Aplicación" };
        var labor = new LaborRole { Code = "QA", Name = "Rol laboral" };
        var position = new Position { Code = "QA", Name = "Puesto" };
        var unitType = new OrganizationUnitType { Code = "QA", Name = "Tipo" };
        db.AddRange(person, platform, application, labor, position, unitType);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "QA", Name = "Unidad", OrganizationUnitTypeId = unitType.Id };
        var connection = new TechnicalConnection { Code = "QA", Name = "Conexión", Type = connectorType, TechnicalPlatformId = platform.Id };
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "QA" };
        db.AddRange(unit, connection, account);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "QA", Name = "Conector", TechnicalConnectionId = connection.Id };
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        var resource = new TechnicalAccessResource { Code = "QA", TechnicalConnectionId = connection.Id };
        db.AddRange(connector, pair, resource);
        await db.SaveChangesAsync();
        var permission = new TechnicalPermission { Code = "QA", Name = "Permiso", BusinessApplicationId = application.Id,
            ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
        var binding = new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id };
        var identity = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.Id,
            TechnicalConnectionId = connection.Id, ResolutionStatus = "Resolved", ExternalAccountId = "QA" };
        db.AddRange(permission, binding, identity,
            new PositionLaborRole { PositionId = position.Id, LaborRoleId = labor.Id },
            new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = pair.Id,
                ValidFrom = DateTimeOffset.UtcNow.AddDays(-1) });
        await db.SaveChangesAsync();
        if (container)
        {
            var role = new TechnicalRole { Code = "QA", Name = "Contenedor" };
            db.Add(role); await db.SaveChangesAsync();
            db.AddRange(new TechnicalRolePermission { TechnicalRoleId = role.Id, TechnicalPermissionId = permission.Id },
                new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = role.Id });
        }
        else db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id, TechnicalPermissionId = permission.Id });
        var campaign = new CertificationCampaign { Code = "QA", Name = "Campaña de prueba", OwnerPersonId = person.Id };
        db.Add(campaign);
        await db.SaveChangesAsync();
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "QA-1" };
        db.Add(run);
        await db.SaveChangesAsync();
        var item = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            PersonId = person.Id, AccountId = account.Id, TechnicalPlatformId = platform.Id,
            BusinessApplicationId = application.Id, TechnicalPermissionId = permission.Id, IsExpectedAccess = true,
            ExpectedAccessSourcesJson = "[{\"SourceType\":\"FormalPositionRole\",\"SourceId\":1}]" };
        db.AddRange(item, new ApplicationConnectorAccountRecipient { PersonId = person.Id,
            BusinessApplicationConnectorId = binding.Id, AccountTechnicalConnectionId = identity.Id });
        await db.SaveChangesAsync();
        var deviation = new AccessDeviation { DeviationNumber = "QA", CertificationCampaignId = campaign.Id, CertificationItemId = item.Id,
            PersonId = person.Id, AccountId = account.Id, ConnectorId = connector.Id, TechnicalPlatformId = platform.Id,
            BusinessApplicationId = application.Id, TechnicalPermissionId = permission.Id,
            DeviationType = "MissingExpectedPermission", Status = "Open" };
        db.Add(deviation); await db.SaveChangesAsync();
        return deviation;
    }

    private sealed class Audit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => Task.CompletedTask;
    }
}
