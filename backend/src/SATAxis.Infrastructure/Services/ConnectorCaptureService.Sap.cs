using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ConnectorCaptureService
{
    private async Task<CaptureResult> CaptureSapRolesAsync(Connector connector, ConnectorRun run,
        IReadOnlyDictionary<string, string> configuration, IReadOnlySet<long>? scopedAccountIds, CancellationToken ct)
    {
        if (_db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("La lectura RFC SAP debe ejecutarse fuera de una transacción de negocio.");
        var settings = SapRoleClient.CreateSettings(configuration); settings.Password = "";
        var definition = ConnectorAccountIdentification.From(connector, 0);
        var links = await _db.AccountTechnicalConnections.AsNoTracking().Include(x => x.Account)
            .Where(x => x.ConnectorId == connector.Id && x.TechnicalConnectionId == connector.TechnicalConnectionId
                && x.Account != null && !x.Account.IsDeleted
                && x.Account.TechnicalPlatformId == connector.TechnicalConnection.TechnicalPlatformId
                && (scopedAccountIds == null || scopedAccountIds.Contains(x.AccountId))).ToArrayAsync(ct);
        var startedAt = DateTimeOffset.UtcNow;
        var today = DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        string[]? inventoryNames = null;
        string[]? catalogNames = null;
        string[]? compositeNames = null;
        SapRoleComposition[]? compositions = null;
        if (scopedAccountIds is null)
        {
            var inventory = await _sapRoles.ReadAccountInventoryAsync(configuration, ct);
            if (!inventory.Success || !inventory.AccountInventoryComplete)
                throw new InvalidOperationException("No se pudo enumerar el inventario SAP. " + inventory.Message);
            inventoryNames = inventory.AccountNames!;
            var catalog = await _sapRoles.ReadRoleCatalogAsync(configuration, ct);
            if (!catalog.Success || !catalog.RoleCatalogComplete)
                throw new InvalidOperationException("No se pudo leer el catálogo de roles SAP. " + catalog.Message);
            catalogNames = catalog.RoleNames!;
            compositeNames = catalog.CompositeRoleNames!;
            compositions = catalog.RoleCompositions!;
        }
        var duplicates = links.GroupBy(x => x.Account!.Username.Trim().ToUpperInvariant(), StringComparer.Ordinal)
            .Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        var reads = new List<SapCapturedAccount>();
        var inventorySet = inventoryNames?.ToHashSet(StringComparer.Ordinal);
        var verifiedLinks = new Dictionary<string, AccountTechnicalConnection>(StringComparer.Ordinal);
        foreach (var link in links)
        {
            ct.ThrowIfCancellationRequested();
            var name = link.Account!.Username.Trim().ToUpperInvariant();
            if (!SapAccountInventoryValidation.IsValidName(name) || duplicates.Contains(name)
                || link.ResolutionStatus is not (AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified or AccountTechnicalConnectionResolutionStatuses.Verified)
                || link.ExternalAccountIdType != "SapClientUserName" || link.ExternalAccountId != settings.Client + ":" + name
                || link.ExternalScope != definition.ExternalAccountScope
                || inventorySet is not null && !inventorySet.Contains(name)) continue;
            verifiedLinks.Add(name, link);
        }
        var catalogSet = catalogNames?.ToHashSet(StringComparer.Ordinal);
        var compositionConsistent = catalogNames is not null
            && SapRoleCatalogValidation.IsConsistentComposition(catalogNames, compositeNames, compositions);
        var namesToRead = inventoryNames ?? verifiedLinks.Keys.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var rowsRead = (catalogNames?.Length ?? 0) + (compositeNames?.Length ?? 0) + (compositions?.Length ?? 0) + namesToRead.Length;
        if (rowsRead > MaximumCaptureRows)
            throw new InvalidOperationException("El inventario SAP supera el límite conjunto de filas. No se publica evidencia parcial.");
        foreach (var name in namesToRead)
        {
            ct.ThrowIfCancellationRequested();
            var result = await _sapRoles.ReadUserRoleInventoryAsync(configuration, name, ct);
            if (!SapRoleInventoryReadValidation.IsCompleteRead(result, name))
                throw new InvalidOperationException("No se obtuvo una lectura completa de roles SAP. " + result.Message);
            if (catalogSet is not null && result.Roles.Any(role => !catalogSet.Contains(role.RoleName)))
                throw new InvalidOperationException("Un rol asignado no está en el catálogo SAP leído. El origen pudo cambiar durante la captura; no se publica evidencia parcial.");
            verifiedLinks.TryGetValue(name, out var link);
            reads.Add(new(link, result));
            rowsRead += result.Roles.Length + result.AssignmentOrigins!.Length;
            if (rowsRead > MaximumCaptureRows)
                throw new InvalidOperationException("La captura SAP supera el límite de filas. No se publica evidencia parcial.");
        }
        // SAP puede guardar como directo un hijo cuya vigencia coincide con el padre.
        // Sin catálogo, la ausencia de filas C no demuestra que no exista herencia.
        if (catalogNames is null && reads.Any(read => read.Result.Roles.Length > 0))
        {
            var catalog = await _sapRoles.ReadRoleCatalogAsync(configuration, ct);
            if (!catalog.Success || !catalog.RoleCatalogComplete)
                throw new InvalidOperationException("No se pudo leer la composición de los roles SAP observados. " + catalog.Message);
            catalogNames = catalog.RoleNames!; compositeNames = catalog.CompositeRoleNames!; compositions = catalog.RoleCompositions!;
            compositionConsistent = SapRoleCatalogValidation.IsConsistentComposition(catalogNames, compositeNames, compositions);
            rowsRead += catalogNames.Length + compositeNames.Length + compositions.Length;
        }
        for (var index = 0; index < reads.Count; index++)
        {
            var read = reads[index];
            var resolution = SapRoleInheritanceResolver.Resolve(read.Result.Roles, read.Result.AssignmentOrigins,
                catalogNames, compositeNames, compositions, out var inheritance, out var fingerprint);
            reads[index] = read with { CompositionResolution = resolution, Inheritance = inheritance, CompositionFingerprint = fingerprint };
            rowsRead += inheritance.Length;
        }
        if (rowsRead > MaximumCaptureRows)
            throw new InvalidOperationException("La captura y su procedencia SAP superan el límite conjunto de filas. No se publica evidencia parcial.");
        // Las lecturas terminaron antes de abrir la transacción. No hay callbacks ni consultas a la cola aquí.
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var completeIds = new HashSet<long>();
        var warnings = new List<CaptureWarning>();
        var source = $"Connector:{connector.Code}";
        var normalized = 0;
        var accessCount = 0;
        var unknown = reads.Count(x => x.Link is null);
        var missing = (scopedAccountIds?.Count ?? links.Length) - verifiedLinks.Count;
        await SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            keys.Clear(); completeIds.Clear(); warnings.Clear(); normalized = 0; accessCount = 0;
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
            var currentConnector = await _db.Connectors.AsNoTracking().Include(x => x.TechnicalConnection)
                .SingleAsync(x => x.Id == connector.Id, token);
            if (ConnectorAccountIdentification.From(currentConnector, 0).ExternalAccountScope != definition.ExternalAccountScope
                || currentConnector.TechnicalConnectionId != connector.TechnicalConnectionId
                || Fingerprint(currentConnector.OperationalConfigurationJson) != run.OperationalConfigurationFingerprint
                || await BuildConnectionFingerprintAsync(currentConnector.TechnicalConnectionId, token) != run.ConnectionConfigurationFingerprint)
                throw new InvalidOperationException("Cambió el origen SAP durante la captura. No se publicará la evidencia.");
            foreach (var read in reads)
            {
                if (read.Link is null) continue;
                var current = await _db.AccountTechnicalConnections.AsNoTracking().Include(x => x.Account)
                    .SingleOrDefaultAsync(x => x.Id == read.Link.Id, token);
                if (current?.Account is null || !current.RowVersion.SequenceEqual(read.Link.RowVersion)
                    || !current.Account.RowVersion.SequenceEqual(read.Link.Account!.RowVersion)
                    || current.Account.IsDeleted || current.Account.IdentityRevision != read.Link.Account!.IdentityRevision
                    || current.Account.Username != read.Link.Account.Username || current.Account.PersonId != read.Link.Account.PersonId)
                    throw new InvalidOperationException("Cambió la identidad o titularidad de una Cuenta durante la lectura SAP. No se publicará la evidencia.");
            }
            var applicationIds = await _db.BusinessApplicationConnectors.Where(x => x.ConnectorId == connector.Id)
                .Select(x => x.BusinessApplicationId).ToArrayAsync(token);
            var roles = await _db.TechnicalRoles.AsNoTracking().Where(x => x.ConnectorId == connector.Id
                && x.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement).ToArrayAsync(token);
            var permissions = await _db.TechnicalPermissions.AsNoTracking().Where(x => x.ConnectorId == connector.Id).ToArrayAsync(token);
            var resources = await _db.TechnicalAccessResources.AsNoTracking()
                .Where(x => x.TechnicalConnectionId == connector.TechnicalConnectionId).ToArrayAsync(token);
            bool ValidResource(long? resourceId, long? applicationId, Guid? mechanismId, string action)
            {
                var resource = resources.SingleOrDefault(x => x.Id == resourceId);
                return resource is not null && applicationId.HasValue && applicationIds.Contains(applicationId.Value)
                    && (!resource.BusinessApplicationId.HasValue || resource.BusinessApplicationId == applicationId)
                    && resource.ResourceType == TechnicalAccessResourceTypes.PlatformRole
                    && resource.ExternalReferenceType == "SapRole" && !string.IsNullOrWhiteSpace(resource.ExternalReference)
                    && resource.ExternalReference == resource.ExternalReference.Trim() && resource.ExternalReference == resource.ExternalReference.ToUpperInvariant()
                    && resource.ExternalReference.Length <= 30 && !resource.ExternalReference.Any(char.IsControl)
                    && action == "SapRoleProfile" && ConnectorAccessMechanisms.Resolve(connector, mechanismId, action)?.Kind == "SapRoleProfile";
            }
            if (roles.Any(x => !ValidResource(x.TechnicalAccessResourceId, x.BusinessApplicationId, x.AccessMechanismId, x.Action))
                || permissions.Any(x => !ValidResource(x.TechnicalAccessResourceId, x.BusinessApplicationId, x.AccessMechanismId, x.Action)))
                throw new InvalidOperationException("El catálogo SAP tiene destinos o mecanismos incompatibles. No permite acreditar cobertura de roles.");
            var unmapped = 0;
            var ambiguous = 0;
            var unsupported = 0;
            var masterDataWarnings = reads.Count(x => x.Result.Returns.Any(message => message.Type == "W"));
            foreach (var read in reads)
            {
                var account = read.Link?.Account;
                var result = read.Result;
                var evidence = JsonSerializer.Serialize(new { client = settings.Client, accountName = result.AccountName,
                    identityKind = "NaturalKey", accountRecreationDetected = false, rolesRead = true, evaluationDate = today,
                    result.Roles, result.AssignmentOrigins, result.Returns,
                    read.CompositionResolution, read.CompositionFingerprint, read.Inheritance });
                _db.DetectedAccounts.Add(new DetectedAccount { ConnectorRunId = run.Id, AccountId = account?.Id,
                    PersonId = account?.PersonId, ExternalId = settings.Client + ":" + result.AccountName, Username = result.AccountName,
                    Domain = account?.Domain ?? "", Status = "Unknown", IsPrivileged = account?.IsPrivileged ?? false, RawJson = evidence });
                normalized++;
                var complete = read.CompositionResolution is "NotRequired" or "Resolved";
                if (!complete) unsupported++;
                foreach (var group in result.Roles.GroupBy(x => x.RoleName, StringComparer.Ordinal))
                {
                    var origins = result.AssignmentOrigins!.Where(x => x.RoleName == group.Key).ToArray();
                    if (group.Key != group.Key.ToUpperInvariant() || group.Any(x => x.ValidFrom == "00000000" || x.ValidTo == "00000000"))
                    { unsupported++; complete = false; continue; }
                    var inheritedFrom = read.Inheritance.Where(row => row.RoleName == group.Key).ToArray();
                    var indirect = inheritedFrom.Length > 0 || group.Any(x => x.OriginFlag != "")
                        || origins.Any(x => x.OrganizationFlag != "" || x.CompositeFlag != "" || x.ExcludedFlag != "");
                    if (indirect && read.CompositionResolution != "Resolved") { unsupported++; complete = false; }
                    if (!group.Any(x => string.CompareOrdinal(x.ValidFrom, today) <= 0 && string.CompareOrdinal(x.ValidTo, today) >= 0)) continue;
                    var directPresent = group.Any(x => x.OriginFlag == ""
                        && string.CompareOrdinal(x.ValidFrom, today) <= 0 && string.CompareOrdinal(x.ValidTo, today) >= 0);
                    var roleEvidence = JsonSerializer.Serialize(new { client = settings.Client, accountName = result.AccountName,
                        externalAccountId = settings.Client + ":" + result.AccountName, evaluationDate = today,
                        periods = group.ToArray(), assignmentOrigins = origins,
                        compositionResolution = read.CompositionResolution, compositionFingerprint = read.CompositionFingerprint,
                        inheritedFrom,
                        directAssignmentOnly = !indirect, directAssignmentPresent = directPresent });
                    var observedSource = indirect
                        ? directPresent && read.CompositionResolution == "Resolved"
                            ? "SapRoleMixedAssignment" : "SapRoleCompositeAssignment"
                        : "SapRole";
                    if (indirect && (read.CompositionResolution != "Resolved" || account is null))
                    {
                        // COL_FLAG acredita procedencia compuesta, pero no identifica por sí solo el padre ni una revocación directa.
                        // HR, exclusiones e indicadores desconocidos quedan sólo en la Cuenta; una mezcla comprobada conserva sus períodos.
                        if (read.CompositionResolution == "Resolved"
                            || origins.All(x => x.CompositeFlag == "X" && x.OrganizationFlag == "" && x.ExcludedFlag == ""))
                        {
                            _db.DetectedTechnicalAccesses.Add(new DetectedTechnicalAccess { ConnectorRunId = run.Id,
                                AccountId = account?.Id, PersonId = account?.PersonId,
                                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId,
                                ExternalTechnicalAccessId = group.Key, TechnicalAccessCode = group.Key, TechnicalAccessName = group.Key,
                                Source = observedSource, RawJson = roleEvidence });
                            normalized++; accessCount++;
                        }
                        continue;
                    }
                    if (account is null)
                    {
                        // La identidad externa queda en evidencia. No adivinar dueño, Cuenta ni Aplicación por un nombre coincidente.
                        _db.DetectedTechnicalAccesses.Add(new DetectedTechnicalAccess { ConnectorRunId = run.Id,
                            TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId,
                            ExternalTechnicalAccessId = group.Key, TechnicalAccessCode = group.Key, TechnicalAccessName = group.Key,
                            Source = "SapRoleUnlinkedAccount", RawJson = roleEvidence });
                        normalized++; accessCount++;
                        continue;
                    }
                    var matchingResources = resources.Where(x => x.ExternalReferenceType == "SapRole" && x.ExternalReference == group.Key).Select(x => x.Id).ToHashSet();
                    var roleMatches = roles.Where(x => x.TechnicalAccessResourceId.HasValue && matchingResources.Contains(x.TechnicalAccessResourceId.Value)).ToArray();
                    var permissionMatches = permissions.Where(x => matchingResources.Contains(x.TechnicalAccessResourceId)).ToArray();
                    if (roleMatches.Length + permissionMatches.Length == 1)
                    {
                        if (roleMatches.Length == 1)
                        {
                            var role = roleMatches[0];
                            if (directPresent) keys.Add($"R|{account.Id}|{role.Id}");
                            AddDetectedTechnicalAccess(run.Id, account, role, observedSource, evidence: roleEvidence, externalAccessId: group.Key);
                        }
                        else
                        {
                            var permission = permissionMatches[0];
                            if (directPresent) keys.Add($"P|{account.Id}|{permission.Id}");
                            AddDetectedTechnicalAccess(run.Id, account, permission, observedSource, evidence: roleEvidence, externalAccessId: group.Key);
                        }
                    }
                    else
                    {
                        var isAmbiguous = roleMatches.Length + permissionMatches.Length > 1;
                        AddUnmappedDetectedTechnicalAccess(run.Id, account, applicationIds.Length == 1 ? applicationIds[0] : null,
                            group.Key, group.Key, group.Key, isAmbiguous ? "SapRoleAmbiguous" : "SapRoleUnmapped", evidence: roleEvidence);
                        if (isAmbiguous) { ambiguous++; complete = false; } else unmapped++;
                    }
                    normalized++; accessCount++;
                }
                if (complete && account is not null) completeIds.Add(account.Id);
            }
            if (unknown > 0 || missing > 0) warnings.Add(new(ConnectorCaptureWarningCodes.UnresolvedAccount,
                $"{missing} Cuenta(s) vinculada(s) sin identidad confirmada y {unknown} Cuenta(s) externas con roles leídos sin vínculo confirmado. Sus accesos no se atribuyen ni acreditan ausencias locales."));
            if (unmapped > 0) warnings.Add(new(ConnectorCaptureWarningCodes.UnmappedAccess, $"{unmapped} rol(es) SAP observados sin correspondencia en el catálogo."));
            if (catalogNames is not null && !compositionConsistent) warnings.Add(new(ConnectorCaptureWarningCodes.SapRoleCompositionInconsistent,
                "La composición PFCG contiene relaciones que no coinciden con los nombres o tipos del catálogo. Se conserva como evidencia sin deducir asignaciones de usuarios."));
            if (masterDataWarnings > 0) warnings.Add(new(ConnectorCaptureWarningCodes.SapUnrelatedMasterDataWarning,
                $"{masterDataWarnings} Cuenta(s) con advertencias 01/069 o 01/076 de dirección o empresa. Se conservan los códigos; no afectan al inventario de roles ni se usan para autorizar escrituras."));
            if (ambiguous > 0) warnings.Add(new(ConnectorCaptureWarningCodes.AmbiguousAccess, $"{ambiguous} rol(es) SAP coinciden con varios destinos; no se atribuyeron."));
            if (unsupported > 0 || missing > 0 || unknown > 0) warnings.Add(new(ConnectorCaptureWarningCodes.IncompleteCoverage,
                "La cobertura SAP es parcial. Las asignaciones indirectas conservan su procedencia cuando pudo resolverse; no se convierten en asignaciones directas. Sólo las Cuentas completas acreditan ausencias."));
            AddSnapshot(run.Id, "SapRoleInventory", new { coverage = completeIds.Count == reads.Count && warnings.Count == 0 ? "Complete" : "Bounded",
                assignmentScope = "Direct",
                capturedAt = DateTimeOffset.UtcNow, evaluationDate = today, accountInventoryComplete = inventoryNames is not null,
                roleCatalogComplete = catalogNames is not null, rolesReadForAllEnumeratedAccounts = inventoryNames is not null,
                roleCatalog = catalogNames is null ? null : new { client = settings.Client, catalogComplete = true,
                    sourceTable = "AGR_DEFINE", sourceField = "AGR_NAME", capturedAt = startedAt, roleNames = catalogNames,
                    includesUnassignedRoles = true, compositionRead = true, compositionConsistent,
                    compositeSourceTable = "AGR_FLAGS", compositionSourceTable = "AGR_AGRS",
                    compositeRoleNames = compositeNames, compositions },
                inventoryNames, scopedAccountIds = scopedAccountIds?.OrderBy(x => x).ToArray(), completeAccountIds = completeIds.OrderBy(x => x).ToArray(),
                missingTargets = missing, unknownAccountCount = unknown, confirmedAbsentAccounts = Array.Empty<object>(),
                assignmentOriginSourceTable = "AGR_USERS",
                accounts = reads.Select(x => new { accountName = x.Result.AccountName, x.Result.Roles, x.Result.AssignmentOrigins, x.Result.Returns,
                    x.CompositionResolution, x.CompositionFingerprint, x.Inheritance }) }, reads.Count);
            await _db.SaveChangesAsync(token);
            return true;
        }, ct, IsolationLevel.Serializable);
        if (_db.Database.IsSqlServer())
        {
            // Nunca retirar observaciones de Cuentas no leídas, incluso en captura general.
            await new ConnectorObservationProjectionWriter(_db, _failureContextOptions).ApplyAsync(
                connector.TechnicalConnection.TechnicalPlatformId, source, run.PublicId, keys, startedAt,
                completeIds.Count > 0 ? completeIds.ToArray() : null, ct);
        }
        else
        {
            foreach (var key in keys)
            {
                var parts = key.Split('|'); var accountId = long.Parse(parts[1]); var accessId = long.Parse(parts[2]);
                if (parts[0] == "R") await UpsertObservedRoleAsync(accountId, accessId, source, startedAt, ct);
                else await UpsertObservedPermissionAsync(accountId, accessId, source, startedAt, ct);
            }
            if (completeIds.Count > 0) await RetireMissingObservedAssignmentsAsync(connector.TechnicalConnection.TechnicalPlatformId,
                source, keys, startedAt, ct, completeIds);
        }
        // Un reintento transaccional puede haber limpiado el seguimiento; el cierre usa esta misma instancia.
        if (_db.Entry(run).State == EntityState.Detached)
        {
            _db.Attach(run);
            await _db.Entry(run).ReloadAsync(ct);
        }
        return new CaptureResult(rowsRead, normalized,
            $"Captura SAP: {reads.Count} Cuenta(s) leídas, {unknown} sin vínculo, {accessCount} acceso(s) vigentes y {completeIds.Count} Cuenta(s) locales con cobertura completa. Catálogo de nombres: {(catalogNames is null ? "fuera del alcance" : catalogNames.Length.ToString(CultureInfo.InvariantCulture))}.",
            warnings, AccountCount: reads.Count, TechnicalAccessCount: accessCount);
    }

    private sealed record SapCapturedAccount(AccountTechnicalConnection? Link, SapBridgeResponse Result)
    {
        public string CompositionResolution { get; init; } = "NotRequired";
        public string CompositionFingerprint { get; init; } = "";
        public SapRoleInheritanceEvidence[] Inheritance { get; init; } = [];
    }
}
