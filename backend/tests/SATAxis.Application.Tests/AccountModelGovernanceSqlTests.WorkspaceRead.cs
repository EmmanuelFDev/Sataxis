using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task WorkspaceCatalogKeepsExpectedObservedInactiveAndDeletedAccessDistinctWithoutCreatingWork()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var data = await SeedAsync(db, approvals: false);
        var resource = new TechnicalAccessResource { Code = "WS-LECTURA", TechnicalConnectionId = data.OldConnector.TechnicalConnectionId };
        db.Add(resource); await db.SaveChangesAsync();
        var applicationId = data.NewRelation.BusinessApplicationId;
        var observed = new TechnicalPermission { Code = "OBS", Name = "Observado inactivo", Status = "Inactive",
            BusinessApplicationId = data.OldApplication.Id, ConnectorId = data.OldConnector.Id };
        var expected = new TechnicalPermission { Code = "ESP", Name = "Esperado activo",
            BusinessApplicationId = applicationId, ConnectorId = data.NewConnector.Id };
        var inactive = new TechnicalPermission { Code = "INA", Name = "Esperado inactivo", Status = "Inactive",
            BusinessApplicationId = applicationId, ConnectorId = data.NewConnector.Id };
        var deleted = new TechnicalPermission { Code = "BAJA", Name = "Eliminado", IsDeleted = true,
            BusinessApplicationId = applicationId, ConnectorId = data.NewConnector.Id };
        foreach (var permission in new[] { observed, expected, inactive, deleted }) permission.TechnicalAccessResourceId = resource.Id;
        db.AddRange(observed, expected, inactive, deleted);
        await db.SaveChangesAsync();
        var laborRoleId = await db.PersonAdditionalLaborRoleAssignments.Where(x => x.PersonId == data.Person.Id)
            .Select(x => x.LaborRoleId).SingleAsync();
        db.AddRange(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRoleId, TechnicalPermissionId = expected.Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = laborRoleId, TechnicalPermissionId = inactive.Id },
            new AccountTechnicalPermissionAssignment { AccountId = data.Account.Id, TechnicalPermissionId = observed.Id,
                ObservedState = TechnicalAccessAssignmentStates.Present });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var catalog = new RecipientWorkspaceAccessCatalog(db);
        var rows = await catalog.ReadAsync(false, [expected.Id, inactive.Id, observed.Id, deleted.Id], default);
        Assert.Equal(3, rows.Count);
        Assert.Contains(rows, x => x.Id == inactive.Id && x.Status == "Inactive");
        Assert.DoesNotContain(rows, x => x.Id == deleted.Id);

        var workspace = Assert.IsType<ApplicationConnectorAccountRecipientAccessWorkspace>(
            (await Model(db, data.Requester).GetAsync(data.Person.PublicId)).Value);
        var actual = Assert.Single(workspace.Items).Access;
        var observedRow = Assert.Single(actual);
        Assert.Equal(observed.PublicId, observedRow.AccessId);
        Assert.True(observedRow.Observed); Assert.False(observedRow.Expected);
        var desired = workspace.ExpectedAccess.SelectMany(x => x.Access).ToArray();
        Assert.Contains(desired, x => x.AccessId == expected.PublicId && x.Expected);
        Assert.DoesNotContain(desired, x => x.AccessId == inactive.PublicId || x.AccessId == deleted.PublicId);
        Assert.All(workspace.ExpectedAccess, x => Assert.Equal(data.NewConnector.PublicId, x.ConnectorId));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Equal("Inactive", (await db.Accounts.SingleAsync(x => x.Id == data.Account.Id)).Status);

        var container = new TechnicalRole { Code = "WS-RAIZ", Name = "Contenedor transversal" };
        db.Add(container); await db.SaveChangesAsync();
        var physicalRoleId = await db.TechnicalRoles.Where(x => x.ConnectorId == data.NewConnector.Id).Select(x => x.Id).SingleAsync();
        db.AddRange(new TechnicalRolePermission { TechnicalRoleId = container.Id, TechnicalPermissionId = observed.Id },
            new TechnicalRolePermission { TechnicalRoleId = container.Id, TechnicalPermissionId = expected.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = container.Id, ContributingTechnicalRoleId = physicalRoleId });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var scope = new PolicyAccessReconciliationScopeMaterializer(db);
        var readScope = new RecipientWorkspaceAccessCatalog(db);
        var platformId = await db.TechnicalConnections.Where(x => x.Id == data.OldConnector.TechnicalConnectionId)
            .Select(x => x.TechnicalPlatformId).SingleAsync();
        foreach (var operation in new[] { TechnicalPermissionOperationTypes.Grant, TechnicalPermissionOperationTypes.Revoke })
        foreach (var application in new[] { data.OldApplication.Id, applicationId })
        foreach (var connector in new long?[] { null, data.OldConnector.Id, data.NewConnector.Id })
        {
            var canonical = await scope.ResolveRolesAsync([container.Id, physicalRoleId], application, platformId,
                operation, default, connectorId: connector);
            var cached = await scope.ResolveRolesAsync([container.Id, physicalRoleId], application, platformId,
                operation, default, connectorId: connector, readCatalog: readScope);
            // Incluye raíces, destinos, caminos, capacidades, avisos y huella.
            Assert.Equal(JsonSerializer.Serialize(canonical), JsonSerializer.Serialize(cached));
        }
        // La comparación de estados sigue siendo la de SQL (collation), no una
        // nueva igualdad ordinal al reutilizar los metadatos en memoria.
        await db.TechnicalRoles.Where(x => x.Id == container.Id || x.Id == physicalRoleId)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "active"));
        await db.TechnicalPermissions.Where(x => x.Id == expected.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "active"));
        var caseScope = new RecipientWorkspaceAccessCatalog(db);
        Assert.True(Assert.Single(await caseScope.ReadAsync(false, [expected.Id], default)).ActivePermissionGrant);
        var canonicalCase = await scope.ResolveRolesAsync([container.Id, physicalRoleId], applicationId, platformId,
            TechnicalPermissionOperationTypes.Grant, default, connectorId: data.NewConnector.Id);
        var cachedCase = await scope.ResolveRolesAsync([container.Id, physicalRoleId], applicationId, platformId,
            TechnicalPermissionOperationTypes.Grant, default, connectorId: data.NewConnector.Id, readCatalog: caseScope);
        Assert.Equal(JsonSerializer.Serialize(canonicalCase), JsonSerializer.Serialize(cachedCase));
        var largeRequest = Enumerable.Range(1_000_000, 4097).Select(x => (long)x).Append(container.Id).Append(physicalRoleId).ToArray();
        var canonicalLarge = await scope.ResolveRolesAsync(largeRequest, applicationId, platformId,
            TechnicalPermissionOperationTypes.Grant, default, connectorId: data.NewConnector.Id);
        var cachedLarge = await scope.ResolveRolesAsync(largeRequest, applicationId, platformId,
            TechnicalPermissionOperationTypes.Grant, default, connectorId: data.NewConnector.Id, readCatalog: caseScope);
        Assert.Equal(JsonSerializer.Serialize(canonicalLarge), JsonSerializer.Serialize(cachedLarge));
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => caseScope.ReadAsync(false, [expected.Id], cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => caseScope.ResolveRoleGraphAsync(
            [container.Id, physicalRoleId], TechnicalPermissionOperationTypes.Grant, cancelled.Token));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }
}
