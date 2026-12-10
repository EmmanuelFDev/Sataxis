using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    // Punto único para el cierre por fin de necesidad. Una política futura podrá
    // conservar la selección aquí, sin duplicar las comprobaciones de seguridad.
    internal async Task<bool> TryCloseUnusedRecipientAsync(long recipientId,
        CancellationToken cancellationToken = default, long? reconciledOriginId = null, long? reviewOriginId = null)
    {
        return await SataxisEfTransaction.ExecuteAsync<bool>(_db, async (CancellationToken ct) =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var connectionId = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.Id == recipientId)
                .Select(x => (long?)x.AccountTechnicalConnectionId).SingleOrDefaultAsync(ct);
            if (!connectionId.HasValue) return false;
            var resource = AccessRemediationQueueResources.ForConnection(connectionId.Value);
            await ExecutionQueueModelRegistration.ReserveDeclaredResourcesAsync(_db,
                [new(resource.ResourceKey, resource.SafeDescription)], ct);

            var link = await _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
                .SingleAsync(x => x.Id == recipientId, ct);
            await _db.Entry(link).ReloadAsync(ct);
            if (link.IsDeleted || link.Status == RecipientRetirementSnapshot.Retiring
                || link.RetirementSnapshotJson != "{}") return false;
            var relation = await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == link.AccountTechnicalConnectionId, ct);
            var target = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == link.BusinessApplicationConnectorId, ct);
            if (relation is null || target is null || relation.ConnectorId != target.ConnectorId
                || relation.ResolutionStatus is not (AccountTechnicalConnectionResolutionStatuses.Verified
                    or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
                || string.IsNullOrWhiteSpace(relation.ExternalAccountId)) return false;
            var account = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == relation.AccountId && x.PersonId == link.PersonId, ct);
            if (account is null) return false;
            if (!(await RecipientRetentionPolicyResolver.ReadAsync(_db, target.ConnectorId, ct)).CanRetire) return false;
            var reviewOrigin = reviewOriginId.HasValue
                ? await AccountRecipientRetentionReviewService.AuthorizedOriginAsync(_db, reviewOriginId.Value, recipientId, target.ConnectorId, ct)
                : await FindRecipientRetentionReviewOriginAsync(recipientId, target.ConnectorId, ct);
            if (reviewOriginId.HasValue && reviewOrigin is null) return false;

            // Leer el esperado dentro de la transacción, nunca el snapshot de una
            // pantalla ni una colección vacía usada como fallback de un error.
            var now = DateTimeOffset.UtcNow;
            if (await NeedsRecipientAtAsync(link.PersonId, account, target, now, ct)
                || await HasFutureRecipientNeedAsync(link.PersonId, account, target, now, ct)) return false;

            var terminal = new[] { AccessRemediationStatuses.Verified, AccessRemediationStatuses.Rejected,
                AccessRemediationStatuses.Cancelled, AccessRemediationStatuses.Closed };
            if (await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                && (x.ApplicationConnectorAccountRecipientId == link.Id
                    || x.AccountId == account.Id && x.ConnectorId == target.ConnectorId
                        && (x.BusinessApplicationId == target.BusinessApplicationId || x.BusinessApplicationId == null))
                && !terminal.Contains(x.Status), ct)) return false;

            if (await HasOtherRecipientBlockingOperationsAsync(link, account, relation, target, reconciledOriginId, ct)) return false;

            var recorded = await ResolveRecordedRecipientAccessAsync(link, account, target.BusinessApplicationId, target.ConnectorId, ct);
            // Una selección preparada sin historial de acceso no se retira por
            // completar una operación ajena. Los efectos inciertos bloquean el cierre.
            if (recorded is null || recorded.RoleIds.Length + recorded.PermissionIds.Length == 0 && reviewOrigin is null) return false;
            var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(x => recorded.RoleIds.Contains(x.Id) && x.BusinessApplicationId == target.BusinessApplicationId && x.ConnectorId == target.ConnectorId
                    && x.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement)
                .Select(x => new { x.Id, x.TechnicalAccessResourceId }).ToArrayAsync(ct);
            var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => recorded.PermissionIds.Contains(x.Id) && x.BusinessApplicationId == target.BusinessApplicationId && x.ConnectorId == target.ConnectorId)
                .Select(x => new { x.Id, ResourceId = x.TechnicalAccessResourceId }).ToArrayAsync(ct);
            // Si un destino registrado desapareció o cambió de autoridad, falta
            // cobertura: no se interpreta como ausencia.
            if (roles.Length != recorded.RoleIds.Length || permissions.Length != recorded.PermissionIds.Length) return false;
            var roleIds = roles.Select(x => x.Id).ToArray();
            var permissionIds = permissions.Select(x => x.Id).ToArray();
            var roleStates = await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.AccountId == account.Id && roleIds.Contains(x.TechnicalRoleId))
                .ToDictionaryAsync(x => x.TechnicalRoleId, ct);
            var permissionStates = await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.AccountId == account.Id && permissionIds.Contains(x.TechnicalPermissionId))
                .ToDictionaryAsync(x => x.TechnicalPermissionId, ct);
            // Un acceso presente impide cerrar; los estados desconocidos requieren
            // consulta física, nunca se interpretan como ausencia.
            if (roleStates.Values.Any(x => x.ObservedState == TechnicalAccessAssignmentStates.Present)
                || permissionStates.Values.Any(x => x.ObservedState == TechnicalAccessAssignmentStates.Present)) return false;

            // Un acceso no catalogado conocido no desaparece por consultar sólo
            // los destinos del catálogo. Hace falta resolver esa cobertura.
            if (await _db.DetectedTechnicalAccesses.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                && x.AccountId == account.Id && x.ConnectorRun!.ConnectorId == target.ConnectorId
                && !x.ConnectorRun.DryRun
                && (x.BusinessApplicationId == null || x.BusinessApplicationId == target.BusinessApplicationId)
                && x.TechnicalRoleId == null && x.TechnicalPermissionId == null, ct)) return false;

            var resourceIds = roles.Select(x => x.TechnicalAccessResourceId).OfType<long>()
                .Concat(permissions.Select(x => x.ResourceId)).Distinct().ToArray();
            var resources = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
                .Where(x => resourceIds.Contains(x.Id) && x.TechnicalConnectionId == relation.TechnicalConnectionId)
                .ToDictionaryAsync(x => x.Id, ct);
            var verifiedAbsences = await ReadCurrentRecipientAbsenceEvidenceAsync(link, account, relation, target, recorded, ct);
            var connector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                .Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == target.ConnectorId, ct);
            var proofIds = new List<long>();
            var rolesToQuery = new List<long>();
            var permissionsToQuery = new List<long>();
            foreach (var role in roles)
            {
                if (!role.TechnicalAccessResourceId.HasValue
                    || !resources.TryGetValue(role.TechnicalAccessResourceId.Value, out var definition)) return false;
                if (!verifiedAbsences.TryGetValue((role.Id, null), out var proofId)) rolesToQuery.Add(role.Id);
                else proofIds.Add(proofId);
            }
            foreach (var permission in permissions)
            {
                if (!resources.TryGetValue(permission.ResourceId, out var definition)) return false;
                if (!verifiedAbsences.TryGetValue((null, permission.Id), out var proofId)) permissionsToQuery.Add(permission.Id);
                else proofIds.Add(proofId);
            }

            if (rolesToQuery.Count + permissionsToQuery.Count > 0)
            {
                await QueueRecipientClosureVerificationAsync(link, account, target, relation, connector, resources,
                    rolesToQuery, permissionsToQuery, ct, reviewOrigin?.Id);
                return false;
            }

            link.Status = "Inactive";
            link.IsDeleted = true;
            link.DeletedAt = now;
            // Sin snapshot de retiro manual: una necesidad posterior puede volver
            // a seleccionar esta Cuenta conforme a la política vigente.
            await _db.SaveChangesAsync(ct);
            await _audit.WriteAsync("ApplicationConnectorAccountRecipientRetired", nameof(ApplicationConnectorAccountRecipient),
                account.PublicId, newValues: new { recipientId = link.Id, personId = link.PersonId,
                    accountId = account.PublicId, applicationConnectorId = target.Id,
                    accountTechnicalConnectionId = relation.Id, reason = "NeedEnded", evidenceIds = proofIds,
                    reviewEntryId = reviewOrigin is null ? (Guid?)null : AccountRecipientRetentionReviewService.EntryId(reviewOrigin.PublicId, link.Id), reviewRequestId = reviewOrigin?.PublicId },
                cancellationToken: ct, module: "IAM", category: "Gobierno de accesos",
                message: "Vínculo retirado al terminar la necesidad, con ausencia verificada de los destinos técnicos y sin operaciones ni asignaciones futuras.");
            return true;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<bool> NeedsRecipientAtAsync(long personId, Account account,
        BusinessApplicationConnector target, DateTimeOffset at, CancellationToken ct)
    {
        var calculation = await _effectiveAccess.CalculateAsync(personId, at, ct);
        // La falta de cálculo no es esperado vacío.
        return calculation is null || await HasExpectedRecipientAccessAsync(calculation, target.BusinessApplicationId,
            account.TechnicalPlatformId, target.ConnectorId, account.Id, ct);
    }

    private async Task<bool> HasFutureRecipientNeedAsync(long personId, Account account,
        BusinessApplicationConnector target, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var at in await ReadFutureRecipientNeedDatesAsync(personId, [account.Id], now, ct))
            if (await NeedsRecipientAtAsync(personId, account, target, at, ct)) return true;
        return false;
    }

    private async Task<IReadOnlyList<DateTimeOffset>> ReadFutureRecipientNeedDatesAsync(long personId,
        long[] accountIds, DateTimeOffset now, CancellationToken ct)
    {
        var formal = _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId == personId && (!x.ValidTo.HasValue || x.ValidTo > now));
        var dates = await formal.Where(x => x.ValidFrom > now).Select(x => x.ValidFrom).ToListAsync(ct);
        dates.AddRange(await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId == personId && x.ValidFrom > now)
            .Select(x => x.ValidFrom!.Value).ToArrayAsync(ct));
        dates.AddRange(await _db.OrganizationUnitPositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ValidFrom > now && formal.Any(a => a.OrganizationUnitPositionId == x.OrganizationUnitPositionId))
            .Select(x => x.ValidFrom!.Value).ToArrayAsync(ct));
        var agile = await _db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId == personId && (!x.EndDate.HasValue || x.EndDate > now)).ToArrayAsync(ct);
        dates.AddRange(agile.Where(x => x.StartDate > now).Select(x => x.StartDate!.Value));
        var agileRoleIds = agile.Select(x => x.AgileRoleId).Distinct().ToArray();
        dates.AddRange(await _db.AgileRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && agileRoleIds.Contains(x.Id) && x.ValidFrom > now)
            .Select(x => x.ValidFrom!.Value).ToArrayAsync(ct));
        dates.AddRange(await _db.AgileStructureRoleConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && agileRoleIds.Contains(x.AgileRoleId) && x.ValidFrom > now)
            .Select(x => x.ValidFrom!.Value).ToArrayAsync(ct));
        var squadIds = agile.Select(x => x.SquadId).OfType<long>().ToArray();
        var tribeIds = agile.Select(x => x.TribeId).OfType<long>()
            .Concat(await _db.AgileSquads.IgnoreQueryFilters().Where(x => squadIds.Contains(x.Id)).Select(x => x.TribeId).ToArrayAsync(ct)).ToArray();
        dates.AddRange(await _db.AgileSquads.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && squadIds.Contains(x.Id) && x.StartDate > now).Select(x => x.StartDate!.Value).ToArrayAsync(ct));
        dates.AddRange(await _db.AgileTribes.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && tribeIds.Contains(x.Id) && x.StartDate > now).Select(x => x.StartDate!.Value).ToArrayAsync(ct));
        dates.AddRange(await _db.AccountTechnicalRoleAssignmentSources.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ClosedAt == null && x.ValidFrom > now
                && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                && accountIds.Contains(x.AccountTechnicalRoleAssignment!.AccountId)).Select(x => x.ValidFrom).ToArrayAsync(ct));
        dates.AddRange(await _db.AccountTechnicalPermissionAssignmentSources.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ClosedAt == null && x.ValidFrom > now
                && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                && accountIds.Contains(x.AccountTechnicalPermissionAssignment!.AccountId)).Select(x => x.ValidFrom).ToArrayAsync(ct));
        return dates.Distinct().Order().ToArray();
    }

    private static bool ConfirmsRecipientAccessAbsence(PlatformAccessChangeEvidence? evidence,
        AccountTechnicalConnection relation, TechnicalAccessResource resource, DateTimeOffset observedAt)
    {
        if (evidence is null || !evidence.FinishedAt.HasValue || evidence.StartedAt > observedAt
            || evidence.Operation is not (TechnicalPermissionOperationTypes.Query or TechnicalPermissionOperationTypes.Revoke)
            || !string.IsNullOrWhiteSpace(evidence.Error)) return false;
        try
        {
            using var verification = JsonDocument.Parse(evidence.VerificationJson);
            using var result = JsonDocument.Parse(evidence.ResultJson);
            using var request = JsonDocument.Parse(evidence.RequestJson);
            if (!verification.RootElement.GetProperty("Verified").GetBoolean()) return false;
            var identity = request.RootElement.GetProperty("account");
            if (identity.GetProperty("externalAccountId").GetString() != relation.ExternalAccountId
                || (identity.GetProperty("externalAccountIdType").GetString() ?? "") != (relation.ExternalAccountIdType ?? "")
                || (identity.GetProperty("externalAccountScope").GetString() ?? "") != (relation.ExternalScope ?? "")) return false;
            var definition = request.RootElement.GetProperty("technicalAccessResource");
            bool Same(string name, string? current) => (definition.GetProperty(name).GetString() ?? "") == (current ?? "");
            if (definition.GetProperty("id").GetInt64() != resource.Id
                || !Same("externalReference", resource.ExternalReference) || !Same("externalReferenceType", resource.ExternalReferenceType)
                || !Same("externalScope", resource.ExternalScope) || !Same("resourcePath", resource.ResourcePath)
                || !Same("resolvedExternalReference", resource.ResolvedExternalReference)
                || !Same("resolvedExternalReferenceType", resource.ResolvedExternalReferenceType)
                || !Same("resolvedResourcePath", resource.ResolvedResourcePath)) return false;
            var output = result.RootElement.GetProperty("StructuredOutputJson").GetString() ?? "";
            if (evidence.Operation == TechnicalPermissionOperationTypes.Query
                && !result.RootElement.GetProperty("Executed").GetBoolean()
                && !(result.RootElement.TryGetProperty("ObservationPerformed", out var performed) && performed.GetBoolean())) return false;
            if (AccessImpactService.TryReadObservedPermissionState(output, out var present, out _)) return !present;
            return evidence.Operation == TechnicalPermissionOperationTypes.Revoke
                && result.RootElement.GetProperty("Executed").GetBoolean();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return false;
        }
    }
}
