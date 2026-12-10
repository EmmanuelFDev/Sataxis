using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Proyecta las fotografías de la propuesta; nunca publica el JSON técnico ni los secretos.</summary>
internal static partial class ModelChangeReviewProjection
{
    private static readonly Dictionary<string, string> Fields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["requestedOperation"] = "Operación solicitada", ["applicationScope"] = "Alcance de Aplicaciones", ["jobType"] = "Tipo de proceso",
        ["code"] = "Código", ["name"] = "Nombre", ["description"] = "Descripción", ["detail"] = "Detalle",
        ["legalName"] = "Razón social", ["taxId"] = "Identificación fiscal",
        ["domainName"] = "Dominio", ["accountType"] = "Tipo de cuenta",
        ["isOrphan"] = "Huérfana", ["isTechnical"] = "Técnica",
        ["requiresEvidence"] = "Requiere evidencia", ["appliesToGrant"] = "Aplica a otorgamiento",
        ["appliesToRevoke"] = "Aplica a revocación", ["minimumCriticality"] = "Criticidad mínima",
        ["connectorType"] = "Tipo de conector", ["technicalAction"] = "Acción técnica",
        ["firstName"] = "Nombres", ["lastName"] = "Apellidos", ["fullName"] = "Nombre completo", ["employeeNumber"] = "Legajo",
        ["documentNumber"] = "Documento", ["employmentType"] = "Tipo de contratación", ["employmentStatus"] = "Estado laboral",
        ["hireDate"] = "Fecha de ingreso", ["terminationDate"] = "Fecha de egreso", ["notes"] = "Notas",
        ["username"] = "Nombre de usuario", ["email"] = "Correo electrónico", ["status"] = "Estado",
        ["displayName"] = "Nombre visible", ["matrixType"] = "Tipo de Matriz",
        ["internalName"] = "Nombre interno", ["fieldType"] = "Tipo de Campo", ["isRequired"] = "Obligatorio", ["sortOrder"] = "Orden",
        ["isActive"] = "Activo", ["isDeleted"] = "Eliminado", ["criticality"] = "Criticidad",
        ["groupSource"] = "Origen del Grupo", ["externalAccountName"] = "Nombre de Cuenta externa",
        ["sysMenuPermissionsJson"] = "Permisos de menú",
        ["certificationFrequency"] = "Frecuencia de certificación", ["type"] = "Tipo",
        ["validFrom"] = "Vigencia desde", ["validTo"] = "Vigencia hasta", ["expiresAt"] = "Vencimiento",
        ["expirationAt"] = "Vencimiento", ["startDate"] = "Fecha de inicio", ["endDate"] = "Fecha de fin",
        ["effectiveFrom"] = "Vigencia desde", ["effectiveTo"] = "Vigencia hasta",
        ["versionNumber"] = "Versión", ["rowCount"] = "Cantidad de filas", ["isBaseline"] = "Baseline vigente",
        ["startAt"] = "Fecha programada", ["schedule"] = "Agenda", ["recurrenceStatus"] = "Estado de recurrencia",
        ["recurrenceFrequency"] = "Frecuencia de recurrencia", ["recurrenceWeekDay"] = "Día de la semana",
        ["recurrenceDayMode"] = "Tipo de día", ["recurrenceDayOfMonth"] = "Día del mes", ["recurrenceWeekOrdinal"] = "Semana del mes",
        ["recurrenceMonthInterval"] = "Intervalo de meses", ["recurrenceMonth"] = "Mes", ["recurrenceStartLocal"] = "Inicio de recurrencia",
        ["recurrenceEndLocalDate"] = "Fin de recurrencia", ["recurrenceMaxOccurrences"] = "Ocurrencias máximas",
        ["recurrenceRevision"] = "Revisión de recurrencia", ["recurrenceGeneratedOccurrences"] = "Ocurrencias generadas",
        ["nextOccurrenceAt"] = "Próxima ocurrencia",
        ["manualExecutionRequested"] = "Ejecución manual adicional", ["isEnabled"] = "Habilitado",
        ["readOnlyMode"] = "Sólo lectura", ["supportsRemediation"] = "Permite remediación",
        ["mode"] = "Modo de operación", ["recipientRetentionMode"] = "Regla de retención de destinatarios",
        ["effectiveMode"] = "Retención efectiva", ["operationReasonMode"] = "Motivo de la operación",
        ["scope"] = "Alcance", ["scopeDefinition"] = "Alcance", ["orientation"] = "Orientación",
        ["category"] = "Categoría", ["queryType"] = "Tipo de consulta", ["defaultFormat"] = "Formato predeterminado",
        ["scheduleType"] = "Tipo de programación", ["jobType"] = "Tipo de proceso",
        ["action"] = "Acción", ["technicalAction"] = "Acción técnica", ["connectorType"] = "Tipo de Conector",
        ["accessRight"] = "Derecho de acceso", ["materializationMode"] = "Materialización",
        ["defaultTargetScope"] = "Ámbito predeterminado", ["targetScope"] = "Ámbito de destino",
        ["resourceType"] = "Tipo de recurso", ["externalReference"] = "Referencia externa",
        ["externalReferenceType"] = "Tipo de referencia externa", ["externalScope"] = "Ámbito externo",
        ["externalAccountId"] = "Identificador externo de Cuenta", ["externalAccountIdType"] = "Tipo de identificador externo",
        ["externalApplicationIdentifier"] = "Identificador externo de Aplicación", ["resourcePath"] = "Ruta del recurso",
        ["shared"] = "Compartido", ["operationType"] = "Operación", ["operationTypes"] = "Operaciones",
        ["executionMode"] = "Modo de ejecución",
        ["configurationSource"] = "Origen de configuración", ["timeoutSeconds"] = "Tiempo máximo (segundos)",
        ["maxRetries"] = "Reintentos máximos", ["idempotencyMode"] = "Idempotencia",
        ["isPrimary"] = "Principal", ["isMain"] = "Principal", ["allocationPercentage"] = "Asignación (%)",
        ["assignmentSource"] = "Origen de la asignación", ["closureReason"] = "Motivo de cierre",
        ["effectiveAt"] = "Fecha efectiva", ["returnAt"] = "Retorno previsto", ["transitionAt"] = "Fecha de transición",
        ["appliedAt"] = "Fecha de aplicación", ["reason"] = "Motivo", ["enabled"] = "Habilitado",
        ["externalKey"] = "Clave externa", ["externalName"] = "Nombre externo",
        ["allowRequesterSelfApproval"] = "Permite autoaprobación", ["requiredApprovalCount"] = "Aprobaciones requeridas",
        ["isMainAccount"] = "Cuenta principal", ["isPrivileged"] = "Cuenta privilegiada", ["selectionSource"] = "Origen de selección",
        ["environment"] = "Ambiente", ["objective"] = "Objetivo", ["structureType"] = "Tipo de estructura",
        ["incompatibilityType"] = "Tipo de incompatibilidad", ["definitionSource"] = "Origen de definición",
        ["severity"] = "Severidad", ["requiresAccessException"] = "Requiere excepción de acceso",
        ["justification"] = "Justificación", ["revocationReason"] = "Motivo de revocación",
        ["evidenceReference"] = "Referencia de evidencia", ["source"] = "Origen",
        ["host"] = "Servidor", ["server"] = "Servidor", ["port"] = "Puerto", ["database"] = "Base de datos",
        ["domain"] = "Dominio", ["baseDn"] = "Base de búsqueda", ["useSsl"] = "Usa SSL",
    };

    private static readonly Dictionary<string, string> References = new(StringComparer.OrdinalIgnoreCase)
    {
        ["personId"] = "Identidad", ["responsiblePersonId"] = "Responsable", ["functionalOwnerPersonId"] = "Responsable funcional",
        ["technicalOwnerPersonId"] = "Responsable técnico", ["companyId"] = "Empresa", ["costCenterId"] = "Centro de Costo",
        ["ownerPersonId"] = "Responsable", ["securityOwnerPersonId"] = "Responsable de seguridad",
        ["productOwnerPersonId"] = "Responsable de producto", ["technicalLeadPersonId"] = "Líder técnico",
        ["tribeOwnerPersonId"] = "Tribe Owner", ["chapterLeadPersonId"] = "Chapter Lead", ["communityLeadPersonId"] = "Community Lead",
        ["sponsorOrganizationUnitId"] = "Unidad patrocinadora", ["parentOrganizationUnitId"] = "Unidad superior",
        ["tribeId"] = "Tribe", ["squadId"] = "Squad", ["chapterId"] = "Chapter", ["guildId"] = "Guild",
        ["currentMainAccountId"] = "Cuenta principal actual", ["applicationId"] = "Aplicación",
        ["firstTechnicalRoleId"] = "Primer Rol Técnico", ["secondTechnicalRoleId"] = "Segundo Rol Técnico",
        ["firstTechnicalPermissionId"] = "Primer Permiso Técnico", ["secondTechnicalPermissionId"] = "Segundo Permiso Técnico",
        ["organizationUnitId"] = "Unidad Organizativa", ["organizationUnitTypeId"] = "Tipo de Unidad Organizativa",
        ["parentId"] = "Unidad superior", ["positionId"] = "Posición Laboral", ["laborRoleId"] = "Rol Laboral",
        ["agileRoleId"] = "Rol Agile", ["functionalOwnerId"] = "Responsable funcional",
        ["sysRoleId"] = "Rol de acceso del Sistema",
        ["sysGroupId"] = "Grupo de acceso del Sistema",
        ["sysUserId"] = "Usuario del Sistema",
        ["businessApplicationId"] = "Aplicación", ["technicalPlatformId"] = "Plataforma Técnica",
        ["technicalConnectionId"] = "Conexión Técnica", ["connectorId"] = "Conector", ["accountId"] = "Cuenta",
        ["technicalRoleId"] = "Rol Técnico", ["contributingTechnicalRoleId"] = "Rol Técnico contribuyente",
        ["technicalPermissionId"] = "Permiso Técnico", ["technicalAccessResourceId"] = "Recurso Técnico",
        ["businessProcessId"] = "Proceso de Negocio", ["organizationUnitPositionId"] = "Posición de la Unidad",
        ["targetOrganizationUnitPositionId"] = "Posición de destino", ["notificationRecipientUserId"] = "Destinatario",
        ["matrixGroupId"] = "Grupo de Matrices",
    };

    private static readonly Dictionary<string, string> Collections = new(StringComparer.OrdinalIgnoreCase)
    {
        ["accountIds"] = "Cuentas", ["destinations"] = "Destinos de sincronización",
        ["businessProcessIds"] = "Procesos de Negocio", ["connectorIds"] = "Conectores",
        ["laborRoleIds"] = "Roles Laborales", ["technicalRoleIds"] = "Roles Técnicos",
        ["technicalPermissionIds"] = "Permisos Técnicos", ["personIds"] = "Identidades",
        ["positions"] = "Posiciones", ["roleRelations"] = "Roles contribuyentes", ["operations"] = "Operaciones",
        ["members"] = "Miembros", ["permissions"] = "Permisos", ["roles"] = "Roles",
        ["recipients"] = "Destinos de la Cuenta",
        ["sysRoleIds"] = "Roles de acceso del Sistema",
        ["sysUserIds"] = "Usuarios del Sistema",
        ["sysGroupIds"] = "Grupos de acceso del Sistema", ["fields"] = "Campos de la Plantilla",
        ["organizationalAssignments"] = "Asignaciones organizativas",
        ["agileRoleAssignments"] = "Asignaciones Agile", ["additionalLaborRoles"] = "Roles Laborales adicionales",
        ["positionIds"] = "Posiciones", ["organizationUnitIds"] = "Unidades Organizativas",
        ["organizationUnitPositionIds"] = "Posiciones de la Unidad", ["technicalPlatformIds"] = "Plataformas Técnicas",
        ["businessApplicationIds"] = "Aplicaciones", ["notificationRecipientUserIds"] = "Destinatarios de notificación",
        ["dimensions"] = "Dimensiones",
    };

    private static readonly HashSet<string> Metadata = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "publicId", "internalId", "accountInternalId", "personInternalId", "rowVersion", "applicationRowVersion",
        "contract", "updateIntent", "requestedProperties", "definitionVersion", "revision", "targetIdentityRevision",
        "currentMainAccountRevision", "baseRowVersion", "createdAt", "createdBySysUserId", "updatedAt", "updatedBySysUserId", "modifiedAt",
        "deletedAt", "deletedBySysUserId", "protectedCredentials", "protectedCredentialsHash", "sysRoleCollectionVersion", "sysGroupCollectionVersion", "sysUserCollectionVersion", "creationPending",
        "matrixId", "versionId", "publishedVersionId", "contentHash",
        "sourceMatrixVersionId", "continuationOfAssignmentId", "movementId", "previousAssignmentId",
        "parentExecutionQueueItemId", "executionQueueItemId", "preparationQueueItemId",
        "intent", "taskId", "reasonRequirements"
    };

    private static readonly HashSet<string> EnumFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "status", "criticality", "certificationFrequency", "employmentType", "employmentStatus", "severity",
        "executionMode", "materializationMode", "configurationSource", "idempotencyMode",
        "incompatibilityType", "definitionSource", "selectionSource", "groupSource", "schedule", "recurrenceStatus",
        "recurrenceFrequency", "recurrenceWeekDay", "recurrenceDayMode", "recurrenceWeekOrdinal"
    };

    private static readonly HashSet<string> DateTimeFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "hireDate", "terminationDate", "validFrom", "validTo", "expiresAt", "expirationAt", "startDate", "endDate",
        "effectiveFrom", "effectiveTo", "startAt", "nextOccurrenceAt", "recurrenceStartLocal", "recurrenceEndLocalDate",
        "effectiveAt", "returnAt", "transitionAt", "appliedAt"
    };

    internal static JsonElement Profile(JsonElement root, bool proposed)
    {
        if (Property(root, "baseline").ValueKind != JsonValueKind.Object) return root;
        return proposed && Property(root, "definition").ValueKind == JsonValueKind.Object
            ? Property(Property(root, "definition"), "application") : Property(Property(root, "baseline"), "profile");
    }

    internal static IReadOnlyList<NotificationChangeDto> Read(
        ChangeReferenceNames names, JsonElement before, JsonElement after, bool excludeSensitiveForAudit = false)
    {
        var changes = new List<NotificationChangeDto>();
        var beforeAggregate = Property(before, "baseline");
        var afterAggregate = Property(after, "baseline");
        var applicationDefinition = Property(after, "definition").ValueKind == JsonValueKind.Object
            && afterAggregate.ValueKind == JsonValueKind.Object;
        var effectiveAggregate = !applicationDefinition && beforeAggregate.ValueKind == JsonValueKind.Object
            && afterAggregate.ValueKind == JsonValueKind.Object;
        Compare(names, Profile(before, false), Profile(after, true), "", changes,
            applicationDefinition || effectiveAggregate, excludeSensitiveForAudit);
        if (effectiveAggregate)
            CompareEffectiveApplication(names, beforeAggregate, afterAggregate, changes, excludeSensitiveForAudit);
        if (applicationDefinition)
        {
            var baseline = Property(after, "baseline");
            var definition = Property(after, "definition");
            var permissions = Property(definition, "permissions");
            var roles = Property(definition, "roles");
            var proposedNames = names.WithDraftNames(DraftNames(permissions, nameof(TechnicalPermission))
                .Concat(DraftNames(roles, nameof(TechnicalRole))));
            var oldConnectors = Property(baseline, "connectors");
            var oldIds = JsonSerializer.SerializeToElement(Array(oldConnectors).Select(x => Property(x, "connectorId")).ToArray());
            var newIds = Property(Property(definition, "application"), "connectorIds");
            Add(names, "Conectores", "connectorIds", oldIds, newIds, changes);
            foreach (var config in Array(Property(definition, "connectorConfigurations")))
            {
                var id = Property(config, "connectorId");
                var original = Array(oldConnectors).SingleOrDefault(x => Same(Property(x, "connectorId"), id));
                var label = names.Display("connectorId", id) ?? "Referencia no disponible";
                Add(names, $"Conector {label} · Identificador externo de Aplicación", "externalApplicationIdentifier",
                    Property(original, "externalApplicationIdentifier"), Property(config, "externalApplicationIdentifier"), changes);
            }
            foreach (var (proposed, collection, label) in new[]
                { (permissions, "permissions", "Permiso Técnico"), (roles, "roles", "Rol Técnico") })
                foreach (var draft in Array(proposed))
                {
                    var id = Property(draft, "id");
                    var version = Property(draft, "rowVersion");
                    var existing = Array(Property(baseline, collection));
                    var original = id.ValueKind == JsonValueKind.String
                        ? existing.FirstOrDefault(x => Same(Property(x, "id"), id)) : default;
                    if (id.ValueKind == JsonValueKind.String && original.ValueKind == JsonValueKind.Undefined
                        && version.ValueKind == JsonValueKind.String)
                        original = existing.FirstOrDefault(x => Property(x, "id").ValueKind == JsonValueKind.Undefined
                            && Same(Property(x, "rowVersion"), version));
                    if (Property(original, "definition") is { ValueKind: JsonValueKind.Object } originalDefinition)
                        original = originalDefinition;
                    var target = Property(draft, "definition");
                    var operation = Text(Property(draft, "operation"));
                    var name = Text(Property(target, "name"));
                    if (name.Length == 0) name = Text(Property(original, "name"));
                    var prefix = $"{label} {name}".Trim();
                    if (operation.Equals("Delete", StringComparison.OrdinalIgnoreCase) || operation.Equals("Remove", StringComparison.OrdinalIgnoreCase))
                        changes.Add(new(prefix, name.Length > 0 ? name : "Existente", "Eliminar"));
                    else if (operation.Equals("Activate", StringComparison.OrdinalIgnoreCase) || operation.Equals("Deactivate", StringComparison.OrdinalIgnoreCase))
                        changes.Add(new(Join(prefix, "Estado"), Format(names, "status", Property(original, "status")),
                            operation.Equals("Activate", StringComparison.OrdinalIgnoreCase) ? "Activo" : "Inactivo"));
                    else if (operation.Equals("Save", StringComparison.OrdinalIgnoreCase)
                        && id.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                    {
                        var created = new List<NotificationChangeDto>();
                        Compare(proposedNames, default, target, prefix, created);
                        changes.AddRange(created.Where(change => change.AfterHasValue)
                            .Select(change => change with { Before = "", IsNewValue = true }));
                    }
                    else Compare(proposedNames, original, target, prefix, changes);
                }
        }
        return changes;
    }

    private static void CompareEffectiveApplication(ChangeReferenceNames names, JsonElement before, JsonElement after,
        List<NotificationChangeDto> changes, bool excludeSensitive)
    {
        var oldConnectors = ReadApplicationRows(before, "connectors", "connectorId");
        var newConnectors = ReadApplicationRows(after, "connectors", "connectorId");
        Add(names, "Conectores", "connectorIds", JsonSerializer.SerializeToElement(oldConnectors.Keys),
            JsonSerializer.SerializeToElement(newConnectors.Keys), changes);
        foreach (var id in oldConnectors.Keys.Union(newConnectors.Keys).Order())
        {
            var label = names.Display("connectorId", JsonSerializer.SerializeToElement(id)) ?? "Referencia no disponible";
            Add(names, $"Conector {label} · Identificador externo de Aplicación", "externalApplicationIdentifier",
                Property(oldConnectors.GetValueOrDefault(id), "externalApplicationIdentifier"),
                Property(newConnectors.GetValueOrDefault(id), "externalApplicationIdentifier"), changes);
        }
        foreach (var (collection, label) in new[] { ("permissions", "Permiso Técnico"), ("roles", "Rol Técnico") })
        {
            var oldRows = ReadApplicationRows(before, collection, "id");
            var newRows = ReadApplicationRows(after, collection, "id");
            foreach (var id in oldRows.Keys.Union(newRows.Keys).Order())
            {
                var oldDefinition = Property(oldRows.GetValueOrDefault(id), "definition");
                var newDefinition = Property(newRows.GetValueOrDefault(id), "definition");
                var name = Text(Property(oldDefinition, "name"));
                if (name.Length == 0) name = Text(Property(newDefinition, "name"));
                var prefix = $"{label} {name}".Trim();
                if (!newRows.ContainsKey(id))
                {
                    changes.Add(new(prefix, name.Length > 0 ? name : "Existente", "Eliminar") { AfterHasValue = false });
                    continue;
                }
                Compare(names, oldDefinition, newDefinition, prefix, changes, excludeSensitiveForAudit: excludeSensitive);
            }
        }
    }

    private static Dictionary<Guid, JsonElement> ReadApplicationRows(JsonElement aggregate, string collection, string key)
    {
        var rows = new Dictionary<Guid, JsonElement>();
        foreach (var item in Array(Property(aggregate, collection)))
        {
            var value = Property(item, key);
            if (value.ValueKind == JsonValueKind.String && value.TryGetGuid(out var id))
                rows.TryAdd(id, item);
        }
        return rows;
    }

    private static IEnumerable<ChangeReferenceNames.DraftName> DraftNames(JsonElement drafts, string entityType)
    {
        foreach (var draft in Array(drafts))
        {
            var id = Property(draft, "id");
            var key = Property(draft, "key");
            var name = Text(Property(Property(draft, "definition"), "name"));
            if (Text(Property(draft, "operation")) == "Save" && id.ValueKind is (JsonValueKind.Null or JsonValueKind.Undefined)
                && key.ValueKind == JsonValueKind.String && key.TryGetGuid(out var draftId)
                && draftId != Guid.Empty && name.Length > 0)
                yield return new(entityType, draftId, name);
        }
    }

    internal static async Task<IReadOnlyList<NotificationChangeDto>> ReadAsync(
        SataxisDbContext db, JsonElement before, JsonElement after, CancellationToken ct)
    {
        var names = await ChangeReferenceNames.Empty.CaptureMissingAsync(new EfApplicationDataSession(db),
            ChangeReferenceNames.ReferencesIn(before).Concat(ChangeReferenceNames.ReferencesIn(after)), ct);
        return Read(names, before, after);
    }

    internal static async Task<IReadOnlyList<NotificationChangeDto>> ReadExecutionAsync(
        SataxisDbContext db, ExecutionQueueItem item, JsonElement before, JsonElement after,
        string variant, JsonElement definition, TransitionReview? transition, ChangeReferenceNames names, CancellationToken ct)
    {
        if (variant == ApplicationConnectorAccountRecipientAccessService.AccountCreationVariant)
            return await AccountCreationChangesAsync(db, names, after, ct);
        before = NotificationCatalogChangeProjection.NormalizeAliases(before, item.EntityType);
        after = NotificationCatalogChangeProjection.NormalizeAliases(after, item.EntityType);
        if (item.OperationType == ExecutionOperationTypes.Create)
            return Read(names, default, after);
        if (transition is not null)
            return MovementChanges(names, transition.Movement,
                transition.DateLabel, includeReturn: !transition.IsReturn);
        if (item.EntityType != nameof(PersonOrganizationalAssignment))
            return Read(names, before, after);

        var original = Profile(before, false);
        var baseline = original.ValueKind == JsonValueKind.Object && original.EnumerateObject().Any()
            ? original : Profile(after, true);
        var movement = await ReadMovementAsync(db, item, variant, definition, baseline, ct);
        if (movement is null) return Read(names, before, after);

        return MovementChanges(names, movement, "Fecha efectiva del traslado");
    }

    private static IReadOnlyList<NotificationChangeDto> MovementChanges(
        ChangeReferenceNames names, MovementReview movement, string effectiveLabel, bool includeReturn = true)
    {
        List<NotificationChangeDto> changes =
        [
            new("Unidad/Posición",
                names.Find<OrganizationUnitPosition>(movement.OriginId)?.Name ?? "Unidad/Posición no disponible",
                names.Find<OrganizationUnitPosition>(movement.DestinationId)?.Name ?? "Unidad/Posición no disponible"),
            MovementDate(effectiveLabel, movement.EffectiveAt,
                movement.IsManualReturn ? "Al ejecutar el retorno aprobado" : "Fecha no disponible")
        ];
        if (includeReturn)
            changes.Add(MovementDate("Retorno previsto", movement.ReturnAt,
                movement.DestinationId.HasValue ? "Sin retorno programado" : "Retorno no disponible"));
        return changes;
    }

    internal sealed record MovementReview(long? OriginId, long? DestinationId, DateTimeOffset? EffectiveAt,
        DateTimeOffset? ReturnAt, bool IsManualReturn);

    internal static async Task<MovementReview?> ReadMovementAsync(SataxisDbContext db, ExecutionQueueItem item,
        string variant, JsonElement definition, JsonElement baseline, CancellationToken ct)
    {
        if (item.EntityType != nameof(PersonOrganizationalAssignment) || IsMovementTransition(item)) return null;
        var destinationId = InternalId(definition, "TargetOrganizationUnitPositionId");
        var manualReturn = variant == OrganizationalPlanOperations.CompensateMovement;
        if (!destinationId.HasValue && !manualReturn && item.OperationType != ExecutionOperationTypes.Move) return null;

        if (manualReturn && InternalId(definition, "MovementId") is { } movementId
            && InternalId(baseline, "personId") is { } personId)
        {
            destinationId = await (from movement in db.PersonOrganizationalMovements.IgnoreQueryFilters()
                                   join assignment in db.PersonOrganizationalAssignments.IgnoreQueryFilters()
                                       on movement.SourceAssignmentId equals assignment.Id
                                   where movement.Id == movementId && movement.PersonId == personId
                                       && assignment.PersonId == personId
                                   select (long?)assignment.OrganizationUnitPositionId).SingleOrDefaultAsync(ct);
        }

        return new(InternalId(baseline, "organizationUnitPositionId"), destinationId,
            MovementInstant(definition, "EffectiveAt"), MovementInstant(definition, "ReturnAt"), manualReturn);
    }

    private static long? InternalId(JsonElement root, string property) => Property(root, property) is var value
        && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var id) && id > 0 ? id : null;

    private static DateTimeOffset? MovementInstant(JsonElement root, string property)
        => DateTimeOffset.TryParse(Text(Property(root, property)), CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var instant) ? instant : null;

    private static NotificationChangeDto MovementDate(string label, DateTimeOffset? value, string fallback)
        => new(label, "Sin programación de este traslado", value?.ToString("O", CultureInfo.InvariantCulture) ?? fallback)
        {
            ValueType = value.HasValue ? "DateTime" : "Text"
        };

    private static void Compare(ChangeReferenceNames names, JsonElement before, JsonElement after,
        string prefix, List<NotificationChangeDto> changes, bool skipConnectorIds = false, bool excludeSensitiveForAudit = false)
    {
        foreach (var name in Properties(before).Concat(Properties(after)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (skipConnectorIds && name.Equals("connectorIds", StringComparison.OrdinalIgnoreCase)) continue;
            // La referencia tipada ya presenta el nombre de la estructura; no comparar también su ID derivado.
            if (name.Equals("structureId", StringComparison.OrdinalIgnoreCase)
                && HasTypedStructureReference(before) && HasTypedStructureReference(after)) continue;
            if (excludeSensitiveForAudit && (Services.AuditValueSanitizer.IsSensitiveKey(name)
                || name.Equals("credentials", StringComparison.OrdinalIgnoreCase)))
                continue;
            var oldValue = Property(before, name); var newValue = Property(after, name);
            if (Same(oldValue, newValue)) continue;
            if (excludeSensitiveForAudit && (IsSensitiveValue(oldValue) || IsSensitiveValue(newValue)))
                continue;
            var label = Fields.GetValueOrDefault(name) ?? References.GetValueOrDefault(name) ?? Collections.GetValueOrDefault(name);
            if (label is not null)
                Add(names, Join(prefix, label), name, oldValue, newValue, changes);
            else if (name.Equals("resource", StringComparison.OrdinalIgnoreCase))
                Compare(names, oldValue, newValue, Join(prefix, "Recurso Técnico"), changes, false, excludeSensitiveForAudit);
            else if (name.Equals("person", StringComparison.OrdinalIgnoreCase)
                && (oldValue.ValueKind == JsonValueKind.Object || newValue.ValueKind == JsonValueKind.Object))
                Compare(names, oldValue, newValue, Join(prefix, "Identidad"), changes, false, excludeSensitiveForAudit);
            else if (name.Equals("assignment", StringComparison.OrdinalIgnoreCase)
                && (oldValue.ValueKind == JsonValueKind.Object || newValue.ValueKind == JsonValueKind.Object))
                Compare(names, oldValue, newValue, Join(prefix, "Asignación"), changes, false, excludeSensitiveForAudit);
            else if (name.Equals("definition", StringComparison.OrdinalIgnoreCase)
                && (oldValue.ValueKind == JsonValueKind.Object || newValue.ValueKind == JsonValueKind.Object))
                Compare(names, oldValue, newValue, prefix, changes, false, excludeSensitiveForAudit);
            else if (name.Equals("configuration", StringComparison.OrdinalIgnoreCase))
            {
                Compare(names, oldValue, newValue, Join(prefix, "Configuración"), changes, false, excludeSensitiveForAudit);
            }
            else if (name.Equals("credentials", StringComparison.OrdinalIgnoreCase))
                changes.Add(new(Join(prefix, "Credenciales"), "Valor protegido", "Reemplazo solicitado (valor protegido)")
                    { AfterHasValue = HasValue(newValue) });
            else if (name is "commandTemplate" or "CommandTemplate" or "configurationJson" or "ConfigurationJson")
            {
                if (!excludeSensitiveForAudit)
                    changes.Add(new(Join(prefix, "Definición técnica"), "Valor anterior protegido", "Definición modificada. Contenido técnico omitido")
                        { AfterHasValue = HasValue(newValue) });
            }
            else if (!Metadata.Contains(name))
            {
                var otherLabel = Join(prefix, "Otros datos");
                var index = changes.FindIndex(change => change.Field == otherLabel);
                if (index < 0)
                    changes.Add(new(otherLabel, "Contenido omitido",
                        "Hay cambios adicionales sin comparación legible. El contenido técnico se mantiene protegido")
                        { AfterHasValue = HasValue(newValue) });
                else if (HasValue(newValue) && changes[index].AfterHasValue == false)
                    changes[index] = changes[index] with { AfterHasValue = true };
            }
        }
    }

    private static bool HasTypedStructureReference(JsonElement value)
    {
        var id = Property(value, "structureId");
        if (id.ValueKind == JsonValueKind.Undefined) return true;
        var reference = Text(Property(value, "structureType")) switch
        {
            "Tribe" => "tribeId", "Squad" => "squadId", "Chapter" => "chapterId", "Guild" => "guildId", _ => null
        };
        return reference is not null && Same(id, Property(value, reference));
    }

    private static bool IsSensitiveValue(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String) return false;
        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text)) return false;
        return text.Trim().Equals("[REDACTED]", StringComparison.OrdinalIgnoreCase)
            || Services.AuditValueSanitizer.LooksLikeCredential(text);
    }

    private static void Add(ChangeReferenceNames names, string label, string property, JsonElement before,
        JsonElement after, List<NotificationChangeDto> changes)
    {
        if (Same(before, after)) return;
        var oldValue = Format(names, property, before);
        var newValue = Format(names, property, after);
        // No perder la diferencia cuando dos referencias tengan la misma etiqueta.
        if (oldValue == newValue) newValue += References.ContainsKey(property)
            ? " (otra referencia)" : " (contenido modificado; valor protegido o referencia no disponible)";
        changes.Add(new(label, oldValue, newValue)
        {
            AfterHasValue = HasValue(after),
            ValueType = DateTimeFields.Contains(property) ? "DateTime" : "Text",
            BeforeValue = PresentValue(names, property, before),
            AfterValue = PresentValue(names, property, after)
        });
    }

    internal static bool HasValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => false,
        JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
        JsonValueKind.Array => value.GetArrayLength() > 0,
        JsonValueKind.Object => value.EnumerateObject().Any(),
        _ => true
    };

    private static string Format(ChangeReferenceNames names, string property, JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return "Sin valor";
        if (property.Equals("sysMenuPermissionsJson", StringComparison.OrdinalIgnoreCase)) return FormatMenuPermissions(value);
        if (property.Equals("sysUserIds", StringComparison.OrdinalIgnoreCase)
            || property.Equals("notificationRecipientUserIds", StringComparison.OrdinalIgnoreCase)
            || property.Equals("sysUserId", StringComparison.OrdinalIgnoreCase))
            return FormatSystemUsers(names, value);
        if (value.ValueKind == JsonValueKind.Array)
        {
            var items = new List<string>();
            var singular = property.EndsWith("Ids", StringComparison.OrdinalIgnoreCase)
                || property.Equals("operationTypes", StringComparison.OrdinalIgnoreCase) ? property[..^1] : property;
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                    items.Add(FormatObject(names, item));
                else items.Add(Format(names, singular, item));
            }
            return items.Count == 0 ? "Ninguno" : string.Join("\n", items.Order(StringComparer.Ordinal));
        }
        if (value.ValueKind == JsonValueKind.Object)
            return FormatObject(names, value);
        if (References.ContainsKey(property))
            return names.Display(property, value) ?? (property.Equals("organizationUnitPositionId", StringComparison.OrdinalIgnoreCase)
                ? "Unidad/Posición no disponible" : "Referencia no disponible");
        var text = Text(value);
        if (text.Length == 0) return "Sin valor";
        if (property.Equals("operationType", StringComparison.OrdinalIgnoreCase))
            return text == TechnicalPermissionOperationTypes.Rollback ? "Reversión"
                : ExecutionQueueOperationLabels.TranslateOperation(text) ?? "Operación no disponible";
        if (property.Equals("selectionSource", StringComparison.OrdinalIgnoreCase))
            return AccountRecipientSelectionLabels.Format(text);
        if (TechnicalAccessReviewLabels.Translate(property, text) is { } technicalLabel) return technicalLabel;
        if (property.Equals("closureReason", StringComparison.OrdinalIgnoreCase))
            return text switch
            {
                PersonOrganizationalAssignmentClosureReasons.Movement => "Traslado",
                PersonOrganizationalAssignmentClosureReasons.ManualClosure => "Cierre manual",
                PersonOrganizationalAssignmentClosureReasons.PrimaryChange => "Cambio de asignación principal",
                _ => "Motivo de cierre no disponible"
            };
        if (property.Equals("assignmentSource", StringComparison.OrdinalIgnoreCase))
            return text switch
            {
                "Manual" => "Manual",
                "Matrix" or "SecurityMatrix" => "Matriz de Seguridad",
                "TestData" => "Datos de prueba",
                "Identidades / impacto automático" => "Identidades / impacto automático",
                _ => "Origen de asignación no disponible"
            };
        if (!EnumFields.Contains(property)) return text;
        return text switch
        {
            "Open" => "Abierto", "AcceptedRisk" => "Riesgo aceptado", "FalsePositive" => "Falso positivo", "InReview" => "En revisión",
            "Active" => "Activo", "Inactive" => "Inactivo", "Pending" => "Pendiente", "Approved" => "Aprobado",
            "Rejected" => "Rechazado", "Cancelled" => "Cancelado", "Employee" => "Empleado", "Contractor" => "Contratista",
            "Low" => "Baja", "Medium" => "Media", "High" => "Alta", "Critical" => "Crítica",
            "Monthly" => "Mensual", "Quarterly" => "Trimestral", "Semiannual" => "Semestral", "Annual" => "Anual", "OnDemand" => "A demanda",
            "Grant" => "Otorgar", "Revoke" => "Retirar", "Query" => "Consultar", "Automatic" => "Automático",
            "Manual" => "Manual", "Native" => "Nativo", "Direct" => "Directo", "Derived" => "Derivado",
            "Internal" => "Interno", "ActiveDirectory" => "Active Directory",
            "Draft" => "Borrador", "Scheduled" => "Programada", "Paused" => "Pausada", "Completed" => "Completada",
            "Published" => "Publicado", "Loaded" => "Cargado", "Obsolete" => "Obsoleto", "Archived" => "Archivado",
            "Revoked" => "Revocado", "Expired" => "Vencido", "Running" => "En ejecución", "Failed" => "Fallido",
            "PendingApproval" => "Pendiente de aprobación", "PendingVerification" => "Pendiente de verificación",
            "PendingExecution" => "Pendiente de ejecución", "Verified" => "Verificado",
            "RunNow" => "Ejecutar ahora", "Once" => "Puntual", "Recurring" => "Recurrente", "Weekly" => "Semanal",
            "DayOfMonth" => "Día del mes", "WeekdayOfMonth" => "Día de semana del mes",
            "Monday" => "Lunes", "Tuesday" => "Martes", "Wednesday" => "Miércoles", "Thursday" => "Jueves",
            "Friday" => "Viernes", "Saturday" => "Sábado", "Sunday" => "Domingo",
            "First" => "Primera", "Second" => "Segunda", "Third" => "Tercera", "Fourth" => "Cuarta", "Last" => "Última",
            _ => text
        };
    }

    private static string FormatSystemUsers(ChangeReferenceNames names, JsonElement value)
    {
        var values = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().ToArray() : [value];
        if (values.Length == 0) return "Ninguno";
        return string.Join("\n\n", values.Select(reference => names.Display("sysUserId", reference)
            ?? "Referencia no disponible").Order(StringComparer.Ordinal));
    }

    private static string FormatMenuPermissions(JsonElement value)
    {
        var json = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (!SATAxis.Application.Operations.SysMenuPermissionsDocument.IsValid(json)) return "Detalle de permisos no disponible";
        using var document = JsonDocument.Parse(json!);
        if (!document.RootElement.TryGetProperty("permissions", out var permissions)) return "Configuración predeterminada del Rol";
        var rows = new List<string>();
        foreach (var permission in permissions.EnumerateArray())
        {
            rows.Add(MenuLabel(permission.GetProperty("menuKey").GetString()!) + ": " + MenuActions(permission));
        }
        return rows.Count == 0 ? "Sin permisos explícitos" : string.Join("\n", rows.Order(StringComparer.Ordinal));
    }

    // Formatear una fotografía no debe afirmar que sus campos ya fueron modificados.
    private static string FormatObject(ChangeReferenceNames names, JsonElement value)
    {
        var parts = new List<string>();
        var protectedContent = false;
        foreach (var name in Properties(value))
        {
            if (Metadata.Contains(name)) continue;
            var label = Fields.GetValueOrDefault(name) ?? References.GetValueOrDefault(name) ?? Collections.GetValueOrDefault(name);
            if (label is not null) parts.Add($"{label}: {Format(names, name, Property(value, name))}");
            else if (name.Equals("resource", StringComparison.OrdinalIgnoreCase) || name.Equals("configuration", StringComparison.OrdinalIgnoreCase))
                parts.Add(Format(names, name, Property(value, name)));
            else protectedContent = true;
        }
        if (protectedContent) parts.Add("Contenido técnico protegido");
        return parts.Count == 0 ? "Sin datos legibles" : string.Join(" · ", parts);
    }

    private static string Join(string prefix, string label) => prefix.Length == 0 ? label : $"{prefix} · {label}";
    private static IEnumerable<string> Properties(JsonElement value) => value.ValueKind == JsonValueKind.Object
        ? value.EnumerateObject().Select(x => x.Name) : [];
    private static IEnumerable<JsonElement> Array(JsonElement value) => value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];
    internal static JsonElement Property(JsonElement value, string name) => value.ValueKind == JsonValueKind.Object
        ? value.EnumerateObject().FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value : default;
    internal static string Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "", JsonValueKind.True => "Sí", JsonValueKind.False => "No",
        JsonValueKind.Number => value.GetRawText(), _ => ""
    };
    private static bool Same(JsonElement left, JsonElement right) => Canonical(left) == Canonical(right);
    private static string Canonical(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => "null",
        JsonValueKind.Object => "{" + string.Join(",", value.EnumerateObject().Where(x => !Metadata.Contains(x.Name)).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => JsonSerializer.Serialize(x.Name.ToLowerInvariant()) + ":" + Canonical(x.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Canonical).Order(StringComparer.Ordinal)) + "]",
        JsonValueKind.String => JsonSerializer.Serialize(value.GetString()),
        _ => value.GetRawText()
    };
}
