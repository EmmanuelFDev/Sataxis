using System.Security.Cryptography;
using System.Text;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Access;

/// <summary>
/// Resuelve, sin acceder a la base ni a Conectores, los objetivos físicos y las capacidades de Roles Técnicos.
/// </summary>
public sealed class TechnicalRoleExecutionResolver
{
    public TechnicalRoleResolution Resolve(
        IEnumerable<long> requestedRoleIds,
        string operationType,
        IEnumerable<TechnicalRole> roles,
        IEnumerable<TechnicalPermission> permissions,
        IEnumerable<TechnicalRolePermission> rolePermissions,
        IEnumerable<TechnicalRoleComposition> roleRelations,
        IEnumerable<TechnicalRoleOperation> roleOperations
    )
    {
        ArgumentNullException.ThrowIfNull(requestedRoleIds);
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(rolePermissions);
        ArgumentNullException.ThrowIfNull(roleRelations);
        ArgumentNullException.ThrowIfNull(roleOperations);

        var normalizedOperationType = NormalizeOperationType(operationType);
        var isRevoke = normalizedOperationType == TechnicalPermissionOperationTypes.Revoke;
        var activeRoles = roles
            .Where(x => !x.IsDeleted && (IsActive(x) || isRevoke))
            .GroupBy(x => x.Id)
            .ToDictionary(x => x.Key, x => x.Single());
        var activePermissions = permissions
            .Where(x => !x.IsDeleted && (IsActive(x) || isRevoke))
            .GroupBy(x => x.Id)
            .ToDictionary(x => x.Key, x => x.Single());
        var activeRolePermissions = rolePermissions
            .Where(x => activeRoles.ContainsKey(x.TechnicalRoleId)
                && activePermissions.ContainsKey(x.TechnicalPermissionId))
            .ToArray();
        var permissionIdsByRole = activeRolePermissions
            .GroupBy(x => x.TechnicalRoleId)
            .ToDictionary(
                x => x.Key,
                x => x.Select(y => y.TechnicalPermissionId).Distinct().OrderBy(y => y).ToArray());
        var activeRelations = roleRelations
            .Where(x => activeRoles.ContainsKey(x.ReceivingTechnicalRoleId)
                && activeRoles.ContainsKey(x.ContributingTechnicalRoleId))
            .ToArray();
        ValidateRelations(activeRelations);
        TechnicalRoleCompositionScopeValidator.Validate(activeRoles, activePermissions, activeRolePermissions, activeRelations);
        var relationsByRole = activeRelations
            .GroupBy(x => x.ReceivingTechnicalRoleId)
            .ToDictionary(
                x => x.Key,
                x => x.OrderBy(y => y.ContributingTechnicalRoleId).ToArray());
        var activeOperations = roleOperations
            .Where(x => IsActive(x)
                && activeRoles.ContainsKey(x.TechnicalRoleId)
                && string.Equals(x.OperationType, normalizedOperationType, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        ValidateOperations(activeRoles, activeOperations);
        var operationsByRole = activeOperations
            .GroupBy(x => x.TechnicalRoleId)
            .ToDictionary(
                x => x.Key,
                x => x.Count() == 1
                    ? x.Single()
                    : throw new InvalidOperationException(
                        $"El Rol Técnico {x.Key} tiene más de una configuración activa para {normalizedOperationType}."));

        var roots = requestedRoleIds.Distinct().OrderBy(x => x).ToArray();
        foreach (var roleId in roots)
        {
            if (!activeRoles.ContainsKey(roleId))
            {
                throw new InvalidOperationException($"El Rol Técnico {roleId} no existe o no está activo.");
            }
        }

        var targets = new Dictionary<(string Kind, long Id), MutableResolvedElement>();
        var capabilities = new Dictionary<long, MutableResolvedElement>();
        var warnings = new HashSet<string>(StringComparer.Ordinal);

        foreach (var rootRoleId in roots)
        {
            ResolveCapabilities(
                rootRoleId,
                new List<TechnicalRoleResolutionStep>(),
                new HashSet<long>(),
                permissionIdsByRole,
                relationsByRole,
                capabilities);
            ResolveTargets(
                rootRoleId,
                new List<TechnicalRoleResolutionStep>(),
                new HashSet<long>(),
                activeRoles,
                permissionIdsByRole,
                relationsByRole,
                operationsByRole,
                targets,
                warnings);

            if (!targets.Values.Any(x => x.RootRoleIds.Contains(rootRoleId)))
            {
                warnings.Add($"El Rol Técnico {rootRoleId} no contiene objetivos ejecutables para {normalizedOperationType}.");
            }
        }

        var resolvedTargets = targets.Values
                .OrderBy(x => x.Kind)
                .ThenBy(x => x.Id)
                .Select(x => x.ToTarget())
                .ToArray();
        var resolvedCapabilities = capabilities.Values
                .OrderBy(x => x.Id)
                .Select(x => x.ToCapability())
                .ToArray();
        var resolvedWarnings = warnings.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var resolutionFingerprint = CreateFingerprint(
            normalizedOperationType,
            roots,
            resolvedTargets,
            resolvedCapabilities,
            resolvedWarnings);

        return new TechnicalRoleResolution(
            normalizedOperationType,
            resolutionFingerprint,
            roots,
            resolvedTargets,
            resolvedCapabilities,
            resolvedWarnings);
    }

    private static void ResolveCapabilities(
        long roleId,
        IReadOnlyList<TechnicalRoleResolutionStep> path,
        HashSet<long> stack,
        IReadOnlyDictionary<long, long[]> permissionIdsByRole,
        IReadOnlyDictionary<long, TechnicalRoleComposition[]> relationsByRole,
        IDictionary<long, MutableResolvedElement> capabilities
    )
    {
        EnterRole(roleId, stack, path);
        var currentPath = Append(path, new TechnicalRoleResolutionStep(roleId, null));

        if (permissionIdsByRole.TryGetValue(roleId, out var permissionIds))
        {
            foreach (var permissionId in permissionIds)
            {
                Add(capabilities, permissionId, TechnicalRoleResolvedKinds.TechnicalPermission, currentPath);
            }
        }

        if (relationsByRole.TryGetValue(roleId, out var relations))
        {
            foreach (var relation in relations)
            {
                var relationPath = AppendComposition(currentPath);
                ResolveCapabilities(
                    relation.ContributingTechnicalRoleId,
                    relationPath,
                    stack,
                    permissionIdsByRole,
                    relationsByRole,
                    capabilities);
            }
        }

        stack.Remove(roleId);
    }

    private static void ResolveTargets(
        long roleId,
        IReadOnlyList<TechnicalRoleResolutionStep> path,
        HashSet<long> stack,
        IReadOnlyDictionary<long, TechnicalRole> roles,
        IReadOnlyDictionary<long, long[]> permissionIdsByRole,
        IReadOnlyDictionary<long, TechnicalRoleComposition[]> relationsByRole,
        IReadOnlyDictionary<long, TechnicalRoleOperation> operationsByRole,
        IDictionary<(string Kind, long Id), MutableResolvedElement> targets,
        ISet<string> warnings
    )
    {
        EnterRole(roleId, stack, path);
        var role = roles[roleId];
        var currentPath = Append(path, new TechnicalRoleResolutionStep(roleId, null));
        var materializationMode = TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode);
        operationsByRole.TryGetValue(roleId, out var operation);
        if (materializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement
            && operation is not null
            && TechnicalRoleOperationConfigurationSources.Normalize(operation.ConfigurationSource)
                == TechnicalRoleOperationConfigurationSources.Disabled)
        {
            warnings.Add($"La operación {operation.OperationType} está deshabilitada para el Rol Técnico {roleId}.");
            stack.Remove(roleId);
            return;
        }

        var configuredScope = operation is not null && !string.IsNullOrWhiteSpace(operation.TargetScope)
            ? operation.TargetScope
            : role.DefaultTargetScope;
        var targetScope = materializationMode == TechnicalRoleMaterializationModes.LogicalContainer
            ? TechnicalRoleOperationTargetScopes.ContentsOnly
            : TechnicalRoleOperationTargetScopes.Normalize(configuredScope);

        if (targetScope is TechnicalRoleOperationTargetScopes.RoleOnly or TechnicalRoleOperationTargetScopes.RoleAndContents)
        {
            Add(targets, (TechnicalRoleResolvedKinds.TechnicalRole, roleId), roleId, TechnicalRoleResolvedKinds.TechnicalRole, currentPath);
        }

        if (targetScope is TechnicalRoleOperationTargetScopes.ContentsOnly or TechnicalRoleOperationTargetScopes.RoleAndContents)
        {
            if (permissionIdsByRole.TryGetValue(roleId, out var permissionIds))
            {
                foreach (var permissionId in permissionIds)
                {
                    Add(targets, (TechnicalRoleResolvedKinds.TechnicalPermission, permissionId), permissionId, TechnicalRoleResolvedKinds.TechnicalPermission, currentPath);
                }
            }

            if (relationsByRole.TryGetValue(roleId, out var relations))
            {
                foreach (var relation in relations)
                {
                    var relationPath = AppendComposition(currentPath);
                    ResolveTargets(
                        relation.ContributingTechnicalRoleId,
                        relationPath,
                        stack,
                        roles,
                        permissionIdsByRole,
                        relationsByRole,
                        operationsByRole,
                        targets,
                        warnings);
                }
            }
        }

        stack.Remove(roleId);
    }

    private static void ValidateRelations(
        IReadOnlyCollection<TechnicalRoleComposition> relations
    )
    {
        var duplicates = relations
            .GroupBy(x => (x.ReceivingTechnicalRoleId, x.ContributingTechnicalRoleId))
            .FirstOrDefault(x => x.Count() > 1);
        if (duplicates is not null)
        {
            throw new InvalidOperationException(
                $"La relación entre los Roles Técnicos {duplicates.Key.ReceivingTechnicalRoleId} y {duplicates.Key.ContributingTechnicalRoleId} está duplicada.");
        }

        foreach (var relation in relations)
        {
            if (relation.ReceivingTechnicalRoleId == relation.ContributingTechnicalRoleId)
            {
                throw new InvalidOperationException($"El Rol Técnico {relation.ReceivingTechnicalRoleId} no puede relacionarse consigo mismo.");
            }

        }
    }

    private static void ValidateOperations(
        IReadOnlyDictionary<long, TechnicalRole> roles,
        IReadOnlyCollection<TechnicalRoleOperation> operations
    )
    {
        foreach (var operation in operations)
        {
            var role = roles[operation.TechnicalRoleId];
            if (TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode)
                == TechnicalRoleMaterializationModes.LogicalContainer)
            {
                throw new InvalidOperationException(
                    $"El Rol Técnico {role.Id} es un contenedor lógico y no admite operaciones propias; sus contenidos se procesan siempre de forma implícita.");
            }

            var source = TechnicalRoleOperationConfigurationSources.Normalize(operation.ConfigurationSource);
            var hasExecutionMode = !string.IsNullOrWhiteSpace(operation.ExecutionMode);
            if (source == TechnicalRoleOperationConfigurationSources.Override)
            {
                if (!hasExecutionMode
                    || operation.ExecutionMode != TechnicalPermissionExecutionModes.Automatic)
                {
                    throw new InvalidOperationException(
                        $"La operación {operation.OperationType} del Rol Técnico {operation.TechnicalRoleId} requiere ejecución automática cuando usa configuración propia.");
                }
            }
            else if (hasExecutionMode)
            {
                throw new InvalidOperationException(
                    $"La operación {operation.OperationType} del Rol Técnico {operation.TechnicalRoleId} no admite modo explícito cuando usa {source}.");
            }

            if (!string.IsNullOrWhiteSpace(operation.TargetScope))
            {
                _ = TechnicalRoleOperationTargetScopes.Normalize(operation.TargetScope);
            }
        }
    }

