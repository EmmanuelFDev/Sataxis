using SATAxis.Infrastructure.Services;
using SATAxis.Application.TestData.Sets.Demo;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.TestData.Sets.Demo;

public sealed partial class DemoTestDataSet
{
    private async Task RemoveUnusedCashierAccountsAsync(TestDataManifest manifest, DateTimeOffset effectiveAt, CancellationToken ct)
    {
        var accountIds = manifest.Get<Account>().ToArray();
        var cashierIds = await _db.PersonOrganizationalAssignments.AsNoTracking()
            .Where(assignment => assignment.IsPrimary && assignment.OrganizationUnitPosition!.Position!.Code == "POS_CAJERO"
                && assignment.ValidFrom <= effectiveAt && (assignment.ValidTo == null || assignment.ValidTo > effectiveAt))
            .Select(assignment => assignment.PersonId).Distinct().ToArrayAsync(ct);
        var accounts = await _db.Accounts.AsNoTracking().Where(account => accountIds.Contains(account.Id)
            && account.PersonId.HasValue && cashierIds.Contains(account.PersonId.Value) && !account.IsMainAccount
            && !_db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Any(link => link.AccountTechnicalConnection.AccountId == account.Id)
            && !_db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().Any(access => access.AccountId == account.Id)
            && !_db.AccountTechnicalRoleAssignments.IgnoreQueryFilters().Any(access => access.AccountId == account.Id)).ToArrayAsync(ct);
        var calculation = new EffectiveAccessCalculationService(_db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(_db, calculation, new AccessGovernancePolicyService(_db), _audit);
        var removals = new TestDataManifest();
        foreach (var personAccounts in accounts.GroupBy(account => account.PersonId!.Value))
        {
            // Una preparación para un período futuro no se retira por no tener esperado actual.
            if (await _db.PersonOrganizationalAssignments.AnyAsync(row => row.PersonId == personAccounts.Key && row.ValidFrom > effectiveAt, ct)
                || await _db.PersonAdditionalLaborRoleAssignments.AnyAsync(row => row.PersonId == personAccounts.Key && row.ValidFrom > effectiveAt, ct)
                || await _db.PersonAgileRoleAssignments.AnyAsync(row => row.PersonId == personAccounts.Key && row.StartDate > effectiveAt, ct)) continue;
            var expected = await calculation.CalculateAsync(personAccounts.Key, effectiveAt, ct)
                ?? throw new InvalidOperationException("No se pudo comprobar el acceso esperado del Cajero antes de definir sus Cuentas de prueba.");
            foreach (var account in personAccounts)
            {
                var identities = await _db.AccountTechnicalConnections.AsNoTracking().Where(identity => identity.AccountId == account.Id).ToArrayAsync(ct);
                if (identities.Length == 0) continue;
                var connectorIds = identities.Select(identity => identity.ConnectorId).ToArray();
                var targets = await _db.BusinessApplicationConnectors.AsNoTracking().Where(target => connectorIds.Contains(target.ConnectorId)).ToArrayAsync(ct);
                var needed = false;
                foreach (var target in targets)
                    needed |= await recipients.HasExpectedRecipientAccessAsync(expected, target.BusinessApplicationId,
                        account.TechnicalPlatformId, target.ConnectorId, account.Id, ct);
                if (needed) continue;
                removals.Add(account);
                foreach (var identity in identities) removals.Add(identity);
            }
        }
        if (removals.Get<Account>().Count == 0) return;
        await DeleteAsync<AccountTechnicalConnection>(removals, ct);
        await DeleteAsync<Account>(removals, ct);
        foreach (var id in removals.Get<AccountTechnicalConnection>()) manifest.Remove<AccountTechnicalConnection>(id);
        foreach (var id in removals.Get<Account>()) manifest.Remove<Account>(id);
        await PersistManifestOnlyAsync(manifest, ct);
    }

    private async Task SeedManualPermissionRecipientReferenceAsync(
        TestDataManifest manifest, CancellationToken cancellationToken)
    {
        // La copia tiene sus propios IDs; localizar la misma asignación por su Cuenta,
        // sin conservar una referencia fija al PublicId de la asignación del default.
        var assignmentIds = manifest.Get<AccountTechnicalPermissionAssignment>().ToArray();
        var assignment = await _db.AccountTechnicalPermissionAssignments
            .Include(x => x.TechnicalPermission).Include(x => x.Account).SingleAsync(x =>
                assignmentIds.Contains(x.Id) && x.Account!.Username == "lbenitezsql"
                    && x.Account.TechnicalPlatform!.Code == "PLAT_SQL_SERVER", cancellationToken);
        assignment.ApplicationConnectorAccountRecipientId = await _db.ApplicationConnectorAccountRecipients
            .Where(x => x.AccountTechnicalConnection!.AccountId == assignment.AccountId
                && x.BusinessApplicationConnector!.BusinessApplicationId == assignment.TechnicalPermission!.BusinessApplicationId
                && x.BusinessApplicationConnector.ConnectorId == assignment.TechnicalPermission.ConnectorId)
            .Select(x => x.Id).SingleAsync(cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedExpectedAccountRecipientsAsync(
        TestDataManifest manifest,
        DateTimeOffset effectiveAt,
        ITestDataProgressReporter progress,
        CancellationToken cancellationToken,
        string selectionSource = ApplicationConnectorAccountRecipientSelectionSources.Manual)
    {
        await progress.ReportAsync(new TestDataProgressUpdate(90, 90, 100,
            "Vinculando Cuentas únicamente a sus Aplicaciones con acceso esperado"), cancellationToken);
        await progress.CheckpointAsync(cancellationToken);

        var accountIds = manifest.Get<Account>().ToArray();
        var connections = await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && accountIds.Contains(x.AccountId)
                && !x.Account!.IsDeleted && x.Account.PersonId.HasValue)
            .Select(x => new { x.Id, x.AccountId, PersonId = x.Account!.PersonId!.Value,
                x.ConnectorId, x.TechnicalConnectionId, x.Account.TechnicalPlatformId })
            .OrderBy(x => x.PersonId).ThenBy(x => x.AccountId)
            .ToArrayAsync(cancellationToken);
        var connectorIds = connections.Select(x => x.ConnectorId).Distinct().ToArray();
        var permissionRoutes = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && connectorIds.Contains(x.ConnectorId)
                && (x.Status == "Active" || x.Status == "Activo"))
            .Select(x => new { x.Id, x.BusinessApplicationId, x.ConnectorId })
            .ToArrayAsync(cancellationToken);
        var bindings = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && connectorIds.Contains(x.ConnectorId)
                && !x.BusinessApplication!.IsDeleted && x.BusinessApplication.Status == "Active"
                && !x.Connector!.IsDeleted && (x.Connector.Status == "Active" || x.Connector.Status == "Activo"))
            .Select(x => new { x.Id, x.BusinessApplicationId, x.ConnectorId,
                x.Connector!.TechnicalConnectionId })
            .ToArrayAsync(cancellationToken);
        var connectionIds = connections.Select(x => x.Id).ToArray();
        var existing = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && connectionIds.Contains(x.AccountTechnicalConnectionId))
            .Select(x => new { x.AccountTechnicalConnectionId, x.BusinessApplicationConnectorId })
            .ToArrayAsync(cancellationToken);
        var existingTargets = existing.Select(x => (x.AccountTechnicalConnectionId, x.BusinessApplicationConnectorId))
            .ToHashSet();
        var calculationService = new EffectiveAccessCalculationService(_db);
        var recipientService = new ApplicationConnectorAccountRecipientAccessService(_db,
            calculationService, new AccessGovernancePolicyService(_db), _audit);

