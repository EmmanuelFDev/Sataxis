using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.Access;
using SATAxis.Application.Abstractions;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private sealed record PresentationTask(long? RecipientId, long? AccountId, long? ConnectorId, long? ApplicationId);
    private sealed record RecipientPresentationReadContext(RecipientRetentionDefaults Defaults,
        IReadOnlyList<PresentationTask> Tasks, IReadOnlyList<EffectiveAccessCalculation?> Future);

    private async Task<RecipientPresentationReadContext> ReadRecipientPresentationContextAsync(long personId,
        long[] accountIds, DateTimeOffset at, CancellationToken ct)
    {
        var terminal = new[] { AccessRemediationStatuses.Verified, AccessRemediationStatuses.Cancelled,
            AccessRemediationStatuses.Rejected, AccessRemediationStatuses.Closed };
        var tasks = await AccessRemediationDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId == personId && !terminal.Contains(x.Status))
            .Select(x => new PresentationTask(x.ApplicationConnectorAccountRecipientId, x.AccountId, x.ConnectorId, x.BusinessApplicationId)).ToArrayAsync(ct);
        var future = new List<EffectiveAccessCalculation?>();
        foreach (var date in await ReadFutureRecipientNeedDatesAsync(personId, accountIds, at, ct))
            future.Add(await _effectiveAccess.CalculateAsync(personId, date, ct));
        return new(await RecipientRetentionPolicyResolver.ReadDefaultsAsync(_db, ct), tasks, future);
    }

    private async Task<RecipientAssociationPresentation> BuildRecipientPresentationAsync(
        ApplicationConnectorAccountRecipient link, Account account, AccountTechnicalConnection relation,
        BusinessApplicationConnector target, string applicationName, Guid connectorId, string connectorName,
        IReadOnlyList<ApplicationConnectorAccountRecipientTechnicalAccessItem> access, bool calculationAvailable,
        DateTimeOffset? lastObserved, string connectorConfiguration, RecipientPresentationReadContext read, CancellationToken ct)
    {
        var blockers = read.Tasks.Count(x => x.RecipientId == link.Id || x.AccountId == account.Id && x.ConnectorId == target.ConnectorId
            && (x.ApplicationId == target.BusinessApplicationId || x.ApplicationId == null));
        var otherOperations = await HasOtherRecipientBlockingOperationsAsync(link, account, relation, target, null, ct);
        bool? future = calculationAvailable ? false : null;
        if (calculationAvailable && !access.Any(x => x.Expected))
            foreach (var calculation in read.Future)
            {
                if (calculation is null) { future = null; continue; }
                if (await HasExpectedRecipientAccessAsync(calculation, target.BusinessApplicationId, account.TechnicalPlatformId,
                    target.ConnectorId, account.Id, ct)) { future = true; break; }
            }
        var policy = AccountRecipientRetentionPolicy.Resolve(AccountRecipientRetentionPolicy.ReadConnectorMode(connectorConfiguration), read.Defaults);
        var recorded = await ResolveRecordedRecipientAccessAsync(link, account, target.BusinessApplicationId, target.ConnectorId, ct);
        var proof = recorded is null ? null : await ReadCurrentRecipientAbsenceEvidenceAsync(link, account, relation, target, recorded, ct);
        var recordedCount = recorded is null ? (int?)null : recorded.RoleIds.Length + recorded.PermissionIds.Length;
        var unresolved = await _db.DetectedTechnicalAccesses.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.AccountId == account.Id && x.ConnectorRun!.ConnectorId == target.ConnectorId && !x.ConnectorRun.DryRun
            && (x.BusinessApplicationId == null || x.BusinessApplicationId == target.BusinessApplicationId)
            && x.TechnicalRoleId == null && x.TechnicalPermissionId == null, ct);
        var present = access.Count(x => x.Observed);
        var coverage = unresolved ? "Partial" : present > 0 ? "Presence"
            : recordedCount is > 0 && proof?.Count == recordedCount ? "VerifiedRegisteredAbsence"
            : recordedCount == 0 ? "NoRecordedAccess" : lastObserved.HasValue ? "Partial" : "NotObserved";
        if (relation.ResolutionStatus is not (AccountTechnicalConnectionResolutionStatuses.Verified or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
            || string.IsNullOrWhiteSpace(relation.ExternalAccountId)) coverage = "Partial";
        if (relation.LastOperationStatus == "Failed") coverage = "Error";
        var expectedCount = calculationAvailable ? access.Count(x => x.Expected) : (int?)null;
        var group = expectedCount > 0 ? "Expected" : expectedCount == 0 && present > 0 ? "ObservedOnly" : "Pending";
        var reason = !calculationAvailable ? "El cálculo del acceso esperado no está disponible."
            : expectedCount > 0 ? "La Cuenta tiene acceso esperado según el modelo vigente."
            : coverage == "Error" ? "La última consulta falló; no se acredita ausencia ni observación actual completa."
            : present > 0 ? "Hay acceso detectado sin acceso esperado; revisar su remediación."
            : future == true ? "Preparado para una asignación futura."
            : future is null ? "No se pudo comprobar la necesidad futura; se conserva el vínculo."
            : blockers > 0 ? "Hay trabajos pendientes o fallidos que necesitan el vínculo."
            : otherOperations ? "Otra operación del modelo o una lectura del Conector todavía necesita el vínculo."
            : !policy.IsValid ? policy.Error!
            : coverage == "VerifiedRegisteredAbsence" ? "Se verificó ausencia de los destinos registrados; no acredita un inventario externo completo."
            : coverage == "NoRecordedAccess" ? "No hay accesos registrados; no se afirma una consulta externa ni ausencia física."
            : "Falta verificar los accesos registrados y su cobertura.";
        if (group == "Pending" && future == false && blockers == 0 && !otherOperations && coverage == "VerifiedRegisteredAbsence"
            && policy.EffectiveMode == AccountRecipientRetentionPolicy.Keep)
        {
            group = "Retained";
            reason = "Se conserva la Cuenta elegida como receptora; no representa acceso vigente. Ausencia verificada sólo de destinos registrados.";
        }
        else if (group == "Pending" && coverage == "VerifiedRegisteredAbsence" && future == false && blockers == 0 && !otherOperations && policy.CanRetire)
            reason = "Sin acceso esperado y con ausencia registrada verificada; pendiente de revisión del vínculo.";
        var applicationId = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == target.BusinessApplicationId).Select(x => x.PublicId).SingleAsync(ct);
        var observedKnown = present > 0 || coverage == "VerifiedRegisteredAbsence";
        return new(account.PublicId, applicationId, applicationName, connectorId, connectorName, true, group,
            calculationAvailable ? access.Count(x => x.Expected && x.AccessType == "TechnicalRole") : null,
            calculationAvailable ? access.Count(x => x.Expected && x.AccessType == "TechnicalPermission") : null,
            observedKnown ? access.Count(x => x.Observed && x.AccessType == "TechnicalRole") : null,
            observedKnown ? access.Count(x => x.Observed && x.AccessType == "TechnicalPermission") : null,
            coverage, lastObserved, future, blockers, policy, reason, access)
            { AccountName = account.Username, HasOtherBlockingOperations = otherOperations };
    }

    private sealed record ObservedAssociationRow(long AccountId, Guid AccountPublicId, long ApplicationId,
        Guid ApplicationPublicId, string ApplicationName, long ConnectorId, Guid ConnectorPublicId,
        string ConnectorName, string AccessType, Guid AccessId, string Code, string Name, DateTimeOffset? ObservedAt, long AccessInternalId, string AccountName, long PlatformId);

    private async Task<IReadOnlyList<RecipientAssociationPresentation>> ReadObservedAssociationsWithoutRecipientAsync(
        long personId, IReadOnlyList<ApplicationConnectorAccountRecipientAccessItem> selected,
        EffectiveAccessCalculation? calculation, CancellationToken ct)
    {
        // Evidencia catalogada por Cuenta/Conector. Nunca fabricar una selección editable.
        var roles = await (from observation in _db.AccountTechnicalRoleAssignments.AsNoTracking()
            join role in _db.TechnicalRoles.AsNoTracking() on observation.TechnicalRoleId equals role.Id
            join account in _db.Accounts.AsNoTracking() on observation.AccountId equals account.Id
            join connector in _db.Connectors.AsNoTracking() on role.ConnectorId equals connector.Id
            join application in _db.BusinessApplications.AsNoTracking() on role.BusinessApplicationId equals application.Id
            where account.PersonId == personId && observation.ObservedState == TechnicalAccessAssignmentStates.Present
                && role.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement
                && account.TechnicalPlatformId == connector.TechnicalConnection.TechnicalPlatformId
            select new ObservedAssociationRow(account.Id, account.PublicId, application.Id, application.PublicId,
                application.Name, connector.Id, connector.PublicId, connector.Name, "TechnicalRole", role.PublicId,
                role.Code, role.Name, observation.LastObservedAt, role.Id, account.Username, account.TechnicalPlatformId)).ToArrayAsync(ct);
        var permissions = await (from observation in _db.AccountTechnicalPermissionAssignments.AsNoTracking()
            join permission in _db.TechnicalPermissions.AsNoTracking() on observation.TechnicalPermissionId equals permission.Id
            join account in _db.Accounts.AsNoTracking() on observation.AccountId equals account.Id
            join connector in _db.Connectors.AsNoTracking() on permission.ConnectorId equals connector.Id
            join application in _db.BusinessApplications.AsNoTracking() on permission.BusinessApplicationId equals application.Id
            where account.PersonId == personId && observation.ObservedState == TechnicalAccessAssignmentStates.Present
                && account.TechnicalPlatformId == connector.TechnicalConnection.TechnicalPlatformId
            select new ObservedAssociationRow(account.Id, account.PublicId, application.Id, application.PublicId,
                application.Name, connector.Id, connector.PublicId, connector.Name, "TechnicalPermission", permission.PublicId,
                permission.Code, permission.Name, observation.LastObservedAt, permission.Id, account.Username, account.TechnicalPlatformId)).ToArrayAsync(ct);
        var keys = selected.Select(x => (x.AccountId, x.BusinessApplicationId, x.ConnectorId)).ToHashSet();
        var result = new List<RecipientAssociationPresentation>();
        foreach (var group in roles.Concat(permissions).GroupBy(x => (x.AccountPublicId, x.ApplicationPublicId, x.ConnectorPublicId)))
        {
            if (keys.Contains(group.Key)) continue;
            var first = group.First();
            var expected = calculation is null ? new ExpectedPhysicalAccessPlan(new Dictionary<long, ExpectedPhysicalTarget>(), new Dictionary<long, ExpectedPhysicalTarget>())
                : await ResolveExpectedPhysicalAccessForConnectorAsync(calculation, first.ApplicationId, first.PlatformId,
                    first.ConnectorId, first.AccountId, TechnicalPermissionOperationTypes.Grant, ct);
            var access = await BuildPhysicalAccessItemsAsync(expected,
                group.Where(x => x.AccessType == "TechnicalRole").Select(x => x.AccessInternalId).ToArray(),
                group.Where(x => x.AccessType == "TechnicalPermission").Select(x => x.AccessInternalId).ToArray(),
                [], [], first.ApplicationId, first.PlatformId, ct);
            if (calculation is null)
                access = access.Select(item => item with { Classification = EffectiveAccessClassifications.Unknown }).ToArray();
            result.Add(new(first.AccountPublicId, first.ApplicationPublicId, first.ApplicationName,
                first.ConnectorPublicId, first.ConnectorName, false, calculation is null ? "Pending" : expected.HasTargets ? "Expected" : "ObservedOnly",
                calculation is not null ? expected.Roles.Count : null, calculation is not null ? expected.Permissions.Count : null,
                group.Count(x => x.AccessType == "TechnicalRole"), group.Count(x => x.AccessType == "TechnicalPermission"),
                "Presence", group.Max(x => x.ObservedAt), null, 0,
                await RecipientRetentionPolicyResolver.ReadAsync(_db, first.ConnectorId, ct),
                "Acceso detectado sin selección receptora. La observación no concede autorización ni crea un vínculo.", access)
                { AccountName = first.AccountName });
        }
        return result;
    }
}
