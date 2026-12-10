using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationScope(
    IReadOnlySet<long> PersonIds,
    IReadOnlySet<long> AccountIds,
    IReadOnlySet<long> OrganizationUnitIds,
    IReadOnlySet<long> PositionIds,
    IReadOnlySet<long> LaborRoleIds,
    IReadOnlySet<long> TechnicalPlatformIds,
    IReadOnlySet<long> BusinessApplicationIds,
    IReadOnlySet<long> RoleIds,
    IReadOnlySet<long> PermissionIds,
    IReadOnlySet<string> Criticalities,
    bool IncludeCompliant,
    bool IncludeMissing,
    bool IncludeExcess,
    bool IncludeOrphans,
    bool IncludeInactive
)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<long, IReadOnlySet<long>>? AccountIdsByConnector { get; init; }
    public IReadOnlySet<string> AccessKinds { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public static CertificationScope All { get; } = new(
        new HashSet<long>(), new HashSet<long>(), new HashSet<long>(), new HashSet<long>(), new HashSet<long>(),
        new HashSet<long>(), new HashSet<long>(), new HashSet<long>(), new HashSet<long>(),
        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        true, true, true, true, false);

    public static CertificationScope Parse(
        string? json
    )
    {
        if (string.IsNullOrWhiteSpace(json) || json.Trim() == "{}")
        {
            return All;
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var personIds = LongSet(root, "personIds", "persons");
            var accountIds = LongSet(root, "accountIds", "accounts");
            var organizationUnitIds = LongSet(root, "organizationUnitIds", "organizationUnits", "orgUnitIds");
            var positionIds = LongSet(root, "positionIds", "positions");
            var laborRoleIds = LongSet(root, "laborRoleIds", "functionalRoleIds", "laborRoles");
            var technicalPlatformIds = LongSet(root, "technicalPlatformIds", "technicalPlatforms");
            var businessApplicationIds = LongSet(root, "businessApplicationIds", "businessApplications");
            var roleIds = LongSet(root, "roleIds", "roles");
            var permissionIds = LongSet(root, "permissionIds", "permissions");

            personIds.UnionWith(DimensionLongSet(root, "Person", "Persona"));
            accountIds.UnionWith(DimensionLongSet(root, "Account", "Cuenta"));
            organizationUnitIds.UnionWith(DimensionLongSet(root, "OrganizationUnit", "Organization", "UnidadOrganizativa"));
            positionIds.UnionWith(DimensionLongSet(root, "Position", "Posicion", "PosicionLaboral"));
            laborRoleIds.UnionWith(DimensionLongSet(root, "LaborRole", "FunctionalRole", "RolLaboral"));
            technicalPlatformIds.UnionWith(DimensionLongSet(root, "TechnicalPlatform", "Platform", "PlataformaTecnica"));
            businessApplicationIds.UnionWith(DimensionLongSet(root, "BusinessApplication", "Application", "Aplicacion"));
            roleIds.UnionWith(DimensionLongSet(root, "TechnicalRole", "Role", "RolTecnico"));
            permissionIds.UnionWith(DimensionLongSet(root, "TechnicalPermission", "Permission", "PermisoTecnico"));

            return new CertificationScope(
                personIds,
                accountIds,
                organizationUnitIds,
                positionIds,
                laborRoleIds,
                technicalPlatformIds,
                businessApplicationIds,
                roleIds,
                permissionIds,
                StringSet(root, "criticalities"),
                Bool(root, true, "includeCompliant", "includeMatches"),
                Bool(root, true, "includeMissing"),
                Bool(root, true, "includeExcess"),
                Bool(root, true, "includeOrphans"),
                Bool(root, false, "includeInactive"))
            {
                AccessKinds = StringSet(root, "accessKinds")
            };
        }
        catch (JsonException ex)
        {
            throw new ArgumentException("El alcance de la campaña no contiene JSON válido.", nameof(json), ex);
        }
    }

    public static IReadOnlyList<CertificationScopeDimension> ParseDimensions(
        string? json
    )
    {
        if (string.IsNullOrWhiteSpace(json) || json.Trim() == "{}")
        {
            return Array.Empty<CertificationScopeDimension>();
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!TryProperty(root, "dimensions", out var dimensions) || dimensions.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<CertificationScopeDimension>();
            }

            var result = new List<CertificationScopeDimension>();
            foreach (var dimension in dimensions.EnumerateArray())
            {
                if (dimension.ValueKind != JsonValueKind.Object || !TryProperty(dimension, "type", out var typeValue))
                {
                    continue;
                }

                var type = NormalizeDimensionType(typeValue.ToString());
                if (!IsSupportedWizardDimension(type))
                {
                    throw new ArgumentException($"La dimensión de certificación '{typeValue}' no está soportada.", nameof(json));
                }

                var ids = GuidSet(dimension, "ids", "values")
                    .Where(x => x != Guid.Empty)
                    .Distinct()
                    .ToArray();
                if (ids.Length == 0)
                {
                    continue;
                }

                result.Add(new CertificationScopeDimension(
                    type,
                    ids,
                    Bool(dimension, true, "includeDescendants")));

                if (result.Count > 8)
                {
                    throw new ArgumentException("Una campaña admite como máximo 8 dimensiones de alcance.", nameof(json));
                }
            }

            return result;
        }
        catch (JsonException ex)
        {
            throw new ArgumentException("El alcance de la campaña no contiene JSON válido.", nameof(json), ex);
        }
    }

    private static HashSet<long> DimensionLongSet(
        JsonElement root,
        params string[] acceptedTypes
    )
    {
        var result = new HashSet<long>();
        if (!TryProperty(root, "dimensions", out var dimensions) || dimensions.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        var normalizedTypes = acceptedTypes.Select(NormalizeDimensionType).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var dimension in dimensions.EnumerateArray())
        {
            if (dimension.ValueKind != JsonValueKind.Object || !TryProperty(dimension, "type", out var typeValue))
            {
                continue;
            }
            if (!normalizedTypes.Contains(NormalizeDimensionType(typeValue.ToString())))
            {
                continue;
            }
            result.UnionWith(LongSet(dimension, "ids", "values"));
        }

        return result;
    }

    public static string NormalizeDimensionType(
        string value
    )
    {
        var raw = (value ?? string.Empty).Trim();
        var normalized = string.Concat(raw.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return normalized switch
        {
            "person" or "persona" or "persons" => "Person",
            "account" or "cuenta" or "accounts" => "Account",
            "organizationunit" or "organization" or "unidadorganizativa" or "rama" => "OrganizationUnit",
            "costcenter" or "centrodecosto" or "centrocosto" => "CostCenter",
            "position" or "posicion" or "posicionlaboral" => "Position",
            "laborrole" or "functionalrole" or "rollaboral" => "LaborRole",
            "role" or "technicalrole" or "roltecnico" => "TechnicalRole",
            "permission" or "technicalpermission" or "permisotecnico" => "TechnicalPermission",
            "criticalpermissions" or "permisoscriticos" => "CriticalPermissions",
            "technicalplatform" or "platform" or "plataformatecnica" => "TechnicalPlatform",
            "businessapplication" or "application" or "aplicacion" => "Application",
            "connector" or "conector" => "Connector",
            "tribe" => "Tribe",
            "squad" => "Squad",
            "chapter" => "Chapter",
            "guild" => "Guild",
            "agilerole" or "rolagil" => "AgileRole",
            _ => raw
        };
    }

    private static bool IsSupportedWizardDimension(
        string type
    )
    {
        return type is "OrganizationUnit" or "CostCenter" or "Position" or "LaborRole" or "Person" or "Account" or "TechnicalPlatform" or "Application" or "TechnicalRole" or "TechnicalPermission" or "CriticalPermissions" or "Tribe" or "Squad" or "Chapter" or "Guild" or "AgileRole";
    }

    private static HashSet<long> LongSet(
        JsonElement root,
        params string[] names
    )
    {
        foreach (var name in names)
        {
            if (!TryProperty(root, name, out var value))
            {
                continue;
            }
            var result = new HashSet<long>();
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var number))
                    {
                        result.Add(number);
                    }
                    else if (item.ValueKind == JsonValueKind.String && long.TryParse(item.GetString(), out number))
                    {
                        result.Add(number);
                    }
                }
            }
            else if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var single))
            {
                result.Add(single);
            }
            else if (value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), out single))
            {
                result.Add(single);
            }
            return result;
        }
        return new HashSet<long>();
    }

    private static HashSet<Guid> GuidSet(
        JsonElement root,
        params string[] names
    )
    {
        foreach (var name in names)
        {
            if (!TryProperty(root, name, out var value))
            {
                continue;
            }
            var result = new HashSet<Guid>();
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    if (Guid.TryParse(item.ToString(), out var id) && id != Guid.Empty)
                    {
                        result.Add(id);
                    }
                }
            }
            else if (Guid.TryParse(value.ToString(), out var single) && single != Guid.Empty)
            {
                result.Add(single);
            }
            return result;
        }
        return new HashSet<Guid>();
    }

    private static HashSet<string> StringSet(
        JsonElement root,
        params string[] names
    )
    {
        foreach (var name in names)
        {
            if (!TryProperty(root, name, out var value))
            {
                continue;
            }
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                {
                    var text = item.ToString().Trim();
                    if (text.Length > 0)
                    {
                        result.Add(text);
                    }
                }
            }
            else
            {
                var text = value.ToString().Trim();
                if (text.Length > 0)
                {
                    result.Add(text);
                }
            }
            return result;
        }
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    private static bool Bool(
        JsonElement root,
        bool fallback,
        params string[] names
    )
    {
        foreach (var name in names)
        {
            if (!TryProperty(root, name, out var value))
            {
                continue;
            }
            if (value.ValueKind == JsonValueKind.True)
            {
                return true;
            }
            if (value.ValueKind == JsonValueKind.False)
            {
                return false;
            }
            if (bool.TryParse(value.ToString(), out var parsed))
            {
                return parsed;
            }
        }
        return fallback;
    }

    private static bool TryProperty(
        JsonElement root,
        string name,
        out JsonElement value
    )
    {
        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }
}