        foreach (var personConnections in connections.GroupBy(x => x.PersonId))
        {
            await progress.CheckpointAsync(cancellationToken);
            var calculation = await calculationService.CalculateAsync(personConnections.Key, effectiveAt, cancellationToken)
                ?? throw new InvalidOperationException("No se pudo calcular el acceso esperado de una Identidad del escenario.");
            var expectedApplications = calculation.Roles.Concat(calculation.Permissions)
                .Where(x => x.BusinessApplicationId.HasValue && x.ExpectedOrigins.Count > 0)
                .Select(x => x.BusinessApplicationId!.Value).ToHashSet();
            var accountScopedPermissions = calculation.Permissions.SelectMany(access =>
                access.ExpectedOrigins.Where(origin => origin.AccountId.HasValue)
                    .Select(origin => (AccountId: origin.AccountId!.Value, PermissionId: access.AccessId)))
                .ToHashSet();
            var recipients = new List<ApplicationConnectorAccountRecipient>();
            foreach (var connection in personConnections)
            {
                foreach (var binding in bindings.Where(x => x.ConnectorId == connection.ConnectorId
                    && x.TechnicalConnectionId == connection.TechnicalConnectionId
                    && expectedApplications.Contains(x.BusinessApplicationId)))
                {
                    // Las justificaciones manuales ya señalan la Cuenta exacta.
                    // Su permiso determina la Aplicación y el Conector; no es una selección por Plataforma.
                    var hasAccountScopedPermission = permissionRoutes.Any(permission =>
                        permission.BusinessApplicationId == binding.BusinessApplicationId
                        && permission.ConnectorId == connection.ConnectorId
                        && accountScopedPermissions.Contains((connection.AccountId, permission.Id)));
                    if (existingTargets.Contains((connection.Id, binding.Id))
                        || (!hasAccountScopedPermission
                            && !await recipientService.HasExpectedRecipientAccessAsync(calculation,
                            binding.BusinessApplicationId, connection.TechnicalPlatformId, connection.ConnectorId,
                            connection.AccountId, cancellationToken)))
                        continue;

                    recipients.Add(new ApplicationConnectorAccountRecipient
                    {
                        PersonId = connection.PersonId,
                        BusinessApplicationConnectorId = binding.Id,
                        AccountTechnicalConnectionId = connection.Id,
                        SelectionSource = hasAccountScopedPermission
                            ? ApplicationConnectorAccountRecipientSelectionSources.Manual : selectionSource,
                        Status = "Active"
                    });
                    existingTargets.Add((connection.Id, binding.Id));
                }
            }
            // Se insertan filas nuevas y sus IDs de manifiesto en el mismo checkpoint
            // transaccional existente. No se modifican vínculos ni evidencias previos.
            await AddAndTrackAsync(manifest, recipients, cancellationToken);
        }
    }
}
