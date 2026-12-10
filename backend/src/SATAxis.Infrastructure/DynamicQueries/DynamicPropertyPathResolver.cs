using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.DynamicQueries;

internal sealed class DynamicPropertyPathResolver
{
    private static readonly NullabilityInfoContext Nullability = new();

    private readonly IEntityType _rootEntityType;
    private readonly Type _rootContractType;
    private readonly int _maximumDepth;
    private readonly ConcurrentDictionary<string, DynamicResolvedPath> _cache = new(StringComparer.OrdinalIgnoreCase);

    public DynamicPropertyPathResolver(
        IEntityType rootEntityType,
        Type rootContractType,
        int maximumDepth
    )
    {
        _rootEntityType = rootEntityType;
        _rootContractType = rootContractType;
        _maximumDepth = maximumDepth;
    }

    public DynamicResolvedPath Resolve(
        string rawPath,
        string errorCode,
        string field
    )
    {
        var normalized = NormalizeSyntax(rawPath, errorCode, field);
        return _cache.GetOrAdd(normalized, path => ResolveCore(path, errorCode, field));
    }

    public DynamicResolvedPath ResolveScalar(
        string rawPath,
        string notFoundCode,
        string nonScalarCode,
        string field
    )
    {
        var path = Resolve(rawPath, notFoundCode, field);
        if (path.FinalContractProperty is null || path.FinalNavigation is not null)
        {
            throw DynamicEntityQueryException.BadRequest(
                nonScalarCode,
                $"La ruta '{rawPath}' debe terminar en una propiedad escalar del DTO público.",
                field);
        }

        return path;
    }

    public DynamicResolvedPath ResolveNavigation(
        string rawPath,
        string field
    )
    {
        var path = Resolve(rawPath, "EXPAND_FIELD_NOT_FOUND", field);
        if (path.FinalNavigation is null)
        {
            throw DynamicEntityQueryException.BadRequest(
                "EXPAND_PATH_IS_NOT_NAVIGATION",
                $"La ruta '{rawPath}' no termina en una navegación del DTO público.",
                field);
        }

        return path;
    }

    public IEnumerable<DynamicResolvedPath> PublicScalarPaths()
    {
        return PublicContractProperties(_rootContractType)
            .Where(property => IsMappedScalar(_rootEntityType, property)
                || !TryGetNavigationContractType(property, out _, out _))
            .Select(property => Resolve(property.Name, "FIELD_NOT_FOUND", "fields"));
    }

    public IEnumerable<DynamicResolvedPath> PublicNavigationPaths()
    {
        return PublicContractProperties(_rootContractType)
            .Where(property => !IsMappedScalar(_rootEntityType, property)
                && TryGetNavigationContractType(property, out _, out _))
            .Select(property => ResolveNavigation(property.Name, "expand"));
    }

