using System.Reflection;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LogicalContainerProposalAndPreviewUseEveryDestinationWithoutAnOwningApplication()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var localPermission = await db.TechnicalPermissions.SingleAsync();
        var localConnector = await db.Connectors.SingleAsync();
        var remoteApplication = new BusinessApplication { Code = "REMOTE", Name = "Aplicación remota" };
        var remotePlatform = new TechnicalPlatform { Code = "REMOTE", Name = "Plataforma remota" };
        db.AddRange(remoteApplication, remotePlatform);
        await db.SaveChangesAsync();
        var remoteConnection = new TechnicalConnection
        {
            Code = "REMOTE", Name = "Conexión remota", TechnicalPlatformId = remotePlatform.Id,
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap
        };
        db.Add(remoteConnection);
        await db.SaveChangesAsync();
        var remoteConnector = new Connector { Code = "REMOTE", Name = "Conector remoto", TechnicalConnectionId = remoteConnection.Id };
        var remoteResource = new TechnicalAccessResource
        {
            Code = "REMOTE", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "GRUPO_REMOTO_FICTICIO", ExternalReferenceType = "SamAccountName",
            TechnicalConnectionId = remoteConnection.Id, BusinessApplicationId = remoteApplication.Id
        };
        db.AddRange(remoteConnector, remoteResource);
        await db.SaveChangesAsync();
        var remotePermission = new TechnicalPermission
        {
            Code = "REMOTE", Name = "Permiso remoto", BusinessApplicationId = remoteApplication.Id,
            ConnectorId = remoteConnector.Id, TechnicalAccessResourceId = remoteResource.Id, Action = "AdGroupMembership"
        };
        db.AddRange(remotePermission,
            new BusinessApplicationConnector { BusinessApplicationId = remoteApplication.Id, ConnectorId = remoteConnector.Id },
            new ConnectorOperationConfiguration { ConnectorId = localConnector.Id, OperationType = "Grant", ExecutionMode = "Automatic" },
            new ConnectorOperationConfiguration { ConnectorId = remoteConnector.Id, OperationType = "Grant", ExecutionMode = "Unavailable" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var person = new Person { EmployeeNumber = "PREVIEW", FirstName = "Persona", LastName = "Preview" };
        var labor = new LaborRole { Code = "PREVIEW", Name = "Rol laboral del preview" };
        db.AddRange(person, labor);
        await db.SaveChangesAsync();
        var account = new Account { PersonId = person.Id, Username = "receptora", TechnicalPlatformId = localConnector.TechnicalConnection.TechnicalPlatformId };
        db.AddRange(account, new Account { PersonId = person.Id, Username = "otra_cuenta", TechnicalPlatformId = account.TechnicalPlatformId },
            new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = await db.TechnicalRoles.Select(role => role.Id).SingleAsync() },
            new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = labor.Id });
        await db.SaveChangesAsync();
        var accountIdentity = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = localConnector.Id, TechnicalConnectionId = localConnector.TechnicalConnectionId };
        db.Add(accountIdentity);
        await db.SaveChangesAsync();
        db.Add(new ApplicationConnectorAccountRecipient { PersonId = person.Id, AccountTechnicalConnectionId = accountIdentity.Id,
            BusinessApplicationConnectorId = await db.BusinessApplicationConnectors.Where(link => link.ConnectorId == localConnector.Id).Select(link => link.Id).SingleAsync() });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = Service(db);
        var before = (await service.GetTechnicalRoleAsync(seed.Role))!;
        var request = PutTechnicalRoleRequest.From(before).ToSaveRequest() with
        {
            TechnicalPermissionIds = [localPermission.PublicId, remotePermission.PublicId], Reason = "Paquete de prueba entre Plataformas"
        };
        var preview = await service.PreviewTechnicalRoleAsync(seed.Role, "Grant", request);
        Assert.Equal(2, preview.PhysicalTargets.Count);
        Assert.Equal(1, preview.ImpactedPeople);
        Assert.Equal(1, preview.ImpactedAccounts);
        Assert.Equal("Automatic", preview.PhysicalTargets.Single(target => target.TargetId == localPermission.PublicId).ExecutionMode);
        Assert.Equal("Unavailable", preview.PhysicalTargets.Single(target => target.TargetId == remotePermission.PublicId).ExecutionMode);
        Assert.Equal(remoteApplication.PublicId, preview.PhysicalTargets.Single(target => target.TargetId == remotePermission.PublicId).Destination.BusinessApplicationId);
        Assert.Equal(remotePlatform.PublicId, preview.PhysicalTargets.Single(target => target.TargetId == remotePermission.PublicId).Destination.TechnicalPlatformId);
        Assert.Equal(remoteConnector.PublicId, preview.PhysicalTargets.Single(target => target.TargetId == remotePermission.PublicId).Destination.ConnectorId);
        Assert.Single(preview.Warnings);
        Assert.Empty((await service.GetTechnicalRoleAsync(seed.Role))!.TechnicalPermissions);

        await fixture.StartAsync(provider => new TechnicalAccessModelsController(Service(provider.GetRequiredService<SataxisDbContext>())));
        var route = $"/api/technicalaccessmodels/technicalroles/{seed.Role}";
        var payload = JsonSerializer.Serialize(request, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        fixture.SetRole(null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await fixture.Client.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await fixture.SendAsync(HttpMethod.Post, route + "/preview?operation=Grant", payload));
        fixture.SetRole(SysRoleCodes.ReadOnlyUser);
        Assert.Equal(HttpStatusCode.OK, (await fixture.Client.GetAsync(route)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.SendAsync(HttpMethod.Post, route + "/preview?operation=Grant", payload));
        fixture.SetRole(SysRoleCodes.IamAdministrator);
        Assert.Equal(HttpStatusCode.OK, await fixture.SendAsync(HttpMethod.Post, route + "/preview?operation=Grant", payload));
        using (var response = JsonDocument.Parse(fixture.LastResponseBody))
            Assert.Equal(2, response.RootElement.GetProperty("physicalTargets").GetArrayLength());

        var proposed = await service.SaveTechnicalRoleAsync(seed.Role, request);
        Assert.Empty(proposed.TechnicalPermissions);
        var task = await db.ExecutionQueueItems.SingleAsync(value => value.PublicId == proposed.ModelChangeTaskId);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        await service.ApplyProposedModelByInternalTaskIdAsync(task.Id);
        db.ChangeTracker.Clear();
        var saved = (await service.GetTechnicalRoleAsync(seed.Role))!;
        Assert.Null(saved.BusinessApplicationId);
        Assert.Null(saved.ConnectorId);
        Assert.Null(saved.TechnicalPlatformId);
        Assert.Equal(2, saved.TechnicalPermissions.Count);
        Assert.Equal(2, saved.Destinations.Select(value => value.TechnicalPlatformId).Distinct().Count());
        Assert.Equal(seed.Role, Assert.Single((await new TechnicalAccessCatalogService(db)
            .SearchTechnicalRolesAsync(null, remoteApplication.PublicId, remoteConnector.PublicId, 1, 20)).Items).Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveTechnicalRoleAsync(seed.Role,
            PutTechnicalRoleRequest.From(saved).ToSaveRequest() with { BusinessApplicationId = remoteApplication.PublicId }));
        Assert.Equal(saved.RowVersion, (await service.GetTechnicalRoleAsync(seed.Role))!.RowVersion);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CrossApplicationGraphResolvesBeforeProjectingAndFreezesAllChangedDestinations()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var root = await db.TechnicalRoles.SingleAsync();
        var localPermission = await db.TechnicalPermissions.SingleAsync();
        var platform = await db.TechnicalPlatforms.SingleAsync();
        var remoteApplication = new BusinessApplication { Code = "REMOTE", Name = "Otra Aplicación" };
        db.Add(remoteApplication);
        await db.SaveChangesAsync();
        // Dos Aplicaciones comparten el Conector: filtrar sólo por Conector no alcanza.
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = remoteApplication.Id, ConnectorId = localPermission.ConnectorId });
        var remoteResource = new TechnicalAccessResource
        {
            Code = "REMOTE_RESOURCE", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "OTRO_GRUPO_FICTICIO", ExternalReferenceType = "SamAccountName",
            BusinessApplicationId = remoteApplication.Id, TechnicalConnectionId = (await db.TechnicalConnections.SingleAsync()).Id
        };
        db.Add(remoteResource);
        await db.SaveChangesAsync();
        var remotePermission = new TechnicalPermission
        {
            Code = "REMOTE_PERMISSION", Name = "Permiso remoto", BusinessApplicationId = remoteApplication.Id,
            ConnectorId = localPermission.ConnectorId, Action = "AdGroupMembership", TechnicalAccessResourceId = remoteResource.Id
        };
        var child = new TechnicalRole
        {
            Code = "CHILD", Name = "Contenedor hijo"
        };
        var unrelated = new TechnicalRole
        {
            Code = "UNRELATED", Name = "Rol ajeno"
        };
        var unrelatedChild = new TechnicalRole
        {
            Code = "UNRELATED_CHILD", Name = "Otro Rol ajeno"
        };
        db.AddRange(remotePermission, child, unrelated, unrelatedChild);
        await db.SaveChangesAsync();
        db.AddRange(
            new TechnicalRolePermission { TechnicalRoleId = root.Id, TechnicalPermissionId = localPermission.Id },
            new TechnicalRolePermission { TechnicalRoleId = child.Id, TechnicalPermissionId = remotePermission.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = root.Id, ContributingTechnicalRoleId = child.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = unrelated.Id, ContributingTechnicalRoleId = unrelatedChild.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = unrelatedChild.Id, ContributingTechnicalRoleId = unrelated.Id });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var graph = new TechnicalRoleGraphResolutionService(db);
        var complete = await graph.ResolveAsync([root.Id], "Grant");
        Assert.Equal(new[] { localPermission.Id, remotePermission.Id }.Order(), complete.Targets.Select(target => target.TargetId).Order());
        Assert.Equal(new[] { root.Id, child.Id }, Assert.Single(complete.Targets.Single(target => target.TargetId == remotePermission.Id).Paths)
            .Select(step => step.TechnicalRoleId));
        Assert.Empty(db.ChangeTracker.Entries());
        await Assert.ThrowsAsync<InvalidOperationException>(() => graph.ResolveAsync([long.MaxValue], "Grant"));

        var materializer = new PolicyAccessReconciliationScopeMaterializer(db);
        var local = await materializer.ResolveRolesAsync([root.Id], localPermission.BusinessApplicationId, platform.Id, "Grant", default, strict: true);
        var remote = await materializer.ResolveRolesAsync([root.Id], remoteApplication.Id, platform.Id, "Grant", default, strict: true);
        Assert.Equal(localPermission.Id, Assert.Single(local!.Targets).TargetId);
        Assert.Equal(remotePermission.Id, Assert.Single(remote!.Targets).TargetId);
        Assert.Equal(localPermission.Id, Assert.Single(local.EffectiveCapabilities).TechnicalPermissionId);
        Assert.Equal(remotePermission.Id, Assert.Single(remote.EffectiveCapabilities).TechnicalPermissionId);
        Assert.Equal(complete.ResolutionFingerprint, local.ResolutionFingerprint);
        Assert.Equal(complete.ResolutionFingerprint, remote.ResolutionFingerprint);
        var model = (await Service(db).GetTechnicalRoleAsync(root.PublicId))!;
        Assert.Null(model.BusinessApplicationId);
        Assert.Null(model.ConnectorId);
        Assert.Null(model.TechnicalPlatformId);
        Assert.Equal(child.PublicId, Assert.Single(model.IncludedRoles).Id);
        Assert.Equal(2, model.Destinations.Count);
        Assert.Equal(new[] { model.TechnicalPermissions.Single().BusinessApplicationPublicId!.Value, remoteApplication.PublicId }.Order(),
            model.Destinations.Select(destination => destination.BusinessApplicationId).Order());
        var catalog = new TechnicalAccessCatalogService(db);
        var catalogRoot = Assert.Single((await catalog.SearchTechnicalRolesAsync("ROLE", remoteApplication.PublicId, null, 1, 20)).Items);
        Assert.Equal(root.PublicId, catalogRoot.Id);
        Assert.Equal(2, catalogRoot.Destinations.Count);
        Assert.Null(catalogRoot.BusinessApplicationPublicId);
        var worker = new AccessImpactService(db, null!, null!, null!);
        var loadPlan = typeof(AccessImpactService).GetMethod("LoadTechnicalRoleExecutionPlanAsync",
            BindingFlags.NonPublic | BindingFlags.Instance, [typeof(IReadOnlyCollection<TechnicalRole>), typeof(string), typeof(CancellationToken)])!;
        var workerPlanTask = (Task)loadPlan.Invoke(worker, [new[] { root }, "Grant", CancellationToken.None])!;
        await workerPlanTask;
        var workerPlan = workerPlanTask.GetType().GetProperty("Result")!.GetValue(workerPlanTask)!;
        var workerResolution = JsonSerializer.SerializeToElement(workerPlan, workerPlan.GetType()).GetProperty("Resolution");
        Assert.Equal(complete.ResolutionFingerprint, workerResolution.GetProperty("ResolutionFingerprint").GetString());
        Assert.Equal(2, workerResolution.GetProperty("Targets").GetArrayLength());
        Assert.False(await db.AccessRemediationTasks.AnyAsync());
        Assert.False(await db.ExecutionQueueItems.AnyAsync());

        var expectedRoot = new EffectiveTechnicalAccess("Role", root.Id, root.PublicId, root.Code, root.Name,
            null, string.Empty, null, null, true, false, "Missing",
            [new EffectiveAccessOrigin("FormalAdditionalLaborRole", 1, "Rol Laboral", "Contenedor entre Aplicaciones")], []);
        var calculation = new EffectiveAccessCalculation(1, DateTimeOffset.UtcNow, true, [expectedRoot], []);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, null!, null!, null!);
        Assert.True(await recipients.HasExpectedRecipientAccessAsync(calculation, localPermission.BusinessApplicationId, platform.Id, localPermission.ConnectorId, 101));
        Assert.True(await recipients.HasExpectedRecipientAccessAsync(calculation, remoteApplication.Id, platform.Id, localPermission.ConnectorId, 102));
        Assert.False(await recipients.HasExpectedRecipientAccessAsync(calculation, long.MaxValue, platform.Id, localPermission.ConnectorId, 101));

        var frozen = await materializer.MaterializeAsync(new PolicyAccessReconciliationScope([root.Id], [], [],
            RemovedRequestedTechnicalRoleIds: [child.Id]), default);
        Assert.Empty(frozen.RequestedTechnicalRoleIds);
        Assert.Equal(new[] { localPermission.Id, remotePermission.Id }.Order(), frozen.TechnicalPermissionIds.Order());
        Assert.Equal(remotePermission.Id, Assert.Single(frozen.RemovedTechnicalPermissionIds!));
        Assert.Empty(frozen.RemovedRequestedTechnicalRoleIds!);

        var certification = new CertificationScopeResolver(db, new EnterpriseLookupService(db));
        var roleDimension = new CertificationTechnicalDimension(CertificationTechnicalDimensionTypes.TechnicalRole, [root.PublicId]);
        var applicationDimension = new CertificationTechnicalDimension(CertificationTechnicalDimensionTypes.Application,
            [(await db.BusinessApplications.SingleAsync(application => application.Id == localPermission.BusinessApplicationId)).PublicId]);
        foreach (var dimensions in new[] { new[] { roleDimension, applicationDimension }, new[] { applicationDimension, roleDimension } })
        {
            var scope = await certification.ResolveDefinitionAsync(new CertificationScopeDefinition(
                CertificationScopeOrientations.OrganizationalToTechnical, new CertificationOrganizationalSelection(true),
                new CertificationTechnicalSelection(false, dimensions)));
            Assert.Equal(localPermission.Id, Assert.Single(scope.PermissionIds));
            Assert.Equal(localPermission.BusinessApplicationId, Assert.Single(scope.BusinessApplicationIds));
            Assert.Equal(localPermission.ConnectorId, Assert.Single(scope.ConnectorIds));
        }
        var wholeContainer = await certification.ResolveDefinitionAsync(new CertificationScopeDefinition(
            CertificationScopeOrientations.OrganizationalToTechnical, new CertificationOrganizationalSelection(true),
            new CertificationTechnicalSelection(false, [roleDimension])));
        Assert.Equal(2, wholeContainer.PermissionIds.Count);
        Assert.Equal(2, wholeContainer.BusinessApplicationIds.Count);

        var inactive = await db.TechnicalRoles.SingleAsync(role => role.Id == child.Id);
        inactive.Status = "Inactive";
        await db.SaveChangesAsync();
        Assert.Equal(localPermission.Id, Assert.Single((await graph.ResolveAsync([root.Id], "Grant")).Targets).TargetId);
        Assert.Equal(2, (await graph.ResolveAsync([root.Id], " revoke ")).Targets.Count);

        // La edición del hijo debe validar también un padre físico indirecto con RoleOnly.
        inactive.Status = "Active";
        db.TechnicalRolePermissions.Remove(await db.TechnicalRolePermissions.SingleAsync(link => link.TechnicalRoleId == child.Id));
        db.Add(new TechnicalRolePermission { TechnicalRoleId = child.Id, TechnicalPermissionId = localPermission.Id });
        var physicalParent = new TechnicalRole
        {
            Code = "PHYSICAL_PARENT", Name = "Padre físico", BusinessApplicationId = localPermission.BusinessApplicationId,
            ConnectorId = localPermission.ConnectorId, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly,
            TechnicalAccessResourceId = localPermission.TechnicalAccessResourceId, Action = "AdGroupMembership"
        };
        db.Add(physicalParent);
        await db.SaveChangesAsync();
        db.Add(new TechnicalRoleComposition { ReceivingTechnicalRoleId = physicalParent.Id, ContributingTechnicalRoleId = root.Id });
        await db.SaveChangesAsync();
        await graph.ValidateCompositionAsync(child, [localPermission.Id], []);
        var conflict = await Assert.ThrowsAsync<InvalidOperationException>(() => graph.ValidateCompositionAsync(child, [remotePermission.Id], []));
        Assert.Contains($"Rol Técnico físico {physicalParent.Id}", conflict.Message);
        Assert.Equal(localPermission.Id, (await db.TechnicalRolePermissions.SingleAsync(link => link.TechnicalRoleId == child.Id)).TechnicalPermissionId);
        var scopedRule = new SoDRule { FirstTechnicalRoleId = child.Id, SecondTechnicalPermissionId = localPermission.Id,
            BusinessApplicationId = localPermission.BusinessApplicationId, TechnicalPlatformId = platform.Id };
        Assert.Null(await new AccessCatalogPublicBoundaryService(db).ValidateSoDRuleScopeAsync(scopedRule));
        var scopes = await SoDLogicalRoleScopeResolver.ResolveAsync(db, [child.Id], default);
        Assert.Equal((localPermission.BusinessApplicationId, platform.Id), Assert.Single(scopes[child.Id]));
    }
}
