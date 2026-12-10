using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Certification;

public static class CertificationScopeDefinitionParser
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> OrganizationalTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        CertificationOrganizationalDimensionTypes.Company,
        CertificationOrganizationalDimensionTypes.OrganizationUnit,
        CertificationOrganizationalDimensionTypes.Position,
        CertificationOrganizationalDimensionTypes.LaborRole,
        CertificationOrganizationalDimensionTypes.Person,
        CertificationOrganizationalDimensionTypes.Tribe,
        CertificationOrganizationalDimensionTypes.Squad,
        CertificationOrganizationalDimensionTypes.Chapter,
        CertificationOrganizationalDimensionTypes.Guild,
        CertificationOrganizationalDimensionTypes.AgileRole
    };

    private static readonly HashSet<string> TechnicalTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        CertificationTechnicalDimensionTypes.TechnicalPlatform,
        CertificationTechnicalDimensionTypes.Application,
        CertificationTechnicalDimensionTypes.Connector,
        CertificationTechnicalDimensionTypes.TechnicalRole,
        CertificationTechnicalDimensionTypes.TechnicalPermission
    };

    public static CertificationScopeDefinition Parse(
        string json
    )
    {
        if (string.IsNullOrWhiteSpace(json) || json.Trim() == "{}")
        {
            throw new ValidationException("La definición de certificación está vacía.");
        }

        try
        {
            var definition = JsonSerializer.Deserialize<CertificationScopeDefinition>(json, SerializerOptions)
                ?? throw new ValidationException("La definición de certificación está vacía.");
            return NormalizeAndValidate(definition);
        }
        catch (JsonException ex)
        {
            throw new ValidationException("La definición de certificación no contiene JSON válido.", ex);
        }
    }

    public static CertificationScopeDefinition NormalizeAndValidate(
        CertificationScopeDefinition definition,
        bool rejectDuplicateIds = false
    )
    {
        ArgumentNullException.ThrowIfNull(definition);

        return new CertificationScopeDefinition(
            NormalizeOrientation(definition.Orientation),
            NormalizeOrganizationalSelection(definition.OrganizationalSelection, rejectDuplicateIds),
            NormalizeTechnicalSelection(definition.TechnicalSelection, rejectDuplicateIds));
    }

    private static CertificationOrganizationalSelection NormalizeOrganizationalSelection(
        CertificationOrganizationalSelection? selection,
        bool rejectDuplicateIds
    )
    {
        if (selection is null)
        {
            throw new ValidationException("La selección organizativa es obligatoria.");
        }

        var dimensions = selection.Dimensions ?? Array.Empty<CertificationOrganizationalDimension>();
        ValidateSelectionHasMeaning(selection.All, dimensions.Count, "organizativa");

        var normalized = new List<CertificationOrganizationalDimension>(dimensions.Count);
        var seenTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasInclusion = selection.All;
        foreach (var dimension in dimensions)
        {
            if (dimension is null)
            {
                throw new ValidationException("La selección organizativa contiene una dimensión vacía.");
            }

            var type = NormalizeOrganizationalType(dimension.Type);
            if (!seenTypes.Add(type))
            {
                throw new ValidationException($"La dimensión organizativa '{DimensionLabel(type)}' está repetida.");
            }

            if (dimension.IncludeDescendants
                && !string.Equals(type, CertificationOrganizationalDimensionTypes.OrganizationUnit, StringComparison.Ordinal))
            {
                throw new ValidationException(
                    "Incluir descendientes sólo se admite para la dimensión Unidad organizativa.");
            }

            var ids = NormalizeDimensionIds(
                dimension.IncludedIds,
                dimension.ExcludedIds,
                type,
                selection.All,
                hasInclusion,
                rejectDuplicateIds);
            hasInclusion |= ids.Included.Count > 0;
            normalized.Add(new CertificationOrganizationalDimension(
                type,
                ids.Included,
                ids.Excluded,
                dimension.IncludeDescendants));
        }

        return new CertificationOrganizationalSelection(selection.All, normalized);
    }

    private static CertificationTechnicalSelection NormalizeTechnicalSelection(
        CertificationTechnicalSelection? selection,
        bool rejectDuplicateIds
    )
    {
        if (selection is null)
        {
            throw new ValidationException("La selección técnica es obligatoria.");
        }

        var dimensions = selection.Dimensions ?? Array.Empty<CertificationTechnicalDimension>();
        ValidateSelectionHasMeaning(selection.All, dimensions.Count, "técnica");

        var normalized = new List<CertificationTechnicalDimension>(dimensions.Count);
        var seenTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasInclusion = selection.All;
        foreach (var dimension in dimensions)
        {
            if (dimension is null)
            {
                throw new ValidationException("La selección técnica contiene una dimensión vacía.");
            }

            var type = NormalizeTechnicalType(dimension.Type);
            if (!seenTypes.Add(type))
            {
                throw new ValidationException($"La dimensión técnica '{DimensionLabel(type)}' está repetida.");
            }

            var ids = NormalizeDimensionIds(
                dimension.IncludedIds,
                dimension.ExcludedIds,
                type,
                selection.All,
                hasInclusion,
                rejectDuplicateIds);
            hasInclusion |= ids.Included.Count > 0;
            normalized.Add(new CertificationTechnicalDimension(
                type,
                ids.Included,
                ids.Excluded));
        }

        return new CertificationTechnicalSelection(selection.All, normalized);
    }

    private static void ValidateSelectionHasMeaning(
        bool selectsAll,
        int dimensionCount,
        string category
    )
    {
        if (!selectsAll && dimensionCount == 0)
        {
            throw new ValidationException($"La selección {category} vacía no significa Todos; activá Incluir todo o agregá una dimensión.");
        }
    }

    private static string NormalizeOrientation(
        string? orientation
    )
    {
        if (string.Equals(orientation, CertificationScopeOrientations.OrganizationalToTechnical, StringComparison.OrdinalIgnoreCase))
        {
            return CertificationScopeOrientations.OrganizationalToTechnical;
        }
        if (string.Equals(orientation, CertificationScopeOrientations.TechnicalToOrganizational, StringComparison.OrdinalIgnoreCase))
        {
            return CertificationScopeOrientations.TechnicalToOrganizational;
        }

        throw new ValidationException(
            "La orientación debe ser OrganizationalToTechnical o TechnicalToOrganizational.");
    }

    private static string NormalizeOrganizationalType(
        string? type
    )
    {
        var normalized = NormalizeType(type);
        if (string.Equals(normalized, "CostCenter", StringComparison.OrdinalIgnoreCase))
        {
            throw new ValidationException("Centro de Costos no es una dimensión válida para certificaciones.");
        }
        if (!OrganizationalTypes.Contains(normalized))
        {
            throw new ValidationException($"La dimensión '{DimensionLabel(normalized)}' no pertenece a la selección organizativa.");
        }
        return OrganizationalTypes.Single(x => string.Equals(x, normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeTechnicalType(
        string? type
    )
    {
        var normalized = NormalizeType(type);
        if (string.Equals(normalized, "CostCenter", StringComparison.OrdinalIgnoreCase))
        {
            throw new ValidationException("Centro de Costos no es una dimensión válida para certificaciones.");
        }
        if (!TechnicalTypes.Contains(normalized))
        {
            throw new ValidationException($"La dimensión '{DimensionLabel(normalized)}' no pertenece a la selección técnica.");
        }
        return TechnicalTypes.Single(x => string.Equals(x, normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeType(
        string? type
    )
    {
        if (string.IsNullOrWhiteSpace(type))
        {
            throw new ValidationException("El tipo de dimensión es obligatorio.");
        }

        var normalized = CertificationScope.NormalizeDimensionType(type);
        var raw = string.Concat(type.Trim().Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return raw is "company" or "empresa" ? CertificationOrganizationalDimensionTypes.Company : normalized;
    }

    private static (IReadOnlyList<Guid> Included, IReadOnlyList<Guid> Excluded) NormalizeDimensionIds(
        IReadOnlyList<Guid>? includedIds,
        IReadOnlyList<Guid>? excludedIds,
        string type,
        bool selectsAll,
        bool hasPriorInclusion,
        bool rejectDuplicateIds
    )
    {
        var included = NormalizeIds(includedIds, type, "incluidos", rejectDuplicateIds);
        var excluded = NormalizeIds(excludedIds, type, "excluidos", rejectDuplicateIds);

        if (selectsAll && included.Count > 0)
        {
            throw new ValidationException($"La dimensión '{DimensionLabel(type)}' no puede incluir elementos específicos cuando Incluir todo está activado.");
        }
        if (selectsAll && excluded.Count == 0)
        {
            throw new ValidationException($"La dimensión '{DimensionLabel(type)}' debe excluir al menos un elemento cuando Incluir todo está activado.");
        }
        if (included.Count == 0 && excluded.Count == 0)
        {
            throw new ValidationException($"La dimensión '{DimensionLabel(type)}' debe contener al menos un elemento incluido o excluido.");
        }
        if (excluded.Count > 0 && !hasPriorInclusion && included.Count == 0)
        {
            throw new ValidationException($"Para excluir en la dimensión '{DimensionLabel(type)}', incluí elementos en una dimensión anterior o en la actual, o activá Incluir todo.");
        }

        return (included, excluded);
    }

    private static IReadOnlyList<Guid> NormalizeIds(
        IReadOnlyList<Guid>? ids,
        string type,
        string label,
        bool rejectDuplicates
    )
    {
        if (ids is null)
        {
            return Array.Empty<Guid>();
        }
        if (ids.Any(id => id == Guid.Empty))
        {
            throw new ValidationException($"La dimensión '{DimensionLabel(type)}' contiene identificadores {label} inválidos.");
        }
        var unique = ids.Distinct().ToArray();
        if (rejectDuplicates && unique.Length != ids.Count)
            throw new ValidationException($"La dimensión '{DimensionLabel(type)}' contiene identificadores {label} repetidos.");
        return unique;
    }

    private static string DimensionLabel(string type) => type switch
    {
        CertificationOrganizationalDimensionTypes.Company => "Empresa",
        CertificationOrganizationalDimensionTypes.OrganizationUnit => "Unidad organizativa",
        CertificationOrganizationalDimensionTypes.Position => "Posición laboral",
        CertificationOrganizationalDimensionTypes.LaborRole => "Rol laboral",
        CertificationOrganizationalDimensionTypes.Person => "Identidad",
        CertificationOrganizationalDimensionTypes.AgileRole => "Rol Agile",
        CertificationTechnicalDimensionTypes.TechnicalPlatform => "Plataforma técnica",
        CertificationTechnicalDimensionTypes.Application => "Aplicación",
        CertificationTechnicalDimensionTypes.Connector => "Conector",
        CertificationTechnicalDimensionTypes.TechnicalRole => "Rol técnico",
        CertificationTechnicalDimensionTypes.TechnicalPermission => "Permiso técnico",
        _ => type
    };
}
