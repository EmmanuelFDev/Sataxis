using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Contrato de los valores que pueden salir en un aviso de catálogo.</summary>
internal static class NotificationCatalogChangeProjection
{
    private static readonly HashSet<string> Scalars = new(StringComparer.OrdinalIgnoreCase)
    {
        "code", "name", "description", "detail", "status", "isActive", "isEnabled", "enabled", "criticality",
        "username", "fullName", "firstName", "lastName", "displayName", "email", "employmentStatus", "employmentType",
        "domainName", "legalName", "type", "matrixType", "category", "defaultFormat", "queryType", "groupSource",
        "objective", "environment", "validFrom", "validTo", "effectiveFrom", "effectiveTo", "startDate", "endDate",
        "hireDate", "terminationDate", "expiresAt", "expirationAt", "startAt", "schedule", "scheduleType", "jobType",
        "certificationFrequency", "recurrenceStatus", "recurrenceFrequency", "recurrenceWeekDay", "recurrenceDayMode",
        "recurrenceDayOfMonth", "recurrenceWeekOrdinal", "recurrenceMonthInterval", "recurrenceMonth",
        "recurrenceStartLocal", "recurrenceEndLocalDate", "recurrenceMaxOccurrences", "nextOccurrenceAt",
        "responsiblePersonId", "ownerPersonId", "functionalOwnerPersonId", "technicalOwnerPersonId", "securityOwnerPersonId",
        "productOwnerPersonId", "technicalLeadPersonId", "tribeOwnerPersonId", "chapterLeadPersonId", "communityLeadPersonId",
        "companyId", "costCenterId", "organizationUnitTypeId", "organizationUnitId", "parentOrganizationUnitId",
        "sponsorOrganizationUnitId", "organizationUnitPositionId", "targetOrganizationUnitPositionId", "positionId",
        "laborRoleId", "agileRoleId", "tribeId", "squadId", "chapterId", "guildId", "structureType", "structureId",
        "businessApplicationId", "technicalPlatformId", "technicalConnectionId", "connectorId", "personId", "businessProcessId",
        "technicalRoleId", "technicalPermissionId", "contributingTechnicalRoleId", "firstTechnicalRoleId", "secondTechnicalRoleId",
        "firstTechnicalPermissionId", "secondTechnicalPermissionId", "technicalAccessResourceId", "matrixGroupId",
        "accountId", "currentMainAccountId", "sysRoleId", "sysGroupId", "sysUserId", "isMainAccount", "isPrimary", "isMain",
        "allocationPercentage", "assignmentSource", "closureReason", "effectiveAt", "returnAt",
        "readOnlyMode", "supportsRemediation", "mode", "recipientRetentionMode", "effectiveMode",
        "externalApplicationIdentifier", "externalAccountName", "operationType", "executionMode", "configurationSource",
        "timeoutSeconds", "maxRetries", "idempotencyMode", "targetScope", "materializationMode", "defaultTargetScope",
        "accessRight", "action", "technicalAction", "connectorType", "source", "selectionSource", "accountType", "isPrivileged", "isOrphan", "isTechnical",
        "requiredApprovalCount", "allowRequesterSelfApproval", "operationReasonMode", "incompatibilityType", "severity",
        "definitionSource", "requiresAccessException", "requiresEvidence", "appliesToGrant", "appliesToRevoke",
        "minimumCriticality", "isDeleted", "isBaseline", "rowCount", "versionNumber", "fieldType", "isRequired", "sortOrder",
        "internalName", "orientation"
    };

    private static readonly HashSet<string> Collections = new(StringComparer.OrdinalIgnoreCase)
    {
        "businessProcessIds", "connectorIds", "positionIds", "laborRoleIds", "technicalRoleIds", "technicalPermissionIds",
        "personIds", "accountIds", "sysRoleIds", "sysGroupIds", "sysUserIds", "organizationUnitIds",
        "organizationUnitPositionIds", "technicalPlatformIds", "businessApplicationIds", "notificationRecipientUserIds",
        "positions", "members", "roles", "permissions", "roleRelations", "operations", "recipients", "destinations",
        "fields", "connectors", "connectorConfigurations", "operationTypes", "organizationalAssignments", "agileRoleAssignments",
        "additionalLaborRoles", "dimensions"
    };