    private static string CreateFingerprint(
        string operationType,
        IReadOnlyCollection<long> roots,
        IReadOnlyCollection<TechnicalRoleResolvedTarget> targets,
        IReadOnlyCollection<TechnicalRoleEffectiveCapability> capabilities,
        IReadOnlyCollection<string> warnings
    )
    {
        var canonical = new StringBuilder();
        canonical.Append("operation:").Append(operationType).Append('\n');
        canonical.Append("roots:").AppendJoin(',', roots.OrderBy(x => x)).Append('\n');

        foreach (var target in targets.OrderBy(x => x.TargetKind, StringComparer.Ordinal).ThenBy(x => x.TargetId))
        {
            canonical.Append("target:").Append(target.TargetKind).Append(':').Append(target.TargetId).Append('\n');
            AppendPaths(canonical, target.Paths);
        }

        foreach (var capability in capabilities.OrderBy(x => x.TechnicalPermissionId))
        {
            canonical.Append("capability:").Append(capability.TechnicalPermissionId).Append('\n');
            AppendPaths(canonical, capability.Paths);
        }

        foreach (var warning in warnings.OrderBy(x => x, StringComparer.Ordinal))
        {
            canonical.Append("warning:").Append(warning).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString())))
            .ToLowerInvariant();
    }

    private static void AppendPaths(
        StringBuilder canonical,
        IEnumerable<IReadOnlyList<TechnicalRoleResolutionStep>> paths
    )
    {
        foreach (var path in paths.Select(CreatePathKey).OrderBy(x => x, StringComparer.Ordinal))
        {
            canonical.Append("path:").Append(path).Append('\n');
        }
    }

    private static string CreatePathKey(
        IEnumerable<TechnicalRoleResolutionStep> path
    )
    {
        return string.Join("/", path.Select(x => $"{x.TechnicalRoleId}:{x.RelationKindToNext}"));
    }

    private static void EnterRole(
        long roleId,
        ISet<long> stack,
        IReadOnlyList<TechnicalRoleResolutionStep> path
    )
    {
        if (stack.Add(roleId))
        {
            return;
        }

        var cycle = string.Join(" -> ", path.Select(x => x.TechnicalRoleId).Append(roleId));
        throw new InvalidOperationException($"La composición de Roles Técnicos contiene un ciclo: {cycle}.");
    }

    private static string NormalizeOperationType(
        string? value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException("Debe indicar la operación que se desea resolver.");
        }

        return value.Trim() switch
        {
            var candidate when candidate.Equals(TechnicalPermissionOperationTypes.Query, StringComparison.OrdinalIgnoreCase) => TechnicalPermissionOperationTypes.Query,
            var candidate when candidate.Equals(TechnicalPermissionOperationTypes.Grant, StringComparison.OrdinalIgnoreCase) => TechnicalPermissionOperationTypes.Grant,
            var candidate when candidate.Equals(TechnicalPermissionOperationTypes.Revoke, StringComparison.OrdinalIgnoreCase) => TechnicalPermissionOperationTypes.Revoke,
            var candidate when candidate.Equals(TechnicalPermissionOperationTypes.Verify, StringComparison.OrdinalIgnoreCase) => TechnicalPermissionOperationTypes.Verify,
            var candidate when candidate.Equals(TechnicalPermissionOperationTypes.Rollback, StringComparison.OrdinalIgnoreCase) => TechnicalPermissionOperationTypes.Rollback,
            _ => throw new InvalidOperationException("La operación indicada no es válida para un Rol Técnico.")
        };
    }

    private static bool IsActive(
        TechnicalRole entity
    )
    {
        return !entity.IsDeleted && IsActiveStatus(entity.Status);
    }

    private static bool IsActive(
        TechnicalPermission entity
    )
    {
        return !entity.IsDeleted && IsActiveStatus(entity.Status);
    }

    private static bool IsActive(
        TechnicalRoleOperation entity
    )
    {
        return !entity.IsDeleted && IsActiveStatus(entity.Status);
    }

    private static bool IsActiveStatus(
        string? status
    )
    {
        return string.IsNullOrWhiteSpace(status) || status.Equals("Active", StringComparison.OrdinalIgnoreCase) || status.Equals("Activo", StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<TechnicalRoleResolutionStep> Append(
        IReadOnlyList<TechnicalRoleResolutionStep> path,
        TechnicalRoleResolutionStep step
    )
    {
        return path.Append(step).ToArray();
    }

    private static IReadOnlyList<TechnicalRoleResolutionStep> AppendComposition(
        IReadOnlyList<TechnicalRoleResolutionStep> path
    )
    {
        var result = path.ToArray();
        var last = result[^1];
        // El campo se conserva en la evidencia para leer caminos históricos; toda relación nueva es composición.
        result[^1] = last with { RelationKindToNext = "Contains" };
        return result;
    }

    private static void Add(
        IDictionary<long, MutableResolvedElement> destination,
        long id,
        string kind,
        IReadOnlyList<TechnicalRoleResolutionStep> path
    )
    {
        if (!destination.TryGetValue(id, out var element))
        {
            element = new MutableResolvedElement(kind, id);
            destination.Add(id, element);
        }

        element.AddPath(path);
    }

    private static void Add(
        IDictionary<(string Kind, long Id), MutableResolvedElement> destination,
        (string Kind, long Id) key,
        long id,
        string kind,
        IReadOnlyList<TechnicalRoleResolutionStep> path
    )
    {
        if (!destination.TryGetValue(key, out var element))
        {
            element = new MutableResolvedElement(kind, id);
            destination.Add(key, element);
        }

        element.AddPath(path);
    }

    private sealed class MutableResolvedElement(
        string kind,
        long id
    )
    {
        private readonly List<IReadOnlyList<TechnicalRoleResolutionStep>> _paths = [];
        private readonly HashSet<string> _pathKeys = new(StringComparer.Ordinal);

        public string Kind { get; } = kind;
        public long Id { get; } = id;
        public IReadOnlySet<long> RootRoleIds => _paths.Select(x => x[0].TechnicalRoleId).ToHashSet();

        public void AddPath(
            IReadOnlyList<TechnicalRoleResolutionStep> path
        )
        {
            var key = CreatePathKey(path);
            if (_pathKeys.Add(key))
            {
                _paths.Add(path);
            }
        }

        public TechnicalRoleResolvedTarget ToTarget()
        {
            return new(Kind, Id, _paths.ToArray());
        }

        public TechnicalRoleEffectiveCapability ToCapability()
        {
            return new(Id, _paths.ToArray());
        }
    }
}
