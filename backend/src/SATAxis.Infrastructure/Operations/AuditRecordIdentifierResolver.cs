using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

/// <summary>
/// Resuelve la identificación histórica del registro auditado exclusivamente desde los datos
/// capturados en el AuditLog, sin consultar el catálogo vigente.
/// Prioridad:
/// 1. Nombre, código o etiqueta capturados en la auditoría.
/// 2. Identificador público capturado.
/// 3. Relaciones históricas capturadas para entidades intermedias.
/// 4. "Registro sin identificación histórica" como último recurso.
/// </summary>
internal static class AuditRecordIdentifierResolver
{
    internal const string FallbackLabel = "Registro sin identificación histórica";

    private static readonly string[] RelationFields =
    [
        "personId",
        "accountId",
        "organizationUnitPositionId",
        "organizationUnitId",
        "positionId",
        "laborRoleId",
        "agileRoleId",
        "tribeId",
        "squadId",
        "chapterId",
        "guildId",
        "businessApplicationId",
        "applicationId",
        "technicalPlatformId",
        "technicalConnectionId",
        "connectorId",
        "technicalRoleId",
        "technicalPermissionId",
        "businessProcessId",
        "costCenterId",
        "companyId",
        "sysUserId",
        "sysGroupId",
        "sysRoleId",
    ];

    internal static string Resolve(AuditLog log)
    {
        var names = ChangeReferenceNames.Read(log.ChangeReferenceNamesJson);
        var beforeRaw = ModelChangeReviewProjection.ParseAuditSnapshot(log.OldValuesJson);
        var afterRaw = ModelChangeReviewProjection.ParseAuditSnapshot(log.NewValuesJson);
        var isActionPolicy = log.TargetEntityType == nameof(ActionGovernancePolicy);
        var before = ModelChangeReviewProjection.UnwrapAuditSnapshot(beforeRaw, isActionPolicy);
        var after = ModelChangeReviewProjection.UnwrapAuditSnapshot(afterRaw, isActionPolicy);

        // 1. Nombre, código o etiqueta capturados en la auditoría.
        var capturedLabel = ExtractDirectLabel(log.TargetEntityType, after)
            ?? ExtractDirectLabel(log.TargetEntityType, afterRaw)
            ?? ExtractDirectLabel(log.TargetEntityType, before)
            ?? ExtractDirectLabel(log.TargetEntityType, beforeRaw)
            ?? names.FindByPublicId(log.TargetEntityType, log.TargetEntityPublicId)?.Display;
        if (!string.IsNullOrWhiteSpace(capturedLabel))
            return NormalizeSingleLine(capturedLabel);

        // 2. Identificador público capturado.
        if (log.TargetEntityPublicId is { } publicId && publicId != Guid.Empty)
            return publicId.ToString();

        var capturedPublicId = ExtractPublicId(after)
            ?? ExtractPublicId(afterRaw)
            ?? ExtractPublicId(before)
            ?? ExtractPublicId(beforeRaw);
        if (capturedPublicId is { } jsonPublicId && jsonPublicId != Guid.Empty)
            return jsonPublicId.ToString();

        // 3. Relaciones históricas capturadas para entidades intermedias.
        var relations = ExtractCapturedRelations(names, after, before, afterRaw, beforeRaw);
        if (!string.IsNullOrWhiteSpace(relations))
            return relations;

        // 4. Último recurso.
        return FallbackLabel;
    }