    private string NormalizeSyntax(
        string rawPath,
        string errorCode,
        string field
    )
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            throw DynamicEntityQueryException.BadRequest(errorCode, "La ruta de propiedad es obligatoria.", field);
        }

        var trimmed = rawPath.Trim();
        var segments = trimmed.Split('.');
        if (segments.Length > _maximumDepth)
        {
            throw DynamicEntityQueryException.BadRequest(
                "EXPAND_DEPTH_EXCEEDED",
                $"La ruta '{rawPath}' supera la profundidad máxima de {_maximumDepth} segmentos.",
                field);
        }

        foreach (var segment in segments)
        {
            if (!IsSimpleIdentifier(segment))
            {
                throw DynamicEntityQueryException.BadRequest(
                    errorCode,
                    $"La ruta '{rawPath}' contiene un segmento no permitido.",
                    field);
            }
        }

        return string.Join('.', segments).ToLowerInvariant();
    }

    private DynamicResolvedPath ResolveCore(
        string normalizedPath,
        string errorCode,
        string field
    )
    {
        var requestedSegments = normalizedPath.Split('.');
        var resolvedSegments = new List<DynamicResolvedPathSegment>(requestedSegments.Length);
        var currentEntityType = _rootEntityType;
        var currentContractType = _rootContractType;

        for (var index = 0; index < requestedSegments.Length; index++)
        {
            var requested = requestedSegments[index];
            var contractProperty = FindContractProperty(currentContractType, requested);
            if (contractProperty is null)
            {
                throw DynamicEntityQueryException.BadRequest(
                    errorCode,
                    $"No existe una propiedad pública consultable para la ruta '{normalizedPath}' en el DTO {currentContractType.Name}.",
                    field);
            }

            if (!IsMappedScalar(currentEntityType, contractProperty)
                && TryGetNavigationContractType(contractProperty, out var targetContractType, out var isCollection))
            {
                var navigation = FindNavigation(currentEntityType, contractProperty);
                if (navigation is null || navigation.IsCollection != isCollection)
                {
                    throw DynamicEntityQueryException.BadRequest(
                        errorCode,
                        $"La propiedad '{contractProperty.Name}' del DTO no corresponde a una navegación EF compatible.",
                        field);
                }

                resolvedSegments.Add(new DynamicResolvedPathSegment(
                    contractProperty.Name,
                    contractProperty,
                    new[] { DynamicEntityPathSegment.ForNavigation(navigation) },
                    navigation));
                currentEntityType = navigation.TargetEntityType;
                currentContractType = targetContractType;
                continue;
            }

            if (index != requestedSegments.Length - 1)
            {
                throw DynamicEntityQueryException.BadRequest(
                    errorCode,
                    $"La propiedad escalar '{contractProperty.Name}' no puede tener segmentos hijos.",
                    field);
            }

            var access = ResolveScalarAccess(currentEntityType, contractProperty);
            if (access.Count == 0)
            {
                throw DynamicEntityQueryException.BadRequest(
                    errorCode,
                    $"La propiedad '{contractProperty.Name}' del DTO no posee una traducción EF pública y consultable.",
                    field);
            }

            resolvedSegments.Add(new DynamicResolvedPathSegment(
                contractProperty.Name,
                contractProperty,
                access,
                null));
        }

        return new DynamicResolvedPath(resolvedSegments);
    }

    private static bool IsMappedScalar(IEntityType entityType, PropertyInfo contractProperty) =>
        FindProperty(entityType, contractProperty.Name) is { } property
        && TypesAreCompatible(contractProperty.PropertyType, property.ClrType);

    private static IReadOnlyList<DynamicEntityPathSegment> ResolveScalarAccess(
        IEntityType entityType,
        PropertyInfo contractProperty
    )
    {
        if ((entityType.ClrType == typeof(ConnectorRawSnapshot) || entityType.ClrType == typeof(DetectedAccount))
            && contractProperty.Name == nameof(ConnectorRawSnapshotDynamicQueryDto.TechnicalPlatformId))
        {
            // La Plataforma de la captura procede del snapshot de su ejecución. Los padres
            // conservados para auditoría no ocultan la plataforma de la evidencia vigente.
            var run = entityType.FindNavigation(nameof(ConnectorRawSnapshot.ConnectorRun))!;
            var platform = run.TargetEntityType.FindNavigation(nameof(ConnectorRun.TechnicalPlatform))!;
            return new[]
            {
                DynamicEntityPathSegment.ForNavigation(run, preserveDeletedContext: true),
                DynamicEntityPathSegment.ForNavigation(platform),
                DynamicEntityPathSegment.ForProperty(platform.TargetEntityType.FindProperty(nameof(PublicEntity.PublicId))!)
            };
        }

        if (string.Equals(contractProperty.Name, "Id", StringComparison.OrdinalIgnoreCase)
            && typeof(PublicEntity).IsAssignableFrom(entityType.ClrType)
            && FindProperty(entityType, nameof(PublicEntity.PublicId)) is { } publicId)
        {
            return new[] { DynamicEntityPathSegment.ForProperty(publicId) };
        }

        if (FindProperty(entityType, contractProperty.Name) is { } directProperty
            && TypesAreCompatible(contractProperty.PropertyType, directProperty.ClrType)
            && !IsInternalNumericIdentifier(directProperty))
        {
            return new[] { DynamicEntityPathSegment.ForProperty(directProperty) };
        }

        var contractType = Nullable.GetUnderlyingType(contractProperty.PropertyType) ?? contractProperty.PropertyType;
        if (contractType != typeof(Guid) || !IsIdentifierName(contractProperty.Name))
        {
            return Array.Empty<DynamicEntityPathSegment>();
        }

        var internalForeignKey = FindProperty(
            entityType,
            contractProperty.Name,
            includeJsonIgnored: true);
        if (internalForeignKey is null || !IsInternalNumericIdentifier(internalForeignKey))
        {
            return Array.Empty<DynamicEntityPathSegment>();
        }

        var navigation = entityType.GetNavigations()
            .FirstOrDefault(candidate =>
                candidate.IsOnDependent
                && candidate.ForeignKey.Properties.Contains(internalForeignKey)
                && candidate.PropertyInfo?.GetMethod?.IsPublic == true);
        var referencedPublicId = navigation?.TargetEntityType.FindProperty(nameof(PublicEntity.PublicId));
        if (navigation is null || referencedPublicId?.ClrType != typeof(Guid))
        {
            return Array.Empty<DynamicEntityPathSegment>();
        }

        return new[]
        {
            DynamicEntityPathSegment.ForNavigation(navigation),
            DynamicEntityPathSegment.ForProperty(referencedPublicId)
        };
    }

    private static PropertyInfo? FindContractProperty(
        Type contractType,
        string requested
    )
    {
        return PublicContractProperties(contractType)
            .FirstOrDefault(property => Matches(requested, property.Name, property));
    }

    private static IEnumerable<PropertyInfo> PublicContractProperties(
        Type contractType
    )
    {
        return contractType.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.GetMethod?.IsPublic == true && !IsIgnoredForJson(property));
    }

    private static IProperty? FindProperty(
        IEntityType entityType,
        string requested,
        bool includeJsonIgnored = false
    )
    {
        var entityHierarchy = new[] { entityType }
            .Concat(entityType.GetAllBaseTypes())
            .ToArray();
        foreach (var clrProperty in entityType.ClrType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (clrProperty.GetMethod?.IsPublic != true || !Matches(requested, clrProperty.Name, clrProperty))
            {
                continue;
            }

            var property = entityType.FindProperty(clrProperty.Name)
                           ?? entityHierarchy
                               .Select(type => type.FindDeclaredProperty(clrProperty.Name))
                               .FirstOrDefault(candidate => candidate is not null);
            if (property is not null && (includeJsonIgnored || !IsIgnoredForJson(clrProperty)))
            {
                return property;
            }
        }

        return null;
    }

    private static INavigationBase? FindNavigation(
        IEntityType entityType,
        PropertyInfo contractProperty
    )
    {
        return entityType.GetNavigations()
            .Cast<INavigationBase>()
            .Concat(entityType.GetSkipNavigations())
            .FirstOrDefault(navigation =>
            {
                var clrProperty = navigation.PropertyInfo;
                return clrProperty?.GetMethod?.IsPublic == true
                       && !IsIgnoredForJson(clrProperty)
                       && Matches(contractProperty.Name, navigation.Name, clrProperty);
            });
    }

    internal static bool TryGetNavigationContractType(
        PropertyInfo property,
        out Type targetType,
        out bool isCollection
    )
    {
        var propertyType = property.PropertyType;
        if (propertyType != typeof(string)
            && propertyType != typeof(byte[])
            && propertyType != typeof(JsonElement)
            && propertyType != typeof(object))
        {
            var enumerable = propertyType.IsGenericType
                && typeof(IEnumerable).IsAssignableFrom(propertyType)
                ? propertyType.GetGenericArguments().FirstOrDefault()
                : propertyType.GetInterfaces()
                    .FirstOrDefault(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                    ?.GetGenericArguments()[0];
            if (enumerable is not null && !IsScalarType(enumerable))
            {
                targetType = enumerable;
                isCollection = true;
                return true;
            }

            var nullableType = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
            if (!IsScalarType(nullableType))
            {
                targetType = nullableType;
                isCollection = false;
                return true;
            }
        }

        targetType = null!;
        isCollection = false;
        return false;
    }

    private static bool IsScalarType(
        Type type
    )
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;
        return target.IsPrimitive
               || target.IsEnum
               || target == typeof(string)
               || target == typeof(decimal)
               || target == typeof(Guid)
               || target == typeof(DateTime)
               || target == typeof(DateTimeOffset)
               || target == typeof(DateOnly)
               || target == typeof(TimeOnly)
               || target == typeof(byte[])
               || target == typeof(JsonElement);
    }

    private static bool TypesAreCompatible(
        Type contractType,
        Type entityType
    )
    {
        var contractTarget = Nullable.GetUnderlyingType(contractType) ?? contractType;
        var entityTarget = Nullable.GetUnderlyingType(entityType) ?? entityType;
        return contractTarget == entityTarget;
    }

    private static bool Matches(
        string requested,
        string canonicalName,
        PropertyInfo property
    )
    {
        if (string.Equals(requested, canonicalName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var jsonName = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name;
        return !string.IsNullOrWhiteSpace(jsonName)
               && string.Equals(requested, jsonName, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsIgnoredForJson(
        PropertyInfo property
    )
    {
        var attribute = property.GetCustomAttribute<JsonIgnoreAttribute>();
        return attribute?.Condition == JsonIgnoreCondition.Always;
    }

    private static bool IsInternalNumericIdentifier(
        IProperty property
    )
    {
        if (!IsIdentifierName(property.Name))
        {
            return false;
        }
        var propertyType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        return propertyType == typeof(byte)
               || propertyType == typeof(short)
               || propertyType == typeof(int)
               || propertyType == typeof(long);
    }

    private static bool IsIdentifierName(
        string propertyName
    )
    {
        return string.Equals(propertyName, "Id", StringComparison.OrdinalIgnoreCase)
           || propertyName.EndsWith("Id", StringComparison.OrdinalIgnoreCase)
           || propertyName.EndsWith("Ids", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSimpleIdentifier(
        string value
    )
    {
        if (string.IsNullOrWhiteSpace(value)
            || !(char.IsLetter(value[0]) || value[0] == '_'))
        {
            return false;
        }

        for (var index = 1; index < value.Length; index++)
        {
            if (!char.IsLetterOrDigit(value[index]) && value[index] != '_')
            {
                return false;
            }
        }

        return true;
    }

    internal static bool IsNullable(
        PropertyInfo property
    )
    {
        return Nullable.GetUnderlyingType(property.PropertyType) is not null
           || (!property.PropertyType.IsValueType
               && Nullability.Create(property).ReadState != NullabilityState.NotNull);
    }
}
