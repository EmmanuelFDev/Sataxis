using SATAxis.Application.Auth;
using System.Linq.Expressions;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

/// <summary>Nombres de operaciones; nunca se obtienen de mensajes de progreso o de error.</summary>
public static class AccessTaskOperationLabels
{
    private static readonly IReadOnlyDictionary<string, string> Entities = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["AccessDeviation"] = "Desvío de acceso",
        ["CertificationItem"] = "Ítem de Certificación",
        ["Company"] = "Empresa",
        ["OrganizationUnit"] = "Unidad Organizativa", ["OrganizationUnitPosition"] = "Posición de Unidad Organizativa",
        ["OrganizationUnitType"] = "Tipo de Unidad Organizativa", ["BusinessProcess"] = "Proceso de Negocio",
        ["CostCenter"] = "Centro de Costo", ["Position"] = "Posición", ["LaborRole"] = "Rol Laboral", ["Person"] = "Persona",
        ["TechnicalPlatform"] = "Plataforma Técnica", ["BusinessApplication"] = "Aplicación",
        ["BusinessApplicationConnector"] = "Conector de Aplicación", ["Connector"] = "Conector",
        ["TechnicalConnection"] = "Conexión Técnica", ["Account"] = "Cuenta", ["AccountTechnicalConnection"] = "Conexión de Cuenta",
        ["TechnicalRole"] = "Rol Técnico", ["TechnicalPermission"] = "Permiso Técnico",
        ["PersonOrganizationalAssignment"] = "Asignación Organizativa", ["PositionLaborRole"] = "Rol Laboral de Posición",
        ["OrganizationUnitPositionLaborRole"] = "Rol Laboral contextual",
        ["PersonAdditionalLaborRoleAssignment"] = "Rol Laboral adicional",
        ["AgileTribe"] = "Tribu", ["AgileSquad"] = "Squad", ["AgileChapter"] = "Chapter", ["AgileGuild"] = "Guild",
        ["AgileRole"] = "Rol Agile", ["AgileStructureRoleConfiguration"] = "Configuración de Rol Agile",
        ["PersonAgileRoleAssignment"] = "Asignación Agile", ["ScheduledJob"] = "Proceso Programado",
        ["ReportDefinition"] = "Definición de Reporte", ["CertificationCampaign"] = "Campaña de Certificación",
        ["MatrixGroup"] = "Grupo de Modelos", ["MatrixTemplate"] = "Plantilla de Modelo", ["SecurityMatrix"] = "Modelo de Seguridad",
        ["AccessPolicyException"] = "Excepción de Acceso", ["SoDRule"] = "Regla de Incompatibilidad",
        ["SysUser"] = "Usuario del sistema", ["SysGroup"] = "Grupo del sistema", ["SysRole"] = "Rol del sistema"
    };

    private static readonly IReadOnlyDictionary<string, string> AccessLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [ExecutionOperationTypes.Grant] = "Otorgar acceso", [ExecutionOperationTypes.Revoke] = "Revocar acceso",
        ["GovernedPermissionGrant"] = "Otorgar Permiso Técnico", ["GovernedPermissionRevoke"] = "Revocar Permiso Técnico",
        ["GovernedRoleGrant"] = "Otorgar Rol Técnico", ["GovernedRoleRevoke"] = "Revocar Rol Técnico",
        ["AutomaticPermissionGrant"] = "Otorgar Permiso Técnico", ["AutomaticPermissionRevoke"] = "Revocar Permiso Técnico",
        ["AutomaticRoleGrant"] = "Otorgar Rol Técnico", ["AutomaticRoleRevoke"] = "Revocar Rol Técnico",
        ["GrantTechnicalPermission"] = "Otorgar Permiso Técnico", ["RevokeTechnicalPermission"] = "Revocar Permiso Técnico",
        ["GrantTechnicalRole"] = "Otorgar Rol Técnico", ["RevokeTechnicalRole"] = "Revocar Rol Técnico",
        ["GovernedAccountResolveOrLink"] = "Verificar identidad externa", ["GovernedAccountCreate"] = "Crear Cuenta",
        ["GovernedApplicationConnectorAccountRecipientSynchronization"] = "Sincronizar acceso de la Aplicación",
        [AccessRemediationTypes.RecipientClosureVerification] = "Verificar ausencia para retirar el vínculo",
        ["ExternalIdentityConflict"] = "Revisar identidad externa", ["ManualGrant"] = "Otorgar acceso",
        ["ManualRevoke"] = "Revocar acceso", ["ManualReview"] = "Revisar acceso",
        ["RevokeDirectPermission"] = "Revocar Permiso Técnico directo", ["RevokeDirectRole"] = "Revocar Rol Técnico directo",
        ["RemoveDirectAccount"] = "Eliminar Cuenta técnica directa", ["ReconcileObservedAccess"] = "Reconciliar acceso observado",
        ["UnauthorizedAccess"] = "Revisar acceso indebido", ["MissingRequiredAccess"] = "Revisar acceso faltante",
        ["OrphanAccount"] = "Revisar Cuenta", ["TerminatedUserWithAccess"] = "Revisar baja con acceso",
        ["UnknownExternalAccess"] = "Revisar acceso externo", ["UnknownExternalUser"] = "Revisar Cuenta externa",
        ["MatrixMismatch"] = "Revisar acceso fuera del perfil", ["ManualReviewRequired"] = "Revisar acceso",
        ["MissingRecipientAccount"] = "Definir Cuenta receptora", ["UnverifiedExternalIdentity"] = "Verificar identidad externa",
        ["AmbiguousRecipientAccount"] = "Revisar Cuenta receptora", ["SoDViolation"] = "Revisar incompatibilidad"
    };

    /// <summary>
    /// Catálogo cerrado de acciones que puede almacenar una solicitud de aprobación.
    /// Es la fuente de opciones del filtro de reportes; nunca se deriva de las filas paginadas.
    /// </summary>
    public static IReadOnlyList<string> ApprovalFilterOptions { get; } = ModelBusinessActionCatalog.All
        .Where(action => !UnavailableModelResources.Contains(action.EntityType))
        .Select(action => Model(string.Empty, action.OperationType, action.EntityType))
        .Concat(AccessLabels.Values)
        .Concat(new[] { ExecutionOperationTypes.Grant, ExecutionOperationTypes.Revoke }
            .Select(operation => Model(string.Empty, operation, nameof(CertificationItem))))
        .Concat([
            "Sincronizar modelo de acceso",
            "Extender vigencia de asignación Agile",
            "Vencer asignación Agile",
            "Registrar programación Agile autorizada",
            "Vencer fuentes justificantes de acceso técnico"
        ])
        .Where(label => !string.IsNullOrWhiteSpace(label))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(label => label, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("es"), true))
        .ToArray();

    public static string ModelFromPayload(string jobType, string operationType, string entityType, string payloadJson, string? fallback = null)
    {
        if (string.IsNullOrWhiteSpace(payloadJson)) return Model(jobType, operationType, entityType, fallback: fallback);
        try
        {
            return ReadModelFromPayload(jobType, operationType, entityType, payloadJson, fallback);
        }
        catch (JsonException)
        {
            return Model(jobType, operationType, entityType, fallback: fallback);
        }
    }

    /// <summary>
    /// Título de entidad para tablas que ya presentan las acciones en una columna separada.
    /// Sólo compacta conjuntos de una misma entidad cuando alguna acción usa la etiqueta
    /// técnica «acción · entidad»; los títulos funcionales habituales se conservan.
    /// </summary>
    public static string ModelTaskDisplayTitleFromPayload(
        string jobType,
        string operationType,
        string entityType,
        string payloadJson,
        string operationLabel)
    {
        try
        {
            if (AccountCreationAction(jobType, operationType, entityType, payloadJson) is { } accountPlan)
                return accountPlan.Title;
            var scopes = ReadModelScopes(operationType, entityType, payloadJson);
            var actions = scopes
                .Select(scope => ModelBusinessActionCatalog.Find(scope.EntityType, scope.OperationType))
                .Where(action => action is not null)
                .Cast<ModelBusinessActionDefinition>()
                .ToArray();
            var entityLabels = actions.Select(action => action.EntityLabel)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var hasSeparatedCatalogAction = scopes.Any(scope =>
            {
                var action = ModelBusinessActionCatalog.Find(scope.EntityType, scope.OperationType);
                return action is not null && string.Equals(
                    Model(jobType, scope.OperationType, scope.EntityType, entityType),
                    $"{action.OperationLabel} · {action.EntityLabel}",
                    StringComparison.Ordinal);
            });

            return hasSeparatedCatalogAction && entityLabels.Length == 1
                ? entityLabels[0]
                : operationLabel;
        }
        catch (JsonException)
        {
            return operationLabel;
        }
    }

    private static string ReadModelFromPayload(string jobType, string operationType, string entityType, string payloadJson, string? fallback)
        => AccountCreationAction(jobType, operationType, entityType, payloadJson)?.Title
            ?? JoinActions(ReadModelScopes(operationType, entityType, payloadJson)
                .Select(scope => Model(jobType, scope.OperationType, scope.EntityType, entityType, fallback)).ToArray());

    private static (string Title, string Action)? AccountCreationAction(
        string jobType, string operationType, string entityType, string payloadJson)
    {
        if (jobType != ExecutionQueueTypes.AccessModelReconciliation
            || entityType is not (nameof(Person) or nameof(Account)) || string.IsNullOrWhiteSpace(payloadJson)) return null;
        using var document = JsonDocument.Parse(payloadJson);
        var payload = document.RootElement;
        if (payload.ValueKind != JsonValueKind.Object
            || !payload.TryGetProperty("operationVariant", out var variant)
            || variant.ValueKind != JsonValueKind.String || variant.GetString() != "AccountCreationPlan"
            || !payload.TryGetProperty("governanceEntityType", out var governance)
            || governance.ValueKind != JsonValueKind.String || governance.GetString() != nameof(Account)) return null;
        var operations = ReadModelScopes(operationType, entityType, payloadJson).Select(scope => scope.OperationType).ToArray();
        if (operations.Length == 0 || operations.Any(operation => operation is not
                (ExecutionOperationTypes.Create or ExecutionOperationTypes.UpdateConnectors))) return null;
        var creates = operations.Contains(ExecutionOperationTypes.Create);
        var links = operations.Contains(ExecutionOperationTypes.UpdateConnectors);
        return creates && links ? ("Crear Cuentas lógicas y vincular Cuentas receptoras", "Creación y vinculación de Cuentas")
            : creates ? ("Crear Cuenta lógica", "Creación de Cuenta lógica")
            : ("Vincular Cuenta receptora", "Vinculación de Cuenta receptora");
    }

    /// <summary>Etiqueta breve compartida; los títulos de revisión conservan el contexto completo.</summary>
    public static string? CompoundActionFromPayload(string jobType, string operationType, string entityType, string payloadJson)
    {
        var relationshipAction = RelationshipAction(jobType, operationType, entityType, payloadJson);
        if (relationshipAction is not null) return relationshipAction;
        if (string.IsNullOrWhiteSpace(payloadJson))
            return HasCompactSingleAction(operationType) ? Action(jobType, operationType, entityType) : null;
        try
        {
            if (AccountCreationAction(jobType, operationType, entityType, payloadJson) is { } accountPlan)
                return accountPlan.Action;
            var scopes = ReadModelScopes(operationType, entityType, payloadJson);
            if (scopes.Count < 2)
            {
                if (scopes.Count != 1) return null;
                relationshipAction = RelationshipAction(
                    jobType, scopes[0].OperationType, scopes[0].EntityType, payloadJson);
                return relationshipAction ?? (HasCompactSingleAction(scopes[0].OperationType)
                    ? Action(jobType, scopes[0].OperationType, scopes[0].EntityType) : null);
            }
            if (scopes.Select(scope => scope.EntityType).Distinct().Count() > 1
                && !scopes.All(scope => IsSystemSecurityOperation(scope.OperationType)))
                return JoinActions(scopes.Select(scope => Model(jobType, scope.OperationType, scope.EntityType, entityType)).ToArray());
            return JoinActions(scopes.Select(scope => Action(jobType, scope.OperationType, scope.EntityType)).ToArray());
        }
        catch (JsonException) { return null; }
    }

    private static string? RelationshipAction(string jobType, string operationType, string entityType, string payloadJson)
    {
        var organizationalAction = PersonOrganizationalOperationPresentation.ActionLabel(
            entityType, jobType, operationType, payloadJson);
        if (organizationalAction is not null) return organizationalAction;
        return entityType == nameof(PersonAdditionalLaborRoleAssignment)
            && operationType == ExecutionOperationTypes.Delete ? "Retiro" : null;
    }

    public static string Action(string jobType, string operationType, string entityType) => operationType switch
    {
        "Create" => "Creación", "UpdateAttributes" => "Edición", "Activate" => "Activación",
        "Deactivate" => "Desactivación", "Delete" => "Eliminación", "ChangeTechnicalComposition" => "Composición",
        "RunManually" => "Ejecución manual",
        "AssignRelation" => "Asignación", "RemoveRelation" => "Retiro", "Expire" => "Expiración",
        "Grant" => "Concesión", "Revoke" => "Revocación", "ExtendValidity" => "Prórroga",
        "Reconcile" => "Reconciliación", "RotateCredentials" => "Cambio de credenciales",
        "UpdateSystemRoles" => "Roles", "UpdateSystemGroups" => "Grupos",
        "UpdateSystemAssignments" => "Membresías", "UpdateSystemPermissions" => "Permisos",
        "UpdateConnectors" => "Conectores",
        _ => Model(jobType, operationType, entityType)
    };

    private static bool HasCompactSingleAction(string operationType) =>
        IsSystemSecurityOperation(operationType) || operationType == "UpdateConnectors";

    private static bool IsSystemSecurityOperation(string operationType) => operationType is
        "UpdateSystemRoles" or "UpdateSystemGroups" or "UpdateSystemAssignments" or "UpdateSystemPermissions";

    private static IReadOnlyList<ModelChangePolicyScope> ReadModelScopes(string operationType, string entityType, string payloadJson)
    {
        using var document = JsonDocument.Parse(payloadJson);
        var payload = document.RootElement;
        if (payload.ValueKind != JsonValueKind.Object) return [new(entityType, operationType)];
        if (payload.TryGetProperty("businessPolicyScopes", out var scopes) && scopes.ValueKind == JsonValueKind.Array)
        {
            var frozen = scopes.Deserialize<ModelChangePolicyScope[]>(new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
            var known = frozen.Where(scope => scope is not null && ModelBusinessActionCatalog.Find(scope.EntityType, scope.OperationType) is not null).ToArray();
            if (known.Length > 0) return ModelBusinessActionCatalog.DistinctScopes(known);
        }
        var governance = payload.TryGetProperty("governanceEntityType", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
        var ownerType = string.IsNullOrWhiteSpace(governance) ? entityType : governance;
        var operations = payload.TryGetProperty("operationTypes", out var declared) && declared.ValueKind == JsonValueKind.Array
            ? declared.Deserialize<string[]>() ?? [] : [];
        var result = operations.Where(operation => ExecutionOperationTypes.All.Contains(operation))
            .Distinct(StringComparer.Ordinal).Select(operation => new ModelChangePolicyScope(ownerType, operation)).ToArray();
        return result.Length > 0 ? result : [new(ownerType, operationType)];
    }

    private static string JoinActions(IReadOnlyList<string> actions)
    {
        var labels = actions.Select((label, index) => index == 0 ? label : char.ToLowerInvariant(label[0]) + label[1..]).ToArray();
        return labels.Length < 2 ? labels[0] : string.Join(", ", labels[..^1]) + " y " + labels[^1];
    }

    public static string Model(string jobType, string operationType, string entityType, string? sourceEntityType = null, string? fallback = null)
    {
        // El Ítem comparte la política del Desvío, pero conserva su origen en los textos.
        if (sourceEntityType == nameof(CertificationItem) && entityType == nameof(AccessDeviation))
            entityType = sourceEntityType;
        if (entityType == nameof(CertificationItem) && operationType is ExecutionOperationTypes.Grant or ExecutionOperationTypes.Revoke)
            return $"{Access(operationType)} · {Entities[nameof(CertificationItem)]}";
        if (entityType == nameof(AccessDeviation) && ModelBusinessActionCatalog.Find(entityType, operationType) is { } deviationAction)
            return $"{deviationAction.OperationLabel} · {deviationAction.EntityLabel}";
        if (entityType.StartsWith("AgileStartAuthorization:", StringComparison.Ordinal)) return "Registrar programación Agile autorizada";
        if (entityType == "TechnicalAccessExpiration") return "Vencer fuentes justificantes de acceso técnico";
        if (entityType == nameof(Account) && operationType == ExecutionOperationTypes.AssignRelation) return "Vincular destinatarios de la Cuenta";
        if (entityType == nameof(Account) && operationType == ExecutionOperationTypes.RemoveRelation) return "Retirar destinatarios de la Cuenta";
        if ((jobType is ExecutionQueueTypes.AccessModelReconciliation or ExecutionQueueTypes.AccessModelPersonReconciliation)
            && operationType == ExecutionOperationTypes.Reconcile)
            return "Sincronizar modelo de acceso";
        if (jobType == ExecutionQueueTypes.AgilePersonLifecycle && entityType.StartsWith("AgileExpiration:", StringComparison.Ordinal))
            return operationType == ExecutionOperationTypes.ExtendValidity ? "Extender vigencia de asignación Agile" : "Vencer asignación Agile";
        var scope = ModelBusinessActionScopes.Resolve(new(entityType, operationType));
        if (ModelBusinessActionCatalog.Find(scope.EntityType, scope.OperationType) is { } action
            && (scope.EntityType != entityType || scope.OperationType != operationType
                || operationType is not ("Create" or "UpdateAttributes" or "Activate" or "Deactivate" or "Delete"
                    or "Move" or "RotateCredentials" or "Grant" or "Revoke" or "PublishVersion" or "ExtendValidity")))
            return $"{action.OperationLabel} · {action.EntityLabel}";
        var entity = Entities.GetValueOrDefault(entityType) ?? "modelo de acceso";
        return operationType switch
        {
            ExecutionOperationTypes.Create => $"Crear {entity}", ExecutionOperationTypes.UpdateAttributes => $"Actualizar {entity}",
            ExecutionOperationTypes.RotateCredentials => $"Cambiar credenciales de {entity}",
            ExecutionOperationTypes.Move => $"Mover {entity}", ExecutionOperationTypes.Activate => $"Activar {entity}",
            ExecutionOperationTypes.Deactivate => $"Desactivar {entity}", ExecutionOperationTypes.Expire => $"Vencer {entity}",
            ExecutionOperationTypes.Delete => $"Eliminar {entity}", ExecutionOperationTypes.AssignRelation => $"Asignar {entity}",
            ExecutionOperationTypes.RemoveRelation => $"Retirar {entity}",
            ExecutionOperationTypes.ChangeTechnicalComposition => $"Cambiar composición de {entity}",
            ExecutionOperationTypes.Reconcile => $"Reconciliar {entity}", ExecutionOperationTypes.Grant => $"Otorgar {entity}",
            ExecutionOperationTypes.Revoke => $"Revocar {entity}", ExecutionOperationTypes.Query => $"Consultar {entity}",
            ExecutionOperationTypes.Verify => $"Verificar {entity}", ExecutionOperationTypes.PublishVersion => $"Publicar versión de {entity}",
            ExecutionOperationTypes.ExtendValidity => $"Extender vigencia de {entity}",
            _ => fallback is null ? "Cambio de modelo" : ExecutionQueueOperationLabels.TranslateOperation(operationType) ?? fallback
        };
    }

    /// <summary>
    /// Convierte la acción imperativa usada por formularios y trazas en un
    /// nombre de acontecimiento apto para el título de una notificación.
    /// Sólo transforma operaciones conocidas sobre entidades del catálogo;
    /// los títulos funcionales libres se conservan sin intentar adivinarlos.
    /// </summary>
    public static string Result(string operationLabel)
    {
        if (operationLabel == "Sincronizar modelo de acceso") return "Sincronización del modelo de acceso";
        if (operationLabel == "Extender vigencia de asignación Agile") return "Extensión de vigencia de asignación Agile";
        if (operationLabel == "Vencer asignación Agile") return "Vencimiento de asignación Agile";

        var transformations = new (string Action, string Result)[]
        {
            ("Crear ", "Creación de "), ("Actualizar ", "Actualización de "),
            ("Mover ", "Movimiento de "), ("Activar ", "Activación de "),
            ("Desactivar ", "Desactivación de "), ("Vencer ", "Vencimiento de "),
            ("Eliminar ", "Eliminación de "), ("Asignar ", "Asignación de "),
            ("Retirar ", "Retiro de "), ("Cambiar composición de ", "Cambio de composición de "),
            ("Reconciliar ", "Reconciliación de "), ("Otorgar ", "Otorgamiento de "),
            ("Revocar ", "Revocación de "), ("Consultar ", "Consulta de "),
            ("Verificar ", "Verificación de "), ("Publicar versión de ", "Publicación de versión de "),
            ("Extender vigencia de ", "Extensión de vigencia de ")
        };
        foreach (var (action, result) in transformations)
        {
            if (!operationLabel.StartsWith(action, StringComparison.Ordinal)) continue;
            var entity = operationLabel[action.Length..];
            if (!Entities.Values.Contains(entity, StringComparer.OrdinalIgnoreCase)) return operationLabel;
            var sentenceEntity = entity.ToLowerInvariant()
                .Replace(" agile", " Agile", StringComparison.Ordinal)
                .Replace("sod", "SoD", StringComparison.Ordinal);
            return result + sentenceEntity;
        }
        return operationLabel;
    }

    public static string Access(string? remediationType)
        => FindAccess(remediationType) ?? "Operación de acceso";

    internal static string? FindAccess(string? remediationType)
        => remediationType is null ? null : AccessLabels.GetValueOrDefault(remediationType);

    // Un único catálogo sirve tanto al DTO como al CASE SQL usado antes de paginar.
    public static Expression<Func<AccessRemediationTask, string>> AccessSortLabel { get; } = BuildAccessSortLabel();

    private static Expression<Func<AccessRemediationTask, string>> BuildAccessSortLabel()
    {
        Expression<Func<AccessRemediationTask, string>> type = task => task.RemediationType.ToLower();
        Expression body = Expression.Constant("Operación de acceso");
        foreach (var pair in AccessLabels)
            body = Expression.Condition(Expression.Equal(type.Body, Expression.Constant(pair.Key.ToLowerInvariant())),
                Expression.Constant(pair.Value), body);
        return Expression.Lambda<Func<AccessRemediationTask, string>>(body, type.Parameters);
    }
}
