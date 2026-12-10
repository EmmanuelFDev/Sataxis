using System.Data;
using SATAxis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessGovernancePolicyService : IAccessGovernancePolicyService, IAccessPolicyPendingTaskCoordinator, IAccessGovernancePolicyDefinitionValidator
{
    private const string ActiveStatus = "Active";
    private const string InactiveStatus = "Inactive";
    private readonly SataxisDbContext _db;
    private readonly ICrudService<AccessGovernancePolicy>? _crud;
    private readonly IInternalEntityDeletionService<AccessGovernancePolicy>? _deletion;
    private readonly IAuditWriter? _audit;
    private readonly IExecutionQueueService? _executionQueue;
    private readonly IResourcePermissionEvaluator? _permissions;

    public async Task<AccessGovernancePolicy> NormalizeDefinitionAsync(AccessGovernancePolicy definition, long? excludedId, CancellationToken ct)
    {
        await NormalizeAndValidateAsync(definition, excludedId, ct);
        return definition;
    }

    public AccessGovernancePolicyService(
        SataxisDbContext db,
        ICrudService<AccessGovernancePolicy>? crud = null,
        IInternalEntityDeletionService<AccessGovernancePolicy>? deletion = null,
        IAuditWriter? audit = null,
        IExecutionQueueService? executionQueue = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _audit = audit;
        _executionQueue = executionQueue;
        _permissions = permissions;
        _crud = crud;
        _deletion = deletion ?? crud as IInternalEntityDeletionService<AccessGovernancePolicy>;
    }

    public async Task<EffectiveAccessGovernancePolicyDto> ResolveForTechnicalRoleAsync(
        Guid technicalRoleId,
        string operation,
        CancellationToken cancellationToken = default
    )
    {
        var internalId = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(role => role.PublicId == technicalRoleId && !role.IsDeleted)
            .Select(role => (long?)role.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return internalId.HasValue
            ? await ResolveForTechnicalRoleAsync(internalId.Value, operation, cancellationToken)
            : Empty();
    }

    public async Task<EffectiveAccessGovernancePolicyDto> ResolveForTechnicalRoleAsync(
        long technicalRoleId,
        string operation,
        CancellationToken cancellationToken = default
    )
    {
        var target = await LoadTechnicalRoleTargetAsync(technicalRoleId, cancellationToken);
        if (target is null)
        {
            return Empty();
        }

        return ResolveForTarget(await LoadActivePoliciesAsync(cancellationToken), target, operation);
    }

    internal async Task<EffectiveAccessGovernancePolicyDto> ResolveForRoleResolutionAsync(
        SATAxis.Application.Access.TechnicalRoleResolution resolution, string operation, CancellationToken cancellationToken)
    {
        var targets = await LoadTargetsAsync(cancellationToken, resolution.RequestedRoleIds.Distinct().ToArray(), []);
        return ResolveForTargets(await LoadActivePoliciesAsync(cancellationToken), targets, operation);
    }

    public async Task<EffectiveAccessGovernancePolicyDto> ResolveForTechnicalPermissionAsync(
        Guid technicalPermissionId,
        string operation,
        CancellationToken cancellationToken = default
    )
    {
        var internalId = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(permission => permission.PublicId == technicalPermissionId && !permission.IsDeleted)
            .Select(permission => (long?)permission.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return internalId.HasValue
            ? await ResolveForTechnicalPermissionAsync(internalId.Value, operation, cancellationToken)
            : Empty();
    }

    public async Task<EffectiveAccessGovernancePolicyDto> ResolveForTechnicalPermissionAsync(
        long technicalPermissionId,
        string operation,
        CancellationToken cancellationToken = default
    )
    {
        var target = await LoadTechnicalPermissionTargetAsync(technicalPermissionId, cancellationToken);
        if (target is null)
        {
            return Empty();
        }

        return ResolveForTarget(await LoadActivePoliciesAsync(cancellationToken), target, operation);
    }

    public async Task<AccessGovernancePolicyPreviewDto> PreviewAsync(
        AccessGovernancePolicy policy,
        long? excludedPolicyInternalId = null,
        CancellationToken cancellationToken = default
    )
    {
        await NormalizeAndValidateAsync(policy, excludedPolicyInternalId, cancellationToken);

        var targets = await LoadTargetsAsync(cancellationToken);
        var matchingTargets = targets
            .Where(target => IsApplicable(policy, target, "Grant") || IsApplicable(policy, target, "Revoke"))
            .ToList();
        var activePolicies = (await LoadActivePoliciesAsync(cancellationToken))
            .Where(existing => existing.Id != excludedPolicyInternalId)
            .ToList();
        var proposedPolicies = activePolicies.Append(policy).ToList();
        var overlaps = activePolicies
            .Where(existing => matchingTargets.Any(target =>
                (IsApplicable(policy, target, "Grant") && IsApplicable(existing, target, "Grant"))
                || (IsApplicable(policy, target, "Revoke") && IsApplicable(existing, target, "Revoke"))))
            .OrderBy(existing => existing.Code)
            .Select(existing => new AccessGovernancePolicyOverlapDto(
                existing.PublicId,
                existing.Code,
                existing.Name,
                existing.AppliesToGrant,
                existing.AppliesToRevoke))
            .ToList();

        var currentGrant = SummarizePreview(activePolicies, matchingTargets, "Grant");
        var proposedGrant = SummarizePreview(proposedPolicies, matchingTargets, "Grant");
        var currentRevoke = SummarizePreview(activePolicies, matchingTargets, "Revoke");
        var proposedRevoke = SummarizePreview(proposedPolicies, matchingTargets, "Revoke");
        var warnings = new List<AccessGovernancePolicyWarningDto>();
        if (IsGlobalScope(policy))
        {
            warnings.Add(new("GlobalScope", "La política tiene alcance global y puede afectar todos los accesos técnicos compatibles."));
        }
        if (matchingTargets.Count == 0)
        {
            warnings.Add(new("NoCurrentTargets", "La política no coincide actualmente con ningún Rol Técnico ni Permiso Técnico; podrá alcanzar objetos futuros."));
        }
        if (overlaps.Count > 0)
        {
            warnings.Add(new("OverlappingPolicies", $"La política se superpone con {overlaps.Count} política(s) activa(s). Para cada cambio se aplica sólo la más específica; las generales se usan como respaldo."));
        }
        if (activePolicies.Any(existing => HasEquivalentScopeAndRequirements(existing, policy)))
        {
            warnings.Add(new("EquivalentScopeAndRequirements", "Ya existe una política activa con el mismo alcance y los mismos requisitos."));
        }
        if (IsMoreRestrictive(currentGrant, proposedGrant) || IsMoreRestrictive(currentRevoke, proposedRevoke))
        {
            warnings.Add(new("MoreRestrictiveResult", "La propuesta aumenta al menos uno de los requisitos efectivos."));
        }
        else if (matchingTargets.Count > 0)
        {
            warnings.Add(new("NoEffectiveChange", "La propuesta no aumenta los requisitos efectivos actuales."));
        }

        return new AccessGovernancePolicyPreviewDto(
            IsGlobalScope(policy),
            matchingTargets.Count(target => target.IsTechnicalRole),
            matchingTargets.Count(target => !target.IsTechnicalRole),
            matchingTargets
                .OrderBy(target => target.IsTechnicalRole ? 0 : 1)
                .ThenBy(target => target.Code)
                .Take(50)
                .Select(target => new AccessGovernancePolicyTargetPreviewDto(
                    target.IsTechnicalRole ? "Rol Técnico" : "Permiso Técnico",
                    target.PublicId,
                    target.Code,
                    target.Name))
                .ToList(),
            overlaps,
            currentGrant,
            proposedGrant,
            currentRevoke,
            proposedRevoke,
            warnings);
    }

    public async Task<AccessGovernancePolicy> CreateAsync(
        AccessGovernancePolicy policy,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        try
        {
            return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                await NormalizeAndValidateAsync(policy, null, ct);
                var reasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
                var reason = OperationReasonRules.NormalizeAndValidate(operationReason, reasonMode);
                policy.Status = InactiveStatus;
                policy.Id = 0;
                policy.PublicId = Guid.NewGuid();
                policy.CreatedAt = default;
                policy.CreatedBySysUserId = null;
                policy.UpdatedAt = null;
                policy.UpdatedBySysUserId = null;
                policy.DeletedAt = null;
                policy.DeletedBySysUserId = null;
                policy.IsDeleted = false;
                policy.RowVersion = [];
                _db.AccessGovernancePolicies.Add(policy);
                await _db.SaveChangesAsync(ct);
                var audit = _audit ?? throw new InvalidOperationException("La creación de políticas requiere auditoría transaccional.");
                await audit.WriteCapturedOperationReasonAsync("Create", nameof(AccessGovernancePolicy), policy.PublicId,
                    newValues: policy,
                    justification: reason ?? string.Empty, required: reasonMode == OperationReasonMode.Required,
                    cancellationToken: ct, module: "Gobierno de acceso", category: "Configuración");
                await FormalCatalogNotice.CaptureAsync(_db, policy, [ExecutionOperationTypes.Create], [], ct,
                    contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, null, await CatalogResponsibilityNotice.ReadAsync(_db, policy, ct), ct));
                return policy;
            }, cancellationToken, IsolationLevel.Serializable);
        }
        catch (DbUpdateException exception) when (IsUniqueCodeViolation(exception))
        {
            throw new InvalidOperationException("Ya existe una política de gobierno de acceso con el código informado.", exception);
        }
    }


    public async Task<AccessGovernancePolicy?> ActivateByInternalIdAsync(
        long internalId,
        bool confirmGlobalScope,
        CancellationToken cancellationToken = default
    )
    {
        var refreshed = new List<Guid>();
        var result = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            refreshed.Clear();
            var policy = await _db.AccessGovernancePolicies.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(existing => existing.Id == internalId && !existing.IsDeleted, ct);
            if (policy is null)
            {
                return null;
            }

            var preview = await PreviewAsync(policy, internalId, ct);
            if (preview.IsGlobalScope && !confirmGlobalScope)
            {
                throw new InvalidOperationException("Debe confirmar explícitamente la activación de una política con alcance global.");
            }

            foreach (var flow in policy.Flows)
            await ApprovalPolicyFlowValidation.RequireFixedCapacityAsync(_db, "Access", flow.Levels, cancellationToken);
            var wasInactive = policy.Status != ActiveStatus && policy.Status != "Activo";
            policy.Status = ActiveStatus;
            var updated = await RequireCrud().UpdateByInternalIdAsync(internalId, policy, ct);
            if (wasInactive && updated is not null)
                refreshed.AddRange(await RefreshPendingTasksAsync(updated.PublicId, ct, forceReauthorization: true));
            return updated;
        }, cancellationToken, IsolationLevel.Serializable);
        await DispatchRefreshedTasksAsync(refreshed, cancellationToken);
        return result;
    }

    public async Task<AccessGovernancePolicy?> DeactivateByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default
    )
    {
        var refreshed = new List<Guid>();
        var result = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            refreshed.Clear();
            var policy = await _db.AccessGovernancePolicies.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(existing => existing.Id == internalId && !existing.IsDeleted, ct);
            if (policy is null)
            {
                return null;
            }

            policy.Status = InactiveStatus;
            var updated = await RequireCrud().UpdateByInternalIdAsync(internalId, policy, ct);
            if (updated is not null)
                refreshed.AddRange(await RefreshPendingTasksAsync(updated.PublicId, ct));
            return updated;
        }, cancellationToken, IsolationLevel.Serializable);
        await DispatchRefreshedTasksAsync(refreshed, cancellationToken);
        return result;
    }

    public async Task<bool> DeleteByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        var refreshed = new List<Guid>();
        var result = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            refreshed.Clear();
            var policy = await _db.AccessGovernancePolicies.IgnoreQueryFilters()
                .FirstOrDefaultAsync(existing => existing.Id == internalId && !existing.IsDeleted, ct);
            if (policy is null)
            {
                return false;
            }
            var audit = _audit ?? throw new InvalidOperationException("La eliminación de políticas requiere auditoría transaccional.");
            var reasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason, reasonMode);
            var before = new { policy.Code, policy.Name, policy.Status, policy.IsDeleted };
            _db.AccessGovernancePolicies.Remove(policy);
            await _db.SaveChangesAsync(ct);
            await audit.WriteCapturedOperationReasonAsync("Delete", nameof(AccessGovernancePolicy), policy.PublicId,
                oldValues: before,
                justification: reason ?? string.Empty, required: reasonMode == OperationReasonMode.Required,
                cancellationToken: ct, module: "Gobierno de acceso", category: "Configuración");
            refreshed.AddRange(await RefreshPendingTasksAsync(policy.PublicId, ct));
            await FormalCatalogNotice.CaptureAsync(_db, policy, [ExecutionOperationTypes.Delete], [], ct,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, null, await CatalogResponsibilityNotice.ReadAsync(_db, policy, ct), ct));
            return true;
        }, cancellationToken, IsolationLevel.Serializable);
        await DispatchRefreshedTasksAsync(refreshed, cancellationToken);
        return result;
    }

    public async Task<IReadOnlyList<AccessGovernancePolicyCatalogItemDto>> SearchTechnicalRolesAsync(
        string? search,
        Guid? technicalPlatformId,
        Guid? businessApplicationId,
        string? connectorType,
        Guid? connectorId,
        CancellationToken cancellationToken = default
    )
    {
        var normalizedSearch = search?.Trim() ?? string.Empty;
        var normalizedConnectorType = connectorType?.Trim() ?? string.Empty;
        var query =
                from role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    on role.ConnectorId equals connector.Id into connectors
                from connector in connectors.DefaultIfEmpty()
                join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                    on role.BusinessApplicationId equals application.Id into applications
                from application in applications.DefaultIfEmpty()
                where !role.IsDeleted
                      && ((role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer
                          && !technicalPlatformId.HasValue && !businessApplicationId.HasValue
                          && normalizedConnectorType == string.Empty && !connectorId.HasValue)
                          || (connector != null && application != null && !connector.IsDeleted && !application.IsDeleted
                      && (!technicalPlatformId.HasValue || _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Any(
                          platform => !platform.IsDeleted
                                      && platform.PublicId == technicalPlatformId
                                      && platform.Id == connector.TechnicalConnection.TechnicalPlatformId))
                      && (!businessApplicationId.HasValue || application.PublicId == businessApplicationId)
                      && (normalizedConnectorType == string.Empty || connector.TechnicalConnection.Type == normalizedConnectorType)
                      && (!connectorId.HasValue || connector.PublicId == connectorId)))
                select new
                {
                    role.PublicId,
                    role.Code,
                    role.Name,
                    BusinessApplicationPublicId = application == null ? (Guid?)null : application.PublicId,
                    ConnectorPublicId = connector == null ? (Guid?)null : connector.PublicId,
                    TechnicalPlatformInternalId = connector == null ? (long?)null : connector.TechnicalConnection.TechnicalPlatformId,
                    Type = connector == null ? string.Empty : connector.TechnicalConnection.Type
                };
        if (normalizedSearch != string.Empty)
        {
            query = SqlServerTextSearch.WhereContains(query, normalizedSearch, _db.Database.IsSqlServer(),
                role => role.Code, role => role.Name);
        }
        var items = await query
            .OrderBy(role => role.Name).ThenBy(role => role.Code)
            .Take(50)
            .ToListAsync(cancellationToken);

        var platformIds = items.Select(item => item.TechnicalPlatformInternalId).Distinct().ToArray();
        var platforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
            .Where(platform => platformIds.Contains(platform.Id) && !platform.IsDeleted)
            .ToDictionaryAsync(platform => platform.Id, platform => platform.PublicId, cancellationToken);
        return items.Select(item => new AccessGovernancePolicyCatalogItemDto(
            item.PublicId,
            item.Code,
            item.Name,
            item.BusinessApplicationPublicId,
            item.ConnectorPublicId,
            item.TechnicalPlatformInternalId is long platformId && platforms.TryGetValue(platformId, out var platformPublicId)
                ? platformPublicId
                : null,
            item.Type,
            string.Empty)).ToArray();
    }

    public async Task<IReadOnlyList<AccessGovernancePolicyCatalogItemDto>> SearchTechnicalPermissionsAsync(
        string? search,
        Guid? technicalPlatformId,
        Guid? businessApplicationId,
        string? connectorType,
        Guid? connectorId,
        string? technicalAction,
        CancellationToken cancellationToken = default
    )
    {
        var normalizedSearch = search?.Trim() ?? string.Empty;
        var normalizedConnectorType = connectorType?.Trim() ?? string.Empty;
        var normalizedAction = technicalAction?.Trim() ?? string.Empty;
        var query =
                from permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    on permission.ConnectorId equals connector.Id
                join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                    on permission.BusinessApplicationId equals application.Id
                where !permission.IsDeleted
                      && !connector.IsDeleted
                      && !application.IsDeleted
                      && (!technicalPlatformId.HasValue || _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Any(
                          platform => !platform.IsDeleted
                                      && platform.PublicId == technicalPlatformId
                                      && connector.TechnicalConnectionId > 0
                                      && platform.Id == connector.TechnicalConnection.TechnicalPlatformId))
                      && (!businessApplicationId.HasValue || application.PublicId == businessApplicationId)
                      && (normalizedConnectorType == string.Empty || connector.TechnicalConnection.Type == normalizedConnectorType)
                      && (!connectorId.HasValue || connector.PublicId == connectorId)
                      && (normalizedAction == string.Empty || permission.Action == normalizedAction)
                select new
                {
                    permission.PublicId,
                    permission.Code,
                    permission.Name,
                    BusinessApplicationPublicId = application.PublicId,
                    ConnectorPublicId = connector.PublicId,
                    TechnicalPlatformInternalId = connector.TechnicalConnection.TechnicalPlatformId,
                    connector.TechnicalConnection.Type,
                    permission.Action
                };
        if (normalizedSearch != string.Empty)
        {
            query = SqlServerTextSearch.WhereContains(query, normalizedSearch, _db.Database.IsSqlServer(),
                permission => permission.Code, permission => permission.Name);
        }
        var items = await query
            .OrderBy(permission => permission.Name).ThenBy(permission => permission.Code)
            .Take(50)
            .ToListAsync(cancellationToken);

        var platformIds = items.Select(item => item.TechnicalPlatformInternalId).Distinct().ToArray();
        var platforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
            .Where(platform => platformIds.Contains(platform.Id) && !platform.IsDeleted)
            .ToDictionaryAsync(platform => platform.Id, platform => platform.PublicId, cancellationToken);
        return items.Select(item => new AccessGovernancePolicyCatalogItemDto(
            item.PublicId,
            item.Code,
            item.Name,
            item.BusinessApplicationPublicId,
            item.ConnectorPublicId,
            platforms.TryGetValue(item.TechnicalPlatformInternalId, out var platformPublicId)
                ? platformPublicId
                : null,
            item.Type,
            item.Action)).ToArray();
    }

    public Task<IReadOnlyList<string>> SearchTechnicalActionsAsync(
        Guid? technicalPlatformId,
        Guid? businessApplicationId,
        string? connectorType,
        Guid? connectorId,
        CancellationToken cancellationToken = default,
        string? minimumCriticality = null
    )
        => new TechnicalAccessCatalogService(_db).SearchTechnicalActionsAsync(businessApplicationId, connectorId,
            new TechnicalAccessCatalogScope(technicalPlatformId, connectorType, minimumCriticality), cancellationToken);

    private async Task NormalizeAndValidateAsync(
        AccessGovernancePolicy policy,
        long? excludedPolicyId,
        CancellationToken cancellationToken
    )
    {
        var previous = excludedPolicyId is long id ? await _db.AccessGovernancePolicies.AsNoTracking().Where(x => x.Id == id)
            .Select(x => x.Flows).SingleOrDefaultAsync(cancellationToken) : null;
        await ApprovalPolicyFlowValidation.NormalizeAsync(_db, policy.Flows, ApprovalPolicyFlows.AccessOperations(policy.AppliesToGrant, policy.AppliesToRevoke), null, policy.RequiredApprovalCount, cancellationToken, previous);
        policy.RequiredApprovalCount = policy.Flows.Select(flow => flow.Levels.Count).DefaultIfEmpty().Max();
        policy.Code = (policy.Code ?? string.Empty).Trim().ToUpperInvariant();
        policy.Name = (policy.Name ?? string.Empty).Trim();
        policy.MinimumCriticality = NormalizeCriticality(policy.MinimumCriticality);
        policy.ConnectorType = (policy.ConnectorType ?? string.Empty).Trim();
        policy.TechnicalAction = (policy.TechnicalAction ?? string.Empty).Trim();

        if (policy.Code.Length == 0)
        {
            throw new InvalidOperationException("El código es obligatorio.");
        }
        if (policy.Code.Length > 128)
        {
            throw new InvalidOperationException("El código no puede superar los 128 caracteres.");
        }
        if (policy.Name.Length == 0)
        {
            throw new InvalidOperationException("El nombre es obligatorio.");
        }
        if (policy.Name.Length > 256)
        {
            throw new InvalidOperationException("El nombre no puede superar los 256 caracteres.");
        }
        if (policy.ConnectorType.Length > 64)
        {
            throw new InvalidOperationException("El Tipo de Conector no puede superar los 64 caracteres.");
        }
        if (policy.TechnicalAction.Length > 128)
        {
            throw new InvalidOperationException("La Acción Técnica no puede superar los 128 caracteres.");
        }
        if (policy.RequiredApprovalCount < 0)
        {
            throw new InvalidOperationException("La cantidad de aprobaciones requeridas no puede ser negativa.");
        }
        if (!policy.AppliesToGrant && !policy.AppliesToRevoke)
        {
            throw new InvalidOperationException("La política debe aplicar al otorgamiento, a la revocación o a ambas operaciones.");
        }
        if (policy.TechnicalRoleId.HasValue && policy.TechnicalPermissionId.HasValue)
        {
            throw new InvalidOperationException("La política no puede seleccionar simultáneamente un Rol Técnico y un Permiso Técnico.");
        }

        var duplicatedCode = await _db.AccessGovernancePolicies.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(existing => !existing.IsDeleted
                                  && existing.Id != excludedPolicyId
                                  && existing.Code.Trim().ToUpper() == policy.Code,
                cancellationToken);
        if (duplicatedCode)
        {
            throw new InvalidOperationException($"Ya existe una política de gobierno de acceso con el código '{policy.Code}'.");
        }

        if (policy.TechnicalPlatformId.HasValue)
        {
            var exists = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(platform => platform.Id == policy.TechnicalPlatformId && !platform.IsDeleted && !platform.CreationPending, cancellationToken);
            if (!exists)
            {
                throw new InvalidOperationException("La Plataforma Técnica seleccionada no existe o fue eliminada.");
            }
        }

        if (policy.BusinessApplicationId.HasValue)
        {
            var exists = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(application => application.Id == policy.BusinessApplicationId && !application.IsDeleted, cancellationToken);
            if (!exists)
            {
                throw new InvalidOperationException("La Aplicación seleccionada no existe o fue eliminada.");
            }
        }

        if (policy.TechnicalPlatformId.HasValue && policy.BusinessApplicationId.HasValue)
        {
            var linked = await ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters())
                .AnyAsync(link => link.BusinessApplicationId == policy.BusinessApplicationId
                                  && link.TechnicalPlatformId == policy.TechnicalPlatformId,
                    cancellationToken);
            if (!linked)
            {
                throw new InvalidOperationException("La Aplicación seleccionada no está asociada con la Plataforma Técnica indicada.");
            }
        }

        Connector? selectedConnector = null;
        if (policy.ConnectorId.HasValue)
        {
            selectedConnector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(connector => connector.Id == policy.ConnectorId && !connector.IsDeleted, cancellationToken);
            if (selectedConnector is null)
            {
                throw new InvalidOperationException("El Conector seleccionado no existe o fue eliminado.");
            }
            if (policy.TechnicalPlatformId.HasValue && selectedConnector.TechnicalConnection.TechnicalPlatformId != policy.TechnicalPlatformId)
            {
                throw new InvalidOperationException("El Conector seleccionado no pertenece a la Plataforma Técnica indicada.");
            }
            if (policy.ConnectorType.Length > 0
                && !policy.ConnectorType.Equals(selectedConnector.TechnicalConnection.Type, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("El Conector seleccionado no pertenece al Tipo de Conector indicado.");
            }
            if (policy.ConnectorType.Length > 0)
            {
                policy.ConnectorType = selectedConnector.TechnicalConnection.Type;
            }
        }
        else if (policy.ConnectorType.Length > 0)
        {
            var normalizedConnectorType = policy.ConnectorType.ToUpper();
            var canonicalConnectorType = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                .Where(connector => !connector.IsDeleted && connector.TechnicalConnection.Type.ToUpper() == normalizedConnectorType)
                .Select(connector => connector.TechnicalConnection.Type)
                .FirstOrDefaultAsync(cancellationToken);
            if (canonicalConnectorType is null)
            {
                throw new InvalidOperationException("El Tipo de Conector seleccionado no tiene conectores disponibles.");
            }
            policy.ConnectorType = canonicalConnectorType;
        }

        if (policy.BusinessApplicationId.HasValue && selectedConnector?.TechnicalConnection.TechnicalPlatformId is long connectorPlatformId)
        {
            var linked = await ApplicationPlatformScopeQuery.From(_db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters())
                .AnyAsync(link => link.BusinessApplicationId == policy.BusinessApplicationId
                                  && link.TechnicalPlatformId == connectorPlatformId,
                    cancellationToken);
            if (!linked)
            {
                throw new InvalidOperationException("El Conector seleccionado no pertenece a una Plataforma Técnica asociada con la Aplicación indicada.");
            }
        }

        if (policy.TechnicalAction.Length > 0)
        {
            var normalizedAction = policy.TechnicalAction.ToUpper();
            var canonicalAction = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(permission => !permission.IsDeleted && permission.Action.ToUpper() == normalizedAction)
                .Select(permission => permission.Action)
                .FirstOrDefaultAsync(cancellationToken);
            if (canonicalAction is null)
            {
                throw new InvalidOperationException("La Acción Técnica seleccionada no está admitida por ningún Permiso Técnico.");
            }
            policy.TechnicalAction = canonicalAction;
        }

        if (policy.TechnicalRoleId.HasValue)
        {
            if (policy.TechnicalAction.Length > 0)
            {
                throw new InvalidOperationException("Una política dirigida a un Rol Técnico no puede seleccionar una Acción Técnica.");
            }

            var role = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(candidate => candidate.Id == policy.TechnicalRoleId && !candidate.IsDeleted, cancellationToken);
            if (role is null)
            {
                throw new InvalidOperationException("El Rol Técnico seleccionado no existe o fue eliminado.");
            }
            if (role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer)
            {
                if (policy.BusinessApplicationId.HasValue || policy.ConnectorId.HasValue || policy.TechnicalPlatformId.HasValue
                    || policy.ConnectorType.Length > 0)
                    throw new InvalidOperationException("Una política del contenedor lógico se define sobre el Rol. Los filtros físicos se configuran en las políticas de sus destinos.");
            }
            else
            {
            var roleConnector = selectedConnector?.Id == role.ConnectorId
                ? selectedConnector
                : await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    .FirstOrDefaultAsync(candidate => candidate.Id == role.ConnectorId && !candidate.IsDeleted, cancellationToken);
            if (roleConnector is null)
            {
                throw new InvalidOperationException("El Rol Técnico seleccionado no tiene un Conector válido.");
            }
            ValidateTargetCoherence(policy, role.BusinessApplicationId ?? throw new InvalidOperationException("El Rol Técnico físico requiere Aplicación."),
                roleConnector.Id, roleConnector.TechnicalConnection.TechnicalPlatformId, "Rol Técnico");
            ValidateConnectorType(policy, roleConnector.TechnicalConnection.Type, "Rol Técnico");
            }
        }

        if (policy.TechnicalPermissionId.HasValue)
        {
            var permission = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(candidate => candidate.Id == policy.TechnicalPermissionId && !candidate.IsDeleted, cancellationToken);
            if (permission is null)
            {
                throw new InvalidOperationException("El Permiso Técnico seleccionado no existe o fue eliminado.");
            }

            var connector = selectedConnector?.Id == permission.ConnectorId
                ? selectedConnector
                : await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    .FirstOrDefaultAsync(candidate => candidate.Id == permission.ConnectorId && !candidate.IsDeleted, cancellationToken);
            if (connector is null)
            {
                throw new InvalidOperationException("El Permiso Técnico seleccionado no tiene un Conector válido.");
            }

            ValidateTargetCoherence(
                policy,
                permission.BusinessApplicationId,
                permission.ConnectorId,
                connector.TechnicalConnection.TechnicalPlatformId,
                "Permiso Técnico");
            ValidateConnectorType(policy, connector.TechnicalConnection.Type, "Permiso Técnico");
            if (policy.TechnicalAction.Length > 0
                && !policy.TechnicalAction.Equals(permission.Action, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("El Permiso Técnico seleccionado no pertenece a la Acción Técnica indicada.");
            }
        }
    }

    private static void ValidateTargetCoherence(
        AccessGovernancePolicy policy,
        long businessApplicationId,
        long connectorId,
        long? technicalPlatformId,
        string targetName
    )
    {
        if (policy.BusinessApplicationId.HasValue && policy.BusinessApplicationId != businessApplicationId)
        {
            throw new InvalidOperationException($"El {targetName} seleccionado no pertenece a la Aplicación indicada.");
        }
        if (policy.ConnectorId.HasValue && policy.ConnectorId != connectorId)
        {
            throw new InvalidOperationException($"El {targetName} seleccionado no pertenece al Conector indicado.");
        }
        if (policy.TechnicalPlatformId.HasValue && policy.TechnicalPlatformId != technicalPlatformId)
        {
            throw new InvalidOperationException($"El {targetName} seleccionado no pertenece a la Plataforma Técnica indicada.");
        }
    }

    private static void ValidateConnectorType(
        AccessGovernancePolicy policy,
        string connectorType,
        string targetName
    )
    {
        if (policy.ConnectorType.Length > 0
            && !policy.ConnectorType.Equals(connectorType, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"El {targetName} seleccionado no pertenece al Tipo de Conector indicado.");
        }
    }

    private async Task<IReadOnlyList<AccessGovernancePolicy>> LoadActivePoliciesAsync(
        CancellationToken cancellationToken
    )
    {
        return await _db.AccessGovernancePolicies.AsNoTracking().IgnoreQueryFilters()
            .Where(policy => !policy.IsDeleted && (policy.Status == ActiveStatus || policy.Status == "Activo"))
            .ToListAsync(cancellationToken);
    }

    private async Task<TechnicalTarget?> LoadTechnicalRoleTargetAsync(
        long id,
        CancellationToken cancellationToken
    )
    {
        return await (
                from role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    on role.ConnectorId equals connector.Id into roleConnectors
                from connector in roleConnectors.DefaultIfEmpty()
                where role.Id == id && !role.IsDeleted
                    && (role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer || (connector != null && !connector.IsDeleted))
                select new TechnicalTarget(
                    true,
                    role.Id,
                    role.PublicId,
                    role.Code,
                    role.Name,
                    role.BusinessApplicationId,
                    role.ConnectorId,
                    connector == null ? null : (long?)connector.TechnicalConnection.TechnicalPlatformId,
                    connector == null ? string.Empty : connector.TechnicalConnection.Type,
                    string.Empty,
                    role.Criticality))
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<TechnicalTarget?> LoadTechnicalPermissionTargetAsync(
        long id,
        CancellationToken cancellationToken
    )
    {
        return await (
                from permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    on permission.ConnectorId equals connector.Id
                where permission.Id == id && !permission.IsDeleted && !connector.IsDeleted
                select new TechnicalTarget(
                    false,
                    permission.Id,
                    permission.PublicId,
                    permission.Code,
                    permission.Name,
                    permission.BusinessApplicationId,
                    permission.ConnectorId,
                    connector.TechnicalConnection.TechnicalPlatformId,
                    connector.TechnicalConnection.Type,
                    permission.Action,
                    permission.Criticality))
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<List<TechnicalTarget>> LoadTargetsAsync(
        CancellationToken cancellationToken, long[]? roleIds = null, long[]? permissionIds = null
    )
    {
        var roles = await (
                from role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    on role.ConnectorId equals connector.Id into roleConnectors
                from connector in roleConnectors.DefaultIfEmpty()
                where !role.IsDeleted && (roleIds == null || roleIds.Contains(role.Id))
                    && (role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer || (connector != null && !connector.IsDeleted))
                select new TechnicalTarget(
                    true,
                    role.Id,
                    role.PublicId,
                    role.Code,
                    role.Name,
                    role.BusinessApplicationId,
                    role.ConnectorId,
                    connector == null ? null : (long?)connector.TechnicalConnection.TechnicalPlatformId,
                    connector == null ? string.Empty : connector.TechnicalConnection.Type,
                    string.Empty,
                    role.Criticality))
            .ToListAsync(cancellationToken);
        var permissions = await (
                from permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    on permission.ConnectorId equals connector.Id
                where !permission.IsDeleted && !connector.IsDeleted && (permissionIds == null || permissionIds.Contains(permission.Id))
                select new TechnicalTarget(
                    false,
                    permission.Id,
                    permission.PublicId,
                    permission.Code,
                    permission.Name,
                    permission.BusinessApplicationId,
                    permission.ConnectorId,
                    connector.TechnicalConnection.TechnicalPlatformId,
                    connector.TechnicalConnection.Type,
                    permission.Action,
                    permission.Criticality))
            .ToListAsync(cancellationToken);
        return roles.Concat(permissions).ToList();
    }

    private static EffectiveAccessGovernancePolicyDto ResolveForTarget(
        IReadOnlyCollection<AccessGovernancePolicy> candidates,
        TechnicalTarget target,
        string operation
    )
    {
        return BuildResolved(candidates.Where(policy => IsApplicable(policy, target, operation)), IsGrant(operation) ? "Grant" : "Revoke");
    }

    private static EffectiveAccessGovernancePolicyDto ResolveForTargets(
        IReadOnlyCollection<AccessGovernancePolicy> candidates,
        IReadOnlyCollection<TechnicalTarget> targets,
        string operation
    )
    {
        var resolutions = targets.Select(target => ResolveForTarget(candidates, target, operation)).ToArray();
        var identities = resolutions.SelectMany(result => result.PolicyIds).Distinct().ToArray();
        if (identities.Length > 1)
            throw new InvalidOperationException("Los recursos solicitados tienen políticas distintas. Solicite cada cambio por separado para conservar su flujo de aprobación.");
        return resolutions.FirstOrDefault(result => result.PolicyIds.Count > 0) ?? Empty();
    }

    // La vista previa resume muchos recursos; nunca es la política ejecutable de una solicitud.
    private static EffectiveAccessGovernancePolicyDto SummarizePreview(IReadOnlyCollection<AccessGovernancePolicy> policies,
        IReadOnlyCollection<TechnicalTarget> targets, string operation)
    {
        var results = targets.Select(target => ResolveForTarget(policies, target, operation)).ToArray();
        if (results.Length == 0) return Empty();
        var ids = results.SelectMany(result => result.PolicyIds).Distinct().ToArray();
        var names = results.SelectMany(result => result.PolicyNames).Distinct().ToArray();
        return new(ids, names, ids.Length > 1 ? "Resumen por recurso: se aplica la política más específica de cada cambio" : names.FirstOrDefault() ?? string.Empty,
            results.Max(result => result.RequiredApprovalCount),
            results.Any(result => result.RequiresEvidence), ids.Length == 1 ? results.First(result => result.PolicyIds.Count > 0).ApprovalLevels : []);
    }

    private static EffectiveAccessGovernancePolicyDto BuildResolved(
        IEnumerable<AccessGovernancePolicy> candidates, string operation
    )
    {
        var applicable = candidates
            .Distinct()
            .OrderByDescending(Specificity)
            .ToList();
        if (applicable.Count == 0)
        {
            return Empty();
        }

        var primary = applicable[0];
        if (applicable.Skip(1).Any(policy => Specificity(policy) == Specificity(primary)))
            throw new InvalidOperationException("Hay varias políticas igualmente específicas para el cambio solicitado. Corrija sus alcances antes de continuar.");
        var levels = ApprovalPolicyFlows.ForOperation(primary.Flows, operation);
        return new EffectiveAccessGovernancePolicyDto(
            [primary.PublicId],
            [primary.Name],
            primary.Name,
            levels.Count,
            primary.RequiresEvidence,
            levels);
    }

    private static bool IsApplicable(
        AccessGovernancePolicy policy,
        TechnicalTarget target,
        string operation
    )
    {
        var isGrant = IsGrant(operation);
        var isRevoke = IsRevoke(operation);
        return (isGrant || isRevoke)
               && (!isGrant || policy.AppliesToGrant)
               && (!isRevoke || policy.AppliesToRevoke)
               && MatchesTarget(policy, target)
               && AccessGovernancePolicyScope.CriticalityRank(target.Criticality) >= AccessGovernancePolicyScope.CriticalityRank(policy.MinimumCriticality);
    }

    private static bool MatchesTarget(
        AccessGovernancePolicy policy,
        TechnicalTarget target
    )
    {
        if (policy.TechnicalRoleId.HasValue && (!target.IsTechnicalRole || policy.TechnicalRoleId != target.Id))
        {
            return false;
        }
        if (policy.TechnicalPermissionId.HasValue && (target.IsTechnicalRole || policy.TechnicalPermissionId != target.Id))
        {
            return false;
        }
        if (policy.BusinessApplicationId.HasValue && policy.BusinessApplicationId != target.BusinessApplicationId)
        {
            return false;
        }
        if (policy.TechnicalPlatformId.HasValue && policy.TechnicalPlatformId != target.TechnicalPlatformId)
        {
            return false;
        }
        if (policy.ConnectorId.HasValue && policy.ConnectorId != target.ConnectorId)
        {
            return false;
        }
        if (policy.ConnectorType.Length > 0
            && !policy.ConnectorType.Equals(target.ConnectorType, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (policy.TechnicalAction.Length > 0
            && !policy.TechnicalAction.Equals(target.TechnicalAction, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return true;
    }

    private static bool IsGlobalScope(
        AccessGovernancePolicy policy
    )
    {
        return AccessGovernancePolicyScope.IsGlobal(policy);
    }

    private static bool HasEquivalentScopeAndRequirements(
        AccessGovernancePolicy existing,
        AccessGovernancePolicy candidate
    )
    {
        return existing.TechnicalPlatformId == candidate.TechnicalPlatformId
           && existing.BusinessApplicationId == candidate.BusinessApplicationId
           && existing.ConnectorId == candidate.ConnectorId
           && existing.TechnicalRoleId == candidate.TechnicalRoleId
           && existing.TechnicalPermissionId == candidate.TechnicalPermissionId
           && existing.ConnectorType.Equals(candidate.ConnectorType, StringComparison.OrdinalIgnoreCase)
           && existing.TechnicalAction.Equals(candidate.TechnicalAction, StringComparison.OrdinalIgnoreCase)
           && AccessGovernancePolicyScope.CriticalityRank(existing.MinimumCriticality) == AccessGovernancePolicyScope.CriticalityRank(candidate.MinimumCriticality)
           && existing.AppliesToGrant == candidate.AppliesToGrant
           && existing.AppliesToRevoke == candidate.AppliesToRevoke
           && existing.RequiredApprovalCount == candidate.RequiredApprovalCount
           && ApprovalPolicyFlowValidation.SameDefinition(existing.Flows, candidate.Flows)
           && existing.RequiresEvidence == candidate.RequiresEvidence;
    }

    private static bool IsMoreRestrictive(
        EffectiveAccessGovernancePolicyDto current,
        EffectiveAccessGovernancePolicyDto proposed
    )
    {
        return proposed.RequiredApprovalCount > current.RequiredApprovalCount
           || (!current.RequiresEvidence && proposed.RequiresEvidence);
    }

    private static bool IsGrant(
        string operation
    )
    {
        return operation.Equals("Grant", StringComparison.OrdinalIgnoreCase)
           || operation.Equals("GrantAccess", StringComparison.OrdinalIgnoreCase)
           || operation.Equals("Assign", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRevoke(
        string operation
    )
    {
        return operation.Equals("Revoke", StringComparison.OrdinalIgnoreCase)
           || operation.Equals("RevokeAccess", StringComparison.OrdinalIgnoreCase)
           || operation.Equals("Remove", StringComparison.OrdinalIgnoreCase);
    }

    private static EffectiveAccessGovernancePolicyDto Empty()
    {
        return new([], [], "Sin política aplicable", 0, false);
    }

    private static int Specificity(
        AccessGovernancePolicy policy
    )
    {
        var scopeScore = policy.TechnicalRoleId.HasValue || policy.TechnicalPermissionId.HasValue
            ? 4000
            : policy.BusinessApplicationId.HasValue
                ? 3000
                : policy.TechnicalPlatformId.HasValue
                    ? 2000
                    : 1000;
        return scopeScore
               + (policy.ConnectorId.HasValue ? 600 : 0)
               + (policy.ConnectorType.Length > 0 ? 400 : 0)
               + (policy.TechnicalAction.Length > 0 ? 200 : 0)
               + (policy.MinimumCriticality.Length > 0 ? 100 : 0);
    }

    private static string NormalizeCriticality(
        string? criticality
    )
    {
        return criticality?.Trim().ToUpperInvariant() switch
        {
            null or "" => string.Empty,
            "CRITICAL" or "CRITICO" or "CRÍTICO" => "Critical",
            "HIGH" or "ALTO" => "High",
            "MEDIUM" or "MEDIO" => "Medium",
            "LOW" or "BAJO" => "Low",
            _ => throw new InvalidOperationException("La criticidad mínima debe ser Baja, Media, Alta o Crítica.")
        };
    }

    private ICrudService<AccessGovernancePolicy> RequireCrud()
    {
        return _crud ?? throw new InvalidOperationException("El servicio CRUD de políticas no está disponible.");
    }

    private IInternalEntityDeletionService<AccessGovernancePolicy> RequireDeletion()
    {
        return _deletion ?? throw new InvalidOperationException("El servicio interno de baja de políticas no está disponible.");
    }

    private static bool IsUniqueCodeViolation(
        DbUpdateException exception
    )
    {
        var message = exception.ToString();
        return message.Contains("IX_AccessGovernancePolicy_Code", StringComparison.OrdinalIgnoreCase)
               || message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
                  && message.Contains("AccessGovernancePolicy", StringComparison.OrdinalIgnoreCase);
    }

    private sealed record TechnicalTarget(
        bool IsTechnicalRole,
        long Id,
        Guid PublicId,
        string Code,
        string Name,
        long? BusinessApplicationId,
        long? ConnectorId,
        long? TechnicalPlatformId,
        string ConnectorType,
        string TechnicalAction,
        string Criticality
    );
}