    private static readonly HashSet<string> Objects = new(StringComparer.OrdinalIgnoreCase)
    {
        "baseline", "definition", "profile", "application", "person", "assignment", "resource", "configuration",
        "scope", "scopeDefinition", "personSelection", "technicalSelection"
    };

    private static readonly HashSet<string> StructuralKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "key", "rowVersion", "operation"
    };

    private static readonly Dictionary<string, string> ProtectedFields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["notes"] = "Notas", ["configurationJson"] = "Configuración protegida",
        ["operationalConfigurationJson"] = "Configuración operativa protegida",
        ["parametersJson"] = "Parámetros protegidos", ["commandTemplate"] = "Comando protegido",
        ["credentials"] = "Credenciales protegidas", ["sysMenuPermissionsJson"] = "Permisos de menú",
        ["flows"] = "Flujos de aprobación", ["approvalLevels"] = "Flujos de aprobación",
        ["scopeJson"] = "Alcance", ["scope"] = "Alcance", ["scopeDefinition"] = "Alcance"
    };

    internal static bool IsScalar(string name) => Scalars.Contains(name);

    internal static JsonElement Snapshot(object? value, string entityType)
    {
        return JsonSerializer.SerializeToElement(FilterObject(ToElement(value), entityType));
    }

    internal static IReadOnlyList<NotificationChangeDto> Compare(ChangeReferenceNames names, JsonElement before,
        JsonElement after, bool useKnownFieldsOnly = false)
    {
        if (useKnownFieldsOnly)
        {
            var earlier = before.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var later = after.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            before = SelectFields(before, later);
            after = SelectFields(after, earlier);
        }
        return ModelChangeReviewProjection.Read(names, names.CanonicalReferences(before), names.CanonicalReferences(after),
            excludeSensitiveForAudit: true);
    }

    internal static IReadOnlyList<NotificationChangeDto> WithProtectedChanges(IReadOnlyList<NotificationChangeDto> changes,
        object? before, object? after)
    {
        var earlier = ToElement(before);
        var later = ToElement(after);
        if (earlier.ValueKind != JsonValueKind.Object || later.ValueKind != JsonValueKind.Object) return changes;
        var additional = new List<NotificationChangeDto>();
        var fields = changes.Select(change => change.Field).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, label) in ProtectedFields)
            AddIfChanged(key, label, earlier, later);

        var previousOperations = ModelChangeReviewProjection.Property(earlier, "operations");
        var effectiveOperations = ModelChangeReviewProjection.Property(later, "operations");
        if (previousOperations.ValueKind == JsonValueKind.Array && effectiveOperations.ValueKind == JsonValueKind.Array)
            foreach (var operation in effectiveOperations.EnumerateArray())
            {
                var type = ModelChangeReviewProjection.Text(ModelChangeReviewProjection.Property(operation, "operationType"));
                if (type.Length == 0) continue;
                var original = previousOperations.EnumerateArray().FirstOrDefault(value => string.Equals(
                    ModelChangeReviewProjection.Text(ModelChangeReviewProjection.Property(value, "operationType")), type,
                    StringComparison.OrdinalIgnoreCase));
                AddIfChanged("commandTemplate", "Comandos de operaciones protegidos", original, operation);
            }

        return additional.Count == 0 ? changes : [.. changes, .. additional];

        void AddIfChanged(string key, string label, JsonElement original, JsonElement applied)
        {
            if (fields.Contains(label)) return;
            var oldValue = ModelChangeReviewProjection.Property(original, key);
            var newValue = ModelChangeReviewProjection.Property(applied, key);
            // Una propiedad ausente en un contrato parcial no demuestra que se haya vaciado.
            if (oldValue.ValueKind == JsonValueKind.Undefined || newValue.ValueKind == JsonValueKind.Undefined
                || JsonNode.DeepEquals(JsonNode.Parse(oldValue.GetRawText()), JsonNode.Parse(newValue.GetRawText()))) return;
            var hadContent = ModelChangeReviewProjection.HasValue(oldValue);
            var hasContent = ModelChangeReviewProjection.HasValue(newValue);
            if (!hadContent && !hasContent) return;
            fields.Add(label);
            additional.Add(new(label, hadContent ? "Contenido protegido" : "Sin valor",
                !hasContent ? "Sin valor" : hadContent ? "Se modificó el contenido" : "Contenido protegido")
            {
                AfterHasValue = hasContent
            });
        }
    }

    private static JsonElement ToElement(object? value)
        => value is JsonElement element ? element : JsonSerializer.SerializeToElement(value);

    private static JsonElement SelectFields(JsonElement source, HashSet<string> selection)
        => JsonSerializer.SerializeToElement(source.EnumerateObject()
            .Where(property => selection.Contains(property.Name)).ToDictionary(property => property.Name, property => property.Value));

    private static Dictionary<string, object?> FilterObject(JsonElement source, string? entityType = null)
    {
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (source.ValueKind != JsonValueKind.Object) return result;
        foreach (var property in source.EnumerateObject())
        {
            if (property.Name.Length == 0) continue;
            var name = Field(source, entityType, property.Name);
            var value = property.Value;
            if ((Scalars.Contains(name) || StructuralKeys.Contains(name)) && IsScalarValue(value))
            {
                var safe = value.ValueKind == JsonValueKind.String
                    && AuditValueSanitizer.LooksLikeCredential(value.GetString() ?? "") ? "[REDACTED]" : (object)value;
                // Cuando el contrato histórico trae el alias y el nombre canónico, prevalece este último.
                if (!result.TryAdd(name, safe) && name.Equals(property.Name, StringComparison.OrdinalIgnoreCase))
                    result[name] = safe;
            }
            else if (Objects.Contains(name) && value.ValueKind == JsonValueKind.Object)
                result[name] = FilterObject(value);
            else if (Collections.Contains(name) && value.ValueKind == JsonValueKind.Array)
                result[name] = value.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.Object || IsCollectionValue(name, item))
                    .Select(item => item.ValueKind == JsonValueKind.Object ? (object)FilterObject(item) : item)
                    .ToArray();
            else if ((Objects.Contains(name) || Collections.Contains(name)) && value.ValueKind == JsonValueKind.Null)
                result[name] = null;
        }
        return result;
    }

    private static bool IsScalarValue(JsonElement value)
        => value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null;

    private static bool IsCollectionValue(string name, JsonElement value)
        => name.Equals("operationTypes", StringComparison.OrdinalIgnoreCase) && value.ValueKind == JsonValueKind.String
            || name.EndsWith("Ids", StringComparison.OrdinalIgnoreCase)
                && (value.ValueKind == JsonValueKind.Number || value.ValueKind == JsonValueKind.String && value.TryGetGuid(out _));

    internal static JsonElement NormalizeAliases(JsonElement source, string entityType)
    {
        if (source.ValueKind != JsonValueKind.Object) return source;
        var values = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in source.EnumerateObject())
        {
            if (property.Name.Length == 0) continue;
            var key = Field(source, entityType, property.Name);
            if (!values.TryAdd(key, property.Value) && key.Equals(property.Name, StringComparison.OrdinalIgnoreCase))
                values[key] = property.Value;
        }
        return JsonSerializer.SerializeToElement(values);
    }

    private static string Field(JsonElement source, string? entityType, string name)
    {
        var key = char.ToLowerInvariant(name[0]) + name[1..];
        if (key.Equals("ownerPersonId", StringComparison.OrdinalIgnoreCase))
            return entityType switch
            {
                nameof(AgileTribe) => "tribeOwnerPersonId",
                nameof(AgileChapter) => "chapterLeadPersonId",
                nameof(AgileGuild) => "communityLeadPersonId",
                _ => key
            };
        if (entityType == nameof(OrganizationUnit) && key.Equals("parentId", StringComparison.OrdinalIgnoreCase))
            return "parentOrganizationUnitId";
        if (key.Equals("applicationId", StringComparison.OrdinalIgnoreCase))
            return "businessApplicationId";
        if (key.Equals("structureId", StringComparison.OrdinalIgnoreCase))
            return ModelChangeReviewProjection.Text(ModelChangeReviewProjection.Property(source, "structureType")) switch
            {
                "Tribe" => "tribeId",
                "Squad" => "squadId",
                "Chapter" => "chapterId",
                "Guild" => "guildId",
                _ => key
            };
        return key;
    }
}
