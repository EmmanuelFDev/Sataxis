using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task RecipientRetirementKeepsItsAuthorityUntilEveryTargetIsVerifiedSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Retiro de receptor con evidencia simulada; sin consultar AD");
            var db = fixture.Db;
            await SimulateDistinctDirectoryResourceIdentitiesAsync(db);
            var account = await db.Accounts.SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
            var link = await RecipientWithExpectedPermissionAsync(db, account);
            var personId = account.PersonId!.Value;
            await ConfigureImmediateAccountRecipientsAsync(db, account.Id);
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db,
                new EffectiveAccessCalculationService(db), new AccessGovernancePolicyService(db), new NullAuditWriter());
            var request = new SynchronizeApplicationConnectorAccountRecipientAccessRequest("Retiro de prueba SQL");
            var response = await recipients.UnlinkByInternalIdsAsync(personId, link.Id, request);
            Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
            db.ChangeTracker.Clear();
            link = await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync(x => x.Id == link.Id);
            Assert.Equal("Retiring", link.Status);
            Assert.False(link.IsDeleted);
            var frozen = link.RetirementSnapshotJson;
            using var snapshot = JsonDocument.Parse(frozen);
            var taskIds = snapshot.RootElement.GetProperty("TaskIds").EnumerateArray().Select(x => x.GetInt64()).ToArray();
            Assert.NotEmpty(taskIds);
            var tasks = await db.AccessRemediationTasks.Where(x => taskIds.Contains(x.Id)).ToArrayAsync();
            Assert.All(tasks, x => { Assert.EndsWith("Revoke", x.RemediationType); Assert.Equal(link.Id, x.ApplicationConnectorAccountRecipientId); });
            var count = await db.AccessRemediationTasks.CountAsync(x => x.ApplicationConnectorAccountRecipientId == link.Id);
            await recipients.UnlinkByInternalIdsAsync(personId, link.Id, request);
            await recipients.SynchronizePolicyAccountsByInternalIdAsync(personId, "Reconciliar durante retiro");
            db.ChangeTracker.Clear();
            Assert.Equal(count, await db.AccessRemediationTasks.CountAsync(x => x.ApplicationConnectorAccountRecipientId == link.Id));
            Assert.Equal(frozen, await db.ApplicationConnectorAccountRecipients.Where(x => x.Id == link.Id).Select(x => x.RetirementSnapshotJson).SingleAsync());
            Assert.Equal(UseCaseHttpStatus.Conflict, (await recipients.UpdateAccountByInternalIdsAsync(personId, account.Id,
                new PutAccountRequest { RowVersion = account.RowVersion, Username = "identidad-distinta", Domain = "",
                    IsPrivileged = false, Notes = "", Status = account.Status, OperationReason = "No debe cambiar durante el retiro" })).Status);
            tasks = await db.AccessRemediationTasks.Where(x => taskIds.Contains(x.Id)).ToArrayAsync();
            foreach (var status in new[] { AccessRemediationStatuses.Failed, AccessRemediationStatuses.Cancelled, AccessRemediationStatuses.VerificationPending })
            {
                tasks[0].Status = status;
                await db.SaveChangesAsync();
                await recipients.CompleteRetirementByInternalIdAsync(tasks[0].Id);
                await recipients.UnlinkByInternalIdsAsync(personId, link.Id, request);
                Assert.False(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == link.Id).Select(x => x.IsDeleted).SingleAsync());
                Assert.Equal(count, await db.AccessRemediationTasks.CountAsync(x => x.ApplicationConnectorAccountRecipientId == link.Id));
            }
            foreach (var task in tasks)
            {
                task.Status = AccessRemediationStatuses.Verified;
                task.VerifiedAt = DateTimeOffset.UtcNow;
                task.IsDryRunOnly = false;
            }
            await db.SaveChangesAsync();
            await recipients.CompleteRetirementByInternalIdAsync(tasks[0].Id);
            Assert.False(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == link.Id).Select(x => x.IsDeleted).SingleAsync());

            // Este fixture prueba el cierre persistido. No atribuye a AD la evidencia simulada.
            var identityTasks = await db.AccessRemediationTasks.Where(x => !x.IsDeleted
                && x.ApplicationConnectorAccountRecipientId == link.Id && x.RemediationType == "GovernedAccountResolveOrLink")
                .ToArrayAsync();
            foreach (var identityTask in identityTasks)
            {
                identityTask.Status = AccessRemediationStatuses.Verified;
                identityTask.VerifiedAt = DateTimeOffset.UtcNow;
                identityTask.IsDryRunOnly = false;
            }
            var state = new TechnicalAccessAssignmentStateService(db);
            foreach (var task in tasks)
            {
                if (task.TechnicalRoleId is { } roleId)
                    await state.RecordVerifiedRoleStateAsync(account.Id, link.Id, roleId, false, [], "simulación de verificación aislada SQL");
                if (task.TechnicalPermissionId is { } permissionId)
                    await state.RecordVerifiedPermissionStateAsync(account.Id, link.Id, permissionId, false, [], "simulación de verificación aislada SQL");
            }
            await db.SaveChangesAsync();
            await recipients.CompleteRetirementByInternalIdAsync(tasks[0].Id);
            db.ChangeTracker.Clear();
            var retired = await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync(x => x.Id == link.Id);
            Assert.True(retired.IsDeleted, JsonSerializer.Serialize(await db.AccessRemediationTasks.AsNoTracking()
                .Where(x => x.ApplicationConnectorAccountRecipientId == link.Id)
                .Select(x => new { x.RemediationType, x.Status, x.VerifiedAt, x.IsDryRunOnly }).ToArrayAsync()));
            Assert.Equal("Inactive", retired.Status);
            Assert.Equal(frozen, retired.RetirementSnapshotJson);
            Assert.NotNull(retired.DeletedAt);
            await recipients.CompleteRetirementByInternalIdAsync(tasks[0].Id);
            await recipients.SynchronizePolicyAccountsByInternalIdAsync(personId, "No recrear selección retirada");
            Assert.False(await db.ApplicationConnectorAccountRecipients.AnyAsync(x => !x.IsDeleted && x.PersonId == personId
                && x.BusinessApplicationConnectorId == retired.BusinessApplicationConnectorId));
            Assert.Equal(count, await db.AccessRemediationTasks.CountAsync(x => x.ApplicationConnectorAccountRecipientId == link.Id));
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task RecipientRetirementRollsBackStateAndTasksWhenAuditFailsSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Atomicidad de retiro de receptor sin consultas externas");
            var db = fixture.Db;
            await SimulateDistinctDirectoryResourceIdentitiesAsync(db);
            var account = await db.Accounts.SingleAsync(x => x.Username == "talvarez_pr1" && x.Source == "Active Directory");
            var link = await RecipientWithExpectedPermissionAsync(db, account);
            var beforeTasks = await db.AccessRemediationTasks.CountAsync();
            await ConfigureImmediateAccountRecipientsAsync(db, account.Id);
            var service = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new RetirementFailureAuditWriter());
            var result = await service.UnlinkByInternalIdsAsync(link.PersonId, link.Id,
                new SynchronizeApplicationConnectorAccountRecipientAccessRequest("Debe revertirse completo"));
            Assert.Equal(UseCaseHttpStatus.Conflict, result.Status);
            Assert.Contains("simulado para verificar rollback", JsonSerializer.Serialize(result.Value));
            db.ChangeTracker.Clear();
            var unchanged = await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.Id == link.Id);
            Assert.Equal("Active", unchanged.Status);
            Assert.False(unchanged.IsDeleted);
            Assert.Equal("{}", unchanged.RetirementSnapshotJson);
            Assert.Equal(beforeTasks, await db.AccessRemediationTasks.CountAsync());
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task RecipientRetirementBlocksEquivalentResourcesAndExplainsEmptyScopeSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Alcance compartido y vacío del retiro; sin consultar AD");
            var db = fixture.Db;
            await SimulateDistinctDirectoryResourceIdentitiesAsync(db);
            var link = await db.ApplicationConnectorAccountRecipients
                .Include(x => x.AccountTechnicalConnection).ThenInclude(x => x.Account)
                .Include(x => x.BusinessApplicationConnector)
                .Where(x => !x.IsDeleted && x.Status == "Active" && x.AccountTechnicalConnection.Account!.Username == "talvarez_pr1")
                .OrderBy(x => x.Id).FirstAsync();
            var account = link.AccountTechnicalConnection.Account!;
            await ConfigureImmediateAccountRecipientsAsync(db, account.Id);
            var permission = await db.TechnicalPermissions.Where(x => !x.IsDeleted
                && x.BusinessApplicationId == link.BusinessApplicationConnector.BusinessApplicationId
                && x.ConnectorId == link.BusinessApplicationConnector.ConnectorId).OrderBy(x => x.Id).FirstAsync();
            var original = await db.TechnicalAccessResources.SingleAsync(x => x.Id == permission.TechnicalAccessResourceId);
            await new TechnicalAccessAssignmentStateService(db).RecordVerifiedPermissionStateAsync(account.Id, link.Id, permission.Id,
                true, [], "Preparación del destino compartido en fixture SQL");
            var otherApplication = new BusinessApplication { Code = "APP-RETIRE-SHARED", Name = "Aplicación con destino compartido", Status = "Active" };
            db.BusinessApplications.Add(otherApplication);
            await db.SaveChangesAsync();
            original.BusinessApplicationId = null; // Recurso común; se conserva su identidad física única.
            var otherConnector = new BusinessApplicationConnector { BusinessApplicationId = otherApplication.Id,
                ConnectorId = link.BusinessApplicationConnector.ConnectorId };
            db.Add(otherConnector);
            await db.SaveChangesAsync();
            db.TechnicalRoles.Add(new TechnicalRole { Code = "ROLE-RETIRE-SHARED", Name = "Rol del mismo destino",
                BusinessApplicationId = otherApplication.Id, ConnectorId = otherConnector.ConnectorId, TechnicalAccessResourceId = original.Id,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Status = "Active" });
            db.ApplicationConnectorAccountRecipients.Add(new ApplicationConnectorAccountRecipient { PersonId = link.PersonId,
                BusinessApplicationConnectorId = otherConnector.Id, AccountTechnicalConnectionId = link.AccountTechnicalConnectionId, Status = "Active" });
            await db.SaveChangesAsync();
            var tasksBefore = await db.AccessRemediationTasks.CountAsync();
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new NullAuditWriter());
            var conflict = await recipients.UnlinkByInternalIdsAsync(link.PersonId, link.Id,
                new SynchronizeApplicationConnectorAccountRecipientAccessRequest("No afectar el destino de otra Aplicación"));
            Assert.Equal(UseCaseHttpStatus.Conflict, conflict.Status);
            Assert.Contains("comparte destinos", JsonSerializer.Serialize(conflict.Value));
            db.ChangeTracker.Clear();
            Assert.Equal("Active", await db.ApplicationConnectorAccountRecipients.Where(x => x.Id == link.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal(tasksBefore, await db.AccessRemediationTasks.CountAsync());

            var person = new Person { EmployeeNumber = "RETIRE-EMPTY", FirstName = "Persona", LastName = "Sin destinos", EmploymentStatus = "Active" };
            db.Persons.Add(person);
            await db.SaveChangesAsync();
            var emptyAccount = new Account { PersonId = person.Id, TechnicalPlatformId = account.TechnicalPlatformId,
                Username = "retire.empty", Status = "Active" };
            db.Accounts.Add(emptyAccount);
            await db.SaveChangesAsync();
            var connection = new AccountTechnicalConnection { AccountId = emptyAccount.Id, ConnectorId = link.AccountTechnicalConnection.ConnectorId,
                TechnicalConnectionId = link.AccountTechnicalConnection.TechnicalConnectionId };
            db.AccountTechnicalConnections.Add(connection);
            await db.SaveChangesAsync();
            var empty = new ApplicationConnectorAccountRecipient { PersonId = person.Id, AccountTechnicalConnectionId = connection.Id,
                BusinessApplicationConnectorId = link.BusinessApplicationConnectorId, Status = "Active" };
            db.ApplicationConnectorAccountRecipients.Add(empty);
            await db.SaveChangesAsync();
            var result = await recipients.UnlinkByInternalIdsAsync(person.Id, empty.Id,
                new SynchronizeApplicationConnectorAccountRecipientAccessRequest("Retirar una configuración sin destinos administrados"));
            Assert.Equal(UseCaseHttpStatus.Ok, result.Status);
            var saved = Assert.IsType<AccountModelSaveResponse>(result.Value);
            Assert.True(saved.Changed);
            Assert.Null(saved.Task);
            var retirement = Assert.IsType<RecipientRetirementResult>(saved.Retirement);
            Assert.Equal("Completed", retirement.State);
            Assert.Equal("NoManagedTargets", retirement.PhysicalCoverage);
            Assert.Equal(0, retirement.TargetCount);
            Assert.Contains("No se evaluaron los accesos externos", retirement.Message);
            Assert.Empty(retirement.RemediationTaskIds);
            db.ChangeTracker.Clear();
            Assert.True(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == empty.Id).Select(x => x.IsDeleted).SingleAsync());
            Assert.False(await db.AccessRemediationTasks.AnyAsync(x => x.ApplicationConnectorAccountRecipientId == empty.Id));
        });

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public Task RecipientRetirementResolvesAliasesAndBlocksUnknownDirectorySharingSql()
        => WithAccessImpactSqlFixtureAsync(async fixture =>
        {
            await fixture.TestData.LoadAsync("Identidades de recursos simuladas en SQL; sin consultas ni escrituras AD");
            var db = fixture.Db;
            var seed = await db.ApplicationConnectorAccountRecipients
                .Include(x => x.AccountTechnicalConnection).ThenInclude(x => x.TechnicalConnection)
                .Include(x => x.BusinessApplicationConnector)
                .FirstAsync(x => x.AccountTechnicalConnection.TechnicalConnection!.Type == TechnicalConnectionTypes.ActiveDirectoryLdap);
            var platformId = seed.AccountTechnicalConnection.TechnicalConnection!.TechnicalPlatformId;
            var person = new Person { EmployeeNumber = "RETIRE-ALIAS", FirstName = "Prueba", LastName = "Alias", EmploymentStatus = "Active" };
            var application = new BusinessApplication { Code = "RETIRE-ALIAS-ONE", Name = "Primera Aplicación", Status = "Active" };
            var otherApplication = new BusinessApplication { Code = "RETIRE-ALIAS-TWO", Name = "Segunda Aplicación", Status = "Active" };
            db.AddRange(person, application, otherApplication);
            await db.SaveChangesAsync();
            var account = new Account { PersonId = person.Id, TechnicalPlatformId = platformId, Username = "retire.alias", Status = "Active" };
            var connector = new BusinessApplicationConnector { BusinessApplicationId = application.Id,
                ConnectorId = seed.BusinessApplicationConnector.ConnectorId };
            var otherConnector = new BusinessApplicationConnector { BusinessApplicationId = otherApplication.Id,
                ConnectorId = seed.BusinessApplicationConnector.ConnectorId };
            var resource = new TechnicalAccessResource { Code = "RETIRE-ALIAS-ONE", TechnicalConnectionId = seed.AccountTechnicalConnection.TechnicalConnectionId,
                BusinessApplicationId = application.Id, ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup };
            var otherResource = new TechnicalAccessResource { Code = "RETIRE-ALIAS-TWO", TechnicalConnectionId = seed.AccountTechnicalConnection.TechnicalConnectionId,
                BusinessApplicationId = otherApplication.Id, ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup };
            db.AddRange(account, connector, otherConnector, resource, otherResource);
            await db.SaveChangesAsync();
            var connection = new AccountTechnicalConnection { AccountId = account.Id, ConnectorId = connector.ConnectorId,
                TechnicalConnectionId = seed.AccountTechnicalConnection.TechnicalConnectionId,
                ExternalAccountId = Guid.NewGuid().ToString("D"), ExternalAccountIdType = "ObjectGuid",
                ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified };
            var permission = new TechnicalPermission { Code = "RETIRE-ALIAS", Name = "Permiso original", BusinessApplicationId = application.Id,
                ConnectorId = connector.ConnectorId, TechnicalAccessResourceId = resource.Id, Status = "Active" };
            var otherRole = new TechnicalRole { Code = "RETIRE-ALIAS", Name = "Rol de otra Aplicación", BusinessApplicationId = otherApplication.Id,
                ConnectorId = otherConnector.ConnectorId, TechnicalAccessResourceId = otherResource.Id,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Status = "Active" };
            db.AddRange(connection, permission, otherRole);
            await db.SaveChangesAsync();
            var link = new ApplicationConnectorAccountRecipient { PersonId = person.Id, AccountTechnicalConnectionId = connection.Id,
                BusinessApplicationConnectorId = connector.Id, Status = "Active" };
            var otherLink = new ApplicationConnectorAccountRecipient { PersonId = person.Id, AccountTechnicalConnectionId = connection.Id,
                BusinessApplicationConnectorId = otherConnector.Id, Status = "Active" };
            db.AddRange(link, otherLink);
            await db.SaveChangesAsync();
            await new TechnicalAccessAssignmentStateService(db).RecordVerifiedPermissionStateAsync(account.Id, link.Id, permission.Id,
                true, [], "Presencia simulada sólo en la base temporal SQL");
            await db.SaveChangesAsync();
            var tasksBefore = await db.AccessRemediationTasks.CountAsync();
            var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
                new AccessGovernancePolicyService(db), new NullAuditWriter());
            var request = new SynchronizeApplicationConnectorAccountRecipientAccessRequest("Verificar exclusividad antes de retirar");
            await ConfigureImmediateAccountRecipientsAsync(db, account.Id);
            var groupGuid = Guid.NewGuid();
            var cases = new[]
            {
                (Left: "CN=Grupo,DC=fixture", LeftResolved: groupGuid.ToString("D"), LeftPath: "", Right: "grupo-amigable", RightResolved: groupGuid.ToString("B"), RightPath: "", Message: "comparte destinos"),
                (Left: "CN=Grupo,DC=fixture", LeftResolved: "", LeftPath: "", Right: groupGuid.ToString("D"), RightResolved: "", RightPath: "CN=Grupo,DC=fixture", Message: "comparte destinos"),
                (Left: groupGuid.ToString("N"), LeftResolved: "", LeftPath: "", Right: groupGuid.ToString("B").ToUpperInvariant(), RightResolved: "", RightPath: "", Message: "comparte destinos"),
                (Left: "S-1-5-21-10-20-30-400", LeftResolved: "", LeftPath: "", Right: groupGuid.ToString("D"), RightResolved: "", RightPath: "", Message: "No se puede descartar"),
                (Left: "CN=Grupo,DC=fixture", LeftResolved: "", LeftPath: "", Right: groupGuid.ToString("D"), RightResolved: "", RightPath: "", Message: "No se puede descartar"),
                (Left: "S-1-invalido", LeftResolved: "", LeftPath: "", Right: "S-1-otro-invalido", RightResolved: "", RightPath: "", Message: "No se puede descartar"),
                (Left: "", LeftResolved: "", LeftPath: "", Right: groupGuid.ToString("D"), RightResolved: "", RightPath: "", Message: "No se puede descartar")
            };
            foreach (var sample in cases)
            {
                db.ChangeTracker.Clear();
                resource = await db.TechnicalAccessResources.SingleAsync(x => x.Id == resource.Id);
                otherResource = await db.TechnicalAccessResources.SingleAsync(x => x.Id == otherResource.Id);
                resource.ExternalReference = sample.Left;
                resource.ResolvedExternalReference = sample.LeftResolved;
                resource.ResolvedResourcePath = sample.LeftPath;
                otherResource.ExternalReference = sample.Right;
                otherResource.ResolvedExternalReference = sample.RightResolved;
                otherResource.ResolvedResourcePath = sample.RightPath;
                resource.ExternalScope = "ámbito declarado uno";
                otherResource.ExternalScope = "ámbito declarado dos";
                await db.SaveChangesAsync();
                var result = await recipients.UnlinkByInternalIdsAsync(person.Id, link.Id, request);
                Assert.Equal(UseCaseHttpStatus.Conflict, result.Status);
                Assert.Contains(sample.Message, JsonSerializer.Serialize(result.Value));
                db.ChangeTracker.Clear();
                Assert.Equal("Active", await db.ApplicationConnectorAccountRecipients.Where(x => x.Id == link.Id).Select(x => x.Status).SingleAsync());
                Assert.Equal(tasksBefore, await db.AccessRemediationTasks.CountAsync());
            }

            // Dos GUID distintos sí permiten probar destinos distintos en la misma Conexión AD.
            resource = await db.TechnicalAccessResources.SingleAsync(x => x.Id == resource.Id);
            otherResource = await db.TechnicalAccessResources.SingleAsync(x => x.Id == otherResource.Id);
            resource.ExternalReference = "CN=Grupo,DC=fixture";
            resource.ResolvedExternalReference = groupGuid.ToString("D");
            otherResource.ExternalReference = "CN=Otro,DC=fixture";
            otherResource.ResolvedExternalReference = Guid.NewGuid().ToString("D");
            await db.SaveChangesAsync();
            var allowed = await recipients.UnlinkByInternalIdsAsync(person.Id, link.Id, request);
            Assert.Equal(UseCaseHttpStatus.Ok, allowed.Status);
            db.ChangeTracker.Clear();
            Assert.Equal("Retiring", await db.ApplicationConnectorAccountRecipients.Where(x => x.Id == link.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal("Active", await db.ApplicationConnectorAccountRecipients.Where(x => x.Id == otherLink.Id).Select(x => x.Status).SingleAsync());
            Assert.False(await db.AccessRemediationTasks.AnyAsync(x => x.ApplicationConnectorAccountRecipientId == otherLink.Id));
        });

    private static async Task SimulateDistinctDirectoryResourceIdentitiesAsync(SATAxis.Infrastructure.Data.SataxisDbContext db)
    {
        // Identidades ficticias únicamente para estas pruebas de persistencia. No representan lecturas de AD.
        var connectionIds = await db.TechnicalConnections.Where(x => x.Type == TechnicalConnectionTypes.ActiveDirectoryLdap)
            .Select(x => x.Id).ToArrayAsync();
        foreach (var resource in await db.TechnicalAccessResources.Where(x => connectionIds.Contains(x.TechnicalConnectionId)).ToArrayAsync())
        {
            resource.ResolvedExternalReference = resource.PublicId.ToString("D");
            resource.ResolvedExternalReferenceType = "ObjectGuid";
            resource.ResolvedResourcePath = null;
        }
        foreach (var connection in await db.AccountTechnicalConnections.Where(x =>
                     connectionIds.Contains(x.TechnicalConnectionId)).ToArrayAsync())
        {
            connection.ExternalAccountId = Guid.NewGuid().ToString("D");
            connection.ExternalAccountIdType = "ObjectGuid";
            connection.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified;
        }
        await db.SaveChangesAsync();
    }

    private static async Task<ApplicationConnectorAccountRecipient> RecipientWithExpectedPermissionAsync(
        SATAxis.Infrastructure.Data.SataxisDbContext db, Account account)
    {
        // La matriz completa contiene también receptores sin objetivos físicos esperados.
        var calculation = await new EffectiveAccessCalculationService(db)
            .CalculateAsync(account.PersonId!.Value, DateTimeOffset.UtcNow);
        Assert.NotNull(calculation);
        var permissionIds = calculation.Permissions.Select(x => x.AccessId).ToArray();
        Assert.NotEmpty(permissionIds);
        return await db.ApplicationConnectorAccountRecipients
            .Include(x => x.AccountTechnicalConnection).ThenInclude(x => x.Account)
            .Include(x => x.BusinessApplicationConnector)
            .Where(x => x.AccountTechnicalConnection.AccountId == account.Id && !x.IsDeleted && x.Status == "Active"
                && db.TechnicalPermissions.Any(permission => permissionIds.Contains(permission.Id)
                    && !permission.IsDeleted && permission.Status == "Active"
                    && permission.BusinessApplicationId == x.BusinessApplicationConnector.BusinessApplicationId
                    && permission.ConnectorId == x.BusinessApplicationConnector.ConnectorId))
            .OrderBy(x => x.Id).FirstAsync();
    }

    private sealed class RetirementFailureAuditWriter : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado para verificar rollback.");
    }
}