    private static string? ExtractDirectLabel(string entityType, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;

        // Soportar estructuras anidadas conocidas de aplicación o identidad.
        if (ModelChangeReviewProjection.Property(root, "definition") is { ValueKind: JsonValueKind.Object } definition)
        {
            var app = ModelChangeReviewProjection.Property(definition, "application");
            if (ExtractDirectLabel(entityType, app) is { } appLabel) return appLabel;
        }
        if (ModelChangeReviewProjection.Property(root, "baseline") is { ValueKind: JsonValueKind.Object } baseline)
        {
            var profile = ModelChangeReviewProjection.Property(baseline, "profile");
            if (ExtractDirectLabel(entityType, profile) is { } profileLabel) return profileLabel;
        }
        if (entityType.Equals(nameof(Person), StringComparison.OrdinalIgnoreCase)
            && ModelChangeReviewProjection.Property(root, "person") is { ValueKind: JsonValueKind.Object } nestedPerson)
        {
            if (ExtractDirectLabel(entityType, nestedPerson) is { } nestedPersonLabel) return nestedPersonLabel;
        }

        if (entityType.Equals(nameof(Person), StringComparison.OrdinalIgnoreCase))
        {
            var fullName = ReadText(root, "fullName");
            if (string.IsNullOrWhiteSpace(fullName))
            {
                var first = ReadText(root, "firstName");
                var last = ReadText(root, "lastName");
                fullName = string.Join(" ", new[] { first, last }.Where(s => !string.IsNullOrWhiteSpace(s)));
            }
            var employeeNumber = ReadText(root, "employeeNumber");
            if (!string.IsNullOrWhiteSpace(fullName))
                return !string.IsNullOrWhiteSpace(employeeNumber) && !fullName.Contains(employeeNumber, StringComparison.OrdinalIgnoreCase)
                    ? $"{fullName} ({employeeNumber})"
                    : fullName;
            if (!string.IsNullOrWhiteSpace(employeeNumber))
                return employeeNumber;
        }

        if (entityType.Equals(nameof(SysUser), StringComparison.OrdinalIgnoreCase))
        {
            var username = ReadText(root, "username");
            var displayName = ReadText(root, "displayName");
            if (!string.IsNullOrWhiteSpace(username))
                return !string.IsNullOrWhiteSpace(displayName) && !displayName.Equals(username, StringComparison.OrdinalIgnoreCase)
                    ? $"{username} ({displayName})"
                    : username;
        }

        if (entityType.Equals(nameof(Account), StringComparison.OrdinalIgnoreCase))
        {
            var account = ReadText(root, "username") ?? ReadText(root, "externalAccountName") ?? ReadText(root, "accountName");
            if (!string.IsNullOrWhiteSpace(account))
                return account;
        }

        var name = ReadText(root, "name");
        var code = ReadText(root, "code");
        if (!string.IsNullOrWhiteSpace(name))
        {
            return !string.IsNullOrWhiteSpace(code) && !name.Equals(code, StringComparison.OrdinalIgnoreCase)
                ? $"{name} ({code})"
                : name;
        }

        return ReadText(root, "displayName")
            ?? ReadText(root, "title")
            ?? ReadText(root, "label")
            ?? code
            ?? ReadText(root, "username")
            ?? ReadText(root, "externalAccountName")
            ?? ReadText(root, "email")
            ?? ReadText(root, "campaignName")
            ?? ReadText(root, "reportCode")
            ?? ReadText(root, "queueName")
            ?? ReadText(root, "jobName")
            ?? ReadText(root, "key")
            ?? ReadText(root, "fileName");
    }

    private static Guid? ExtractPublicId(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        foreach (var field in new[] { "publicId", "entityPublicId" })
        {
            var value = ModelChangeReviewProjection.Property(root, field);
            if (value.ValueKind == JsonValueKind.String && value.TryGetGuid(out var guid) && guid != Guid.Empty)
                return guid;
        }
        return null;
    }

    private static string? ExtractCapturedRelations(ChangeReferenceNames names, params JsonElement[] roots)
    {
        var labels = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var field in RelationFields)
        {
            foreach (var root in roots)
            {
                if (root.ValueKind != JsonValueKind.Object) continue;
                var value = ModelChangeReviewProjection.Property(root, field);
                if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) continue;
                var display = names.Display(field, value);
                if (string.IsNullOrWhiteSpace(display)) continue;
                var normalized = NormalizeSingleLine(display);
                if (seen.Add(normalized))
                    labels.Add(normalized);
                break;
            }
        }

        return labels.Count == 0 ? null : string.Join(" / ", labels);
    }

    private static string? ReadText(JsonElement root, string property)
    {
        var value = ModelChangeReviewProjection.Property(root, property);
        if (value.ValueKind != JsonValueKind.String) return null;
        var text = value.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (Guid.TryParse(text, out _)) return null;
        return text;
    }

    private static string NormalizeSingleLine(string value)
    {
        var parts = value
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(segment => segment.Replace(" · ", ", ", StringComparison.Ordinal))
            .Where(segment => !string.IsNullOrWhiteSpace(segment))
            .ToArray();
        return string.Join(", ", parts);
    }
}
