using System.Collections;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.DynamicQueries;

internal sealed class DynamicEntityQueryExecutor<TEntity> where TEntity : class
{
    private static readonly MethodInfo EnumerableAnyMethod = typeof(Enumerable).GetMethods()
        .Single(method => method.Name == nameof(Enumerable.Any) && method.GetParameters().Length == 2);
    private static readonly MethodInfo EnumerableContainsMethod = typeof(Enumerable).GetMethods()
        .Single(method => method.Name == nameof(Enumerable.Contains) && method.GetParameters().Length == 2);
    private static readonly MethodInfo EnumerableCountMethod = typeof(Enumerable).GetMethods()
        .Single(method => method.Name == nameof(Enumerable.Count) && method.GetParameters().Length == 1);
    private static readonly MethodInfo EnumerableCountPredicateMethod = typeof(Enumerable).GetMethods()
        .Single(method => method.Name == nameof(Enumerable.Count) && method.GetParameters().Length == 2);
    private static readonly MethodInfo EfPropertyMethod = typeof(EF).GetMethods()
        .Single(method => method.Name == nameof(EF.Property) && method.IsGenericMethodDefinition);
    private static readonly MethodInfo LikeMethod = typeof(DbFunctionsExtensions).GetMethods()
        .Single(method => method.Name == nameof(DbFunctionsExtensions.Like)
                          && method.GetParameters().Length == 3
                          && method.GetParameters()[1].ParameterType == typeof(string));

    private readonly SataxisDbContext _db;
    private readonly DynamicEntityQueryOptions _options;
    private readonly IEntityType _entityType;
    private readonly Type _contractType;
    private readonly IKey _primaryKey;
    private readonly DynamicPropertyPathResolver _paths;
    private readonly Func<IQueryable<TEntity>, IQueryable<TEntity>>? _rootScope;

    public DynamicEntityQueryExecutor(
        SataxisDbContext db,
        DynamicEntityQueryOptions options,
        Type? contractType = null,
        Func<IQueryable<TEntity>, IQueryable<TEntity>>? rootScope = null
    )
    {
        _db = db;
        _options = ValidateOptions(options);
        _entityType = db.Model.FindEntityType(typeof(TEntity))
            ?? throw new InvalidOperationException($"El tipo {typeof(TEntity).Name} no pertenece al modelo EF de SATAxis.");
        _contractType = contractType ?? typeof(TEntity);
        _primaryKey = _entityType.FindPrimaryKey()
            ?? throw new InvalidOperationException($"La entidad {typeof(TEntity).Name} no posee una clave primaria EF.");
        _paths = new DynamicPropertyPathResolver(_entityType, _contractType, _options.MaximumPropertyPathDepth);
        _rootScope = rootScope;
    }

    public async Task<DynamicEntitySearchResult> SearchAsync(
        EntityGetManyDto request,
        CancellationToken cancellationToken
    )
    {
        var normalized = NormalizeSearch(request);
        var query = CreateRootQuery(normalized.IncludeDeleted, normalized.IncludeDeletedReferencedEntities);

        if (normalized.Filter is not null)
        {
            var parameter = Expression.Parameter(typeof(TEntity), "entity");
            var body = BuildFilterGroupExpression(
                parameter,
                normalized.Filter,
                normalized.IncludeDeletedReferencedEntities);
            query = query.Where(Expression.Lambda<Func<TEntity, bool>>(body, parameter));
        }

        long? recordCount = null;
        long? pageCount = null;
        if (normalized.GetPaginationInfo)
        {
            recordCount = await query.LongCountAsync(cancellationToken);
            pageCount = recordCount == 0
                ? 0
                : (recordCount.Value + normalized.Size - 1) / normalized.Size;
        }

        query = ApplyOrdering(query, normalized.Orders, normalized.IncludeDeletedReferencedEntities);
        var skip = checked((normalized.Page - 1) * normalized.Size);
        var pageQuery = query.Skip(skip).Take(normalized.Size);

        var countRows = await ProjectCountsAsync(
            pageQuery,
            normalized.Selection.Counts,
            normalized.IncludeDeletedReferencedEntities,
            cancellationToken);
        var entities = await MaterializeAsync(pageQuery, normalized.Selection.IncludePaths, cancellationToken);

        var records = new List<IReadOnlyDictionary<string, object?>>(entities.Count);
        for (var index = 0; index < entities.Count; index++)
        {
            records.Add(ShapeEntity(
                entities[index],
                normalized.Selection.Root,
                normalized.IncludeDeletedReferencedEntities,
                BuildCountLookup(normalized.Selection.Counts, countRows, index),
                string.Empty,
                Array.Empty<object>()));
        }

        return new DynamicEntitySearchResult(
            records,
            new DynamicEntityPaginationInfo(
                normalized.Page,
                normalized.Size,
                pageCount,
                recordCount));
    }

    public async Task<IReadOnlyDictionary<string, object?>> GetByIdAsync(
        string id,
        EntityGetSingleDto request,
        CancellationToken cancellationToken
    )
    {
        if (!typeof(PublicEntity).IsAssignableFrom(typeof(TEntity)))
        {
            throw DynamicEntityQueryException.BadRequest(
                "ENTITY_KEY_NOT_SUPPORTED",
                $"La entidad {typeof(TEntity).Name} no posee un identificador público consultable.",
                "id");
        }

        var identifierProperty = _entityType.FindProperty(nameof(PublicEntity.PublicId));
        if (identifierProperty is null)
        {
            throw DynamicEntityQueryException.BadRequest(
                "ENTITY_KEY_NOT_SUPPORTED",
                "La entidad no posee un identificador público consultable.",
                "id");
        }

        var convertedId = ConvertRouteId(id, identifierProperty.ClrType);
        var normalized = NormalizeSingle(request);
        var query = CreateRootQuery(normalized.IncludeDeleted, normalized.IncludeDeletedReferencedEntities);

        var parameter = Expression.Parameter(typeof(TEntity), "entity");
        var keyAccess = PropertyAccess(parameter, identifierProperty);
        var keyValue = Expression.Constant(convertedId, identifierProperty.ClrType);
        query = query.Where(Expression.Lambda<Func<TEntity, bool>>(
            Expression.Equal(keyAccess, keyValue),
            parameter));

        var countRows = await ProjectCountsAsync(
            query,
            normalized.Selection.Counts,
            normalized.IncludeDeletedReferencedEntities,
            cancellationToken);
        var entity = await MaterializeSingleAsync(query, normalized.Selection.IncludePaths, cancellationToken);
        if (entity is null)
        {
            throw DynamicEntityQueryException.NotFound();
        }

        return ShapeEntity(
            entity,
            normalized.Selection.Root,
            normalized.IncludeDeletedReferencedEntities,
            BuildCountLookup(normalized.Selection.Counts, countRows, 0),
            string.Empty,
            Array.Empty<object>());
    }

    private NormalizedSearch NormalizeSearch(
        EntityGetManyDto request
    )
    {
        var pagination = request.Pagination;
        var page = pagination?.Page ?? 1;
        var size = pagination?.Size ?? _options.DefaultPageSize;
        if (page <= 0)
        {
            throw DynamicEntityQueryException.BadRequest(
                "PAGINATION_PAGE_INVALID",
                "La página debe ser mayor que cero.",
                "pagination.page");
        }

        if (size <= 0 || size > _options.MaximumPageSize)
        {
            throw DynamicEntityQueryException.BadRequest(
                "PAGINATION_SIZE_INVALID",
                $"El tamaño de página debe estar entre 1 y {_options.MaximumPageSize}.",
                "pagination.size");
        }

        if ((long)(page - 1) * size > int.MaxValue)
        {
            throw DynamicEntityQueryException.BadRequest(
                "PAGINATION_PAGE_INVALID",
                "La página solicitada supera el rango admitido.",
                "pagination.page");
        }

        var orders = NormalizeOrders(request.Order);
        var selection = BuildSelection(request.Fields, request.Expand);
        var filter = request.Filter is null ? null : NormalizeFilterGroup(request.Filter);
        ValidateSoftDeleteFlags(request.IncludeDeleted);
        return new NormalizedSearch(
            filter,
            orders,
            selection,
            page,
            size,
            request.GetPaginationInfo,
            request.IncludeDeleted,
            request.IncludeDeletedReferencedEntities);
    }

    private NormalizedSingle NormalizeSingle(
        EntityGetSingleDto request
    )
    {
        ValidateSoftDeleteFlags(request.IncludeDeleted);
        return new NormalizedSingle(
            BuildSelection(request.Fields, request.Expand),
            request.IncludeDeleted,
            request.IncludeDeletedReferencedEntities);
    }

    private IReadOnlyList<NormalizedOrder> NormalizeOrders(
        IReadOnlyList<QueryOrderDto>? requestedOrders
    )
    {
        var source = requestedOrders ?? Array.Empty<QueryOrderDto>();
        if (source.Count > _options.MaximumOrderFields)
        {
            throw DynamicEntityQueryException.BadRequest(
                "FILTER_TOO_COMPLEX",
                $"No se admiten más de {_options.MaximumOrderFields} campos de orden.",
                "order");
        }

        var result = new List<NormalizedOrder>(source.Count + 1);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var order in source)
        {
            if (order is null || string.IsNullOrWhiteSpace(order.Field))
            {
                throw DynamicEntityQueryException.BadRequest(
                    "ORDER_FIELD_NOT_FOUND",
                    "El campo de orden es obligatorio.",
                    "order.field");
            }

            var path = _paths.ResolveScalar(
                order.Field,
                "ORDER_FIELD_NOT_FOUND",
                "ORDER_FIELD_NOT_SCALAR",
                "order.field");
            if (path.TraversesCollection)
            {
                throw DynamicEntityQueryException.BadRequest(
                    "ORDER_FIELD_NOT_SCALAR",
                    $"La ruta de orden '{order.Field}' atraviesa una colección.",
                    "order.field");
            }

            if (!IsOrderable(path.FinalClrType))
            {
                throw DynamicEntityQueryException.BadRequest(
                    "ORDER_FIELD_NOT_SCALAR",
                    $"La propiedad '{path.CanonicalPath}' no posee un tipo ordenable.",
                    "order.field");
            }

            if (order.Direction is null)
            {
                throw DynamicEntityQueryException.BadRequest(
                    "ORDER_DIRECTION_INVALID",
                    "La dirección de orden es obligatoria.",
                    "order.direction");
            }

            if (seen.Add(path.CanonicalPath))
            {
                result.Add(new NormalizedOrder(path, order.Direction.Value));
            }
        }

        foreach (var keyProperty in _primaryKey.Properties)
        {
            var keyPath = DynamicResolvedPath.Internal(keyProperty);
            if (seen.Add(keyPath.CanonicalPath))
            {
                result.Add(new NormalizedOrder(keyPath, QueryOrderDirection.ASC));
            }
        }

        return result;
    }

    private NormalizedFilterGroup NormalizeFilterGroup(
        QueryFilterGroupDto root
    )
    {
        var nodeCount = 0;
        return NormalizeFilterGroup(root, 1, ref nodeCount);
    }

    private NormalizedFilterGroup NormalizeFilterGroup(
        QueryFilterGroupDto? group,
        int depth,
        ref int nodeCount
    )
    {
        if (group is null)
        {
            throw DynamicEntityQueryException.BadRequest(
                "FILTER_TOO_COMPLEX",
                "El árbol de filtros contiene un grupo nulo.",
                "filter");
        }

        if (depth > _options.MaximumFilterGroupDepth)
        {
            throw DynamicEntityQueryException.BadRequest(
                "FILTER_TOO_COMPLEX",
                $"El filtro supera la profundidad máxima de {_options.MaximumFilterGroupDepth} grupos.",
                "filter");
        }

        var filters = group.Filters ?? Array.Empty<QueryFilterParamDto>();
        var groups = group.Groups ?? Array.Empty<QueryFilterGroupDto>();
        if (filters.Length == 0 && groups.Length == 0)
        {
            throw DynamicEntityQueryException.BadRequest(
                "FILTER_TOO_COMPLEX",
                "Un grupo de filtros no puede estar completamente vacío.",
                "filter");
        }

        nodeCount++;
        if (nodeCount + filters.Length > _options.MaximumFilterNodes)
        {
            ThrowTooManyFilterNodes();
        }

        var normalizedFilters = new List<NormalizedFilter>(filters.Length);
        foreach (var filter in filters)
        {
            nodeCount++;
            if (nodeCount > _options.MaximumFilterNodes)
            {
                ThrowTooManyFilterNodes();
            }
            normalizedFilters.Add(NormalizeFilter(filter));
        }

        var normalizedGroups = new List<NormalizedFilterGroup>(groups.Length);
        foreach (var child in groups)
        {
            normalizedGroups.Add(NormalizeFilterGroup(child, depth + 1, ref nodeCount));
        }

        return new NormalizedFilterGroup(group.Operator, normalizedFilters, normalizedGroups);
    }

    private NormalizedFilter NormalizeFilter(
        QueryFilterParamDto? filter
    )
    {
        if (filter is null || string.IsNullOrWhiteSpace(filter.Field))
        {
            throw DynamicEntityQueryException.BadRequest(
                "FILTER_FIELD_REQUIRED",
                "El campo del filtro es obligatorio.",
                "filter.field");
        }

        var path = _paths.ResolveScalar(
            filter.Field,
            "FILTER_FIELD_NOT_FOUND",
            "FILTER_FIELD_NOT_FOUND",
            "filter.field");
        var targetType = Nullable.GetUnderlyingType(path.FinalClrType) ?? path.FinalClrType;
        if (filter.Operator is null)
        {
            throw DynamicEntityQueryException.BadRequest(
                "FILTER_OPERATOR_INVALID",
                "El operador del filtro es obligatorio.",
                "filter.operator");
        }
        var filterOperator = filter.Operator.Value;
        ValidateOperator(targetType, filterOperator, path.CanonicalPath);

        if (filter.Value.ValueKind == JsonValueKind.Undefined)
        {
            throw DynamicEntityQueryException.BadRequest(
                "FILTER_VALUE_INVALID",
                $"El filtro '{path.CanonicalPath}' requiere un valor.",
                "filter.value");
        }

        if (filter.Value.ValueKind == JsonValueKind.Null)
        {
            if (filterOperator is not QueryFilterOperator.EQUAL and not QueryFilterOperator.NOTEQUAL)
            {
                throw DynamicEntityQueryException.BadRequest(
                    "FILTER_NULL_VALUE_NOT_SUPPORTED",
                    $"El operador {filterOperator} no admite null.",
                    "filter.value");
            }

            if (!path.IsNullable)
            {
                throw DynamicEntityQueryException.BadRequest(
                    "FILTER_VALUE_INVALID",
                    $"La propiedad '{path.CanonicalPath}' no admite null.",
                    "filter.value");
            }

            return new NormalizedFilter(path, filterOperator, null, null, null, null);
        }

        if (filterOperator is QueryFilterOperator.IN or QueryFilterOperator.NOTIN)
        {
            if (filter.Value.ValueKind != JsonValueKind.Array)
            {
                throw DynamicEntityQueryException.BadRequest(
                    "FILTER_ARRAY_REQUIRED",
                    $"El operador {filterOperator} requiere un arreglo JSON.",
                    "filter.value");
            }

            var elements = filter.Value.EnumerateArray().ToArray();
            if (elements.Length == 0)
            {
                throw DynamicEntityQueryException.BadRequest(
                    "FILTER_ARRAY_EMPTY",
                    $"El operador {filterOperator} no admite un arreglo vacío.",
                    "filter.value");
            }

            var values = new List<object?>(elements.Length);
            foreach (var element in elements)
            {
                if (element.ValueKind == JsonValueKind.Null)
                {
                    throw DynamicEntityQueryException.BadRequest(
                        "FILTER_VALUE_INVALID",
                        "Los arreglos IN y NOTIN no admiten elementos null.",
                        "filter.value");
                }

                var converted = ConvertJsonValue(element, targetType, path.CanonicalPath);
                if (!values.Contains(converted))
                {
                    values.Add(converted);
                }
            }

            return new NormalizedFilter(path, filterOperator, null, values, null, null);
        }

        if (filterOperator is QueryFilterOperator.BETWEEN or QueryFilterOperator.NOTBETWEEN)
        {
            if (filter.Value.ValueKind != JsonValueKind.Array)
            {
                throw DynamicEntityQueryException.BadRequest(
                    "FILTER_ARRAY_REQUIRED",
                    $"El operador {filterOperator} requiere un arreglo JSON.",
                    "filter.value");
            }

            var elements = filter.Value.EnumerateArray().ToArray();
            if (elements.Length != 2)
            {
                throw DynamicEntityQueryException.BadRequest(
                    "FILTER_BETWEEN_REQUIRES_TWO_VALUES",
                    $"El operador {filterOperator} requiere exactamente dos límites.",
                    "filter.value");
            }

            var lower = elements[0].ValueKind == JsonValueKind.Null
                ? null
                : ConvertJsonValue(elements[0], targetType, path.CanonicalPath);
            var upper = elements[1].ValueKind == JsonValueKind.Null
                ? null
                : ConvertJsonValue(elements[1], targetType, path.CanonicalPath);
            if (lower is null && upper is null)
            {
                throw DynamicEntityQueryException.BadRequest(
                    "FILTER_VALUE_INVALID",
                    "Un rango debe tener al menos un límite no nulo.",
                    "filter.value");
            }

            return new NormalizedFilter(path, filterOperator, null, null, lower, upper);
        }

        return new NormalizedFilter(
            path,
            filterOperator,
            ConvertJsonValue(filter.Value, targetType, path.CanonicalPath),
            null,
            null,
            null);
    }

    private SelectionPlan BuildSelection(
        IReadOnlyList<string>? requestedFields,
        IReadOnlyList<string>? requestedExpands
    )
    {
        var fields = requestedFields ?? new[] { "*" };
        if (fields.Count == 0)
        {
            throw DynamicEntityQueryException.BadRequest(
                "FIELDS_EMPTY",
                "Fields debe contener al menos una selección.",
                "fields");
        }
        if (fields.Count > _options.MaximumSelectedFields)
        {
            throw DynamicEntityQueryException.BadRequest(
                "FILTER_TOO_COMPLEX",
                $"Fields no puede contener más de {_options.MaximumSelectedFields} elementos.",
                "fields");
        }

        var root = new SelectionNode(_entityType, _contractType);
        var inclusions = new List<string>();
        var exclusions = new List<string>();
        foreach (var raw in fields)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                throw DynamicEntityQueryException.BadRequest(
                    "FIELD_NOT_FOUND",
                    "Fields contiene una ruta vacía.",
                    "fields");
            }

            var trimmed = raw.Trim();
            if (trimmed.StartsWith("-", StringComparison.Ordinal))
            {
                if (trimmed.Length == 1)
                {
                    throw DynamicEntityQueryException.BadRequest("FIELD_NOT_FOUND", "La exclusión de Fields no contiene una ruta.", "fields");
                }
                exclusions.Add(trimmed[1..]);
            }
            else
            {
                inclusions.Add(trimmed);
            }
        }

        var seenInclusions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var inclusion in inclusions.Where(seenInclusions.Add))
        {
            AddField(root, inclusion, isExclusion: false);
        }

        var expands = requestedExpands ?? Array.Empty<string>();
        if (expands.Count > _options.MaximumExplicitExpands)
        {
            throw DynamicEntityQueryException.BadRequest(
                "EXPAND_DEPTH_EXCEEDED",
                $"Expand no puede contener más de {_options.MaximumExplicitExpands} elementos.",
                "expand");
        }

        var seenExpands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawExpand in expands)
        {
            if (string.IsNullOrWhiteSpace(rawExpand))
            {
                throw DynamicEntityQueryException.BadRequest(
                    "EXPAND_FIELD_NOT_FOUND",
                    "Expand contiene una ruta vacía.",
                    "expand");
            }

            var expand = rawExpand.Trim();
            if (!seenExpands.Add(expand))
            {
                continue;
            }

            if (expand.StartsWith('*'))
            {
                if (expand.Length == 1
                    || !int.TryParse(expand[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var depth)
                    || depth <= 0)
                {
                    throw DynamicEntityQueryException.BadRequest(
                        "EXPAND_DEPTH_EXCEEDED",
                        "El wildcard de Expand debe usar el formato *N con N mayor que cero.",
                        "expand");
                }
                if (depth > _options.MaximumExpandDepth)
                {
                    throw DynamicEntityQueryException.BadRequest(
                        "EXPAND_DEPTH_EXCEEDED",
                        $"Expand no puede superar {_options.MaximumExpandDepth} niveles.",
                        "expand");
                }

                AddWildcardExpands(root, depth, new HashSet<Type> { _contractType });
                continue;
            }

            var path = _paths.ResolveNavigation(expand, "expand");
            var navigationDepth = path.Segments.Count(segment => segment.Navigation is not null);
            if (navigationDepth > _options.MaximumExpandDepth)
            {
                throw DynamicEntityQueryException.BadRequest(
                    "EXPAND_DEPTH_EXCEEDED",
                    $"La expansión '{expand}' supera {_options.MaximumExpandDepth} niveles.",
                    "expand");
            }
            AddLoadPath(root, path);
        }

        var seenExclusions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var exclusion in exclusions.Where(seenExclusions.Add))
        {
            AddField(root, exclusion, isExclusion: true);
        }

        var counts = new List<CountSelection>();
        CollectCounts(root, string.Empty, counts);
        var includePaths = new List<string>();
        CollectIncludePaths(
            root,
            string.Empty,
            includePaths,
            new HashSet<INavigationBase>());
        includePaths = includePaths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (CountExplicitExpands(root) > _options.MaximumExplicitExpands)
        {
            throw DynamicEntityQueryException.BadRequest(
                "EXPAND_DEPTH_EXCEEDED",
                $"La expansión resuelta supera el máximo de {_options.MaximumExplicitExpands} rutas.",
                "expand");
        }

        return new SelectionPlan(root, includePaths, counts);
    }

    private static int CountExplicitExpands(
        SelectionNode node
    )
    {
        return node.Navigations.Values.Sum(selected =>
            (selected.ExplicitlyExpanded ? 1 : 0) + CountExplicitExpands(selected.Child));
    }

    private void AddField(
        SelectionNode root,
        string rawPath,
        bool isExclusion
    )
    {
        if (rawPath == "*")
        {
            if (isExclusion)
            {
                throw DynamicEntityQueryException.BadRequest("FIELD_NOT_FOUND", "No se admite la exclusión global -*.", "fields");
            }
            EnsureWildcard(root);
            return;
        }

        if (rawPath.EndsWith(".*", StringComparison.Ordinal))
        {
            if (isExclusion)
            {
                throw DynamicEntityQueryException.BadRequest("FIELD_NOT_FOUND", "No se admite excluir un wildcard anidado completo.", "fields");
            }
            var navigationPath = _paths.ResolveNavigation(rawPath[..^2], "fields");
            AddNavigationPath(root, navigationPath, isWildcardTerminal: true);
            return;
        }

        if (rawPath.EndsWith(".Count", StringComparison.OrdinalIgnoreCase))
        {
            var navigationRawPath = rawPath[..^".Count".Length];
            var path = _paths.Resolve(navigationRawPath, "FIELD_NOT_FOUND", "fields");
            if (path.FinalNavigation is not { IsCollection: true })
            {
                throw DynamicEntityQueryException.BadRequest(
                    "FIELD_NOT_FOUND",
                    $"La ruta '{rawPath}' no representa el conteo de una colección.",
                    "fields");
            }
            if (path.Segments.Take(path.Segments.Count - 1).Any(segment => segment.IsCollection))
            {
                throw DynamicEntityQueryException.BadRequest(
                    "FIELD_NOT_FOUND",
                    "Collection.Count no admite otra colección intermedia en esta versión.",
                    "fields");
            }

            AddCountPath(root, path, isExclusion);
            return;
        }

        var resolved = _paths.Resolve(rawPath, "FIELD_NOT_FOUND", "fields");
        if (resolved.FinalProperty is not null)
        {
            AddScalarPath(root, resolved, isExclusion);
            return;
        }

        AddNavigationPath(root, resolved, isWildcardTerminal: !isExclusion, isExclusion: isExclusion);
    }

    private void AddScalarPath(
        SelectionNode root,
        DynamicResolvedPath path,
        bool isExclusion
    )
    {
        var node = root;
        foreach (var segment in path.Segments)
        {
            if (segment.Navigation is not null)
            {
                var targetContractType = ContractNavigationTarget(segment.ContractProperty!);
                var selectedNavigation = node.GetOrAddNavigation(segment.Navigation, targetContractType);
                if (!isExclusion)
                {
                    selectedNavigation.IncludeElements = true;
                }
                node = selectedNavigation.Child;
                continue;
            }

            if (isExclusion)
            {
                node.ExcludedScalars.Add(segment.CanonicalName);
            }
            else
            {
                node.Scalars[segment.CanonicalName] = new SelectedScalar(
                    segment.ContractProperty!,
                    segment.EntitySegments);
                AddScalarLoadPaths(node, segment.EntitySegments);
            }
        }
    }

    private void AddNavigationPath(
        SelectionNode root,
        DynamicResolvedPath path,
        bool isWildcardTerminal,
        bool isExclusion = false
    )
    {
        var node = root;
        for (var index = 0; index < path.Segments.Count; index++)
        {
            var navigation = path.Segments[index].Navigation;
            if (navigation is null)
            {
                throw DynamicEntityQueryException.BadRequest("FIELD_NOT_FOUND", "La ruta debe contener sólo navegaciones.", "fields");
            }

            var targetContractType = ContractNavigationTarget(path.Segments[index].ContractProperty!);
            var selected = node.GetOrAddNavigation(navigation, targetContractType);
            var isLast = index == path.Segments.Count - 1;
            if (isLast && isExclusion)
            {
                node.ExcludedNavigations.Add(path.Segments[index].CanonicalName);
                selected.IncludeElements = false;
                return;
            }

            selected.IncludeElements = true;
            node = selected.Child;
            if (isLast && isWildcardTerminal)
            {
                EnsureWildcard(node);
            }
        }
    }

    private void AddLoadPath(
        SelectionNode root,
        DynamicResolvedPath path
    )
    {
        var node = root;
        foreach (var segment in path.Segments)
        {
            var navigation = segment.Navigation;
            if (navigation is null)
            {
                throw DynamicEntityQueryException.BadRequest(
                    "EXPAND_PATH_IS_NOT_NAVIGATION",
                    "Expand debe contener únicamente navegaciones.",
                    "expand");
            }

            var targetContractType = ContractNavigationTarget(segment.ContractProperty!);
            var selected = node.GetOrAddNavigation(navigation, targetContractType);
            selected.LoadElements = true;
            selected.ExplicitlyExpanded = true;
            if (node.Wildcard)
            {
                selected.IncludeElements = true;
                EnsureWildcard(selected.Child);
            }
            node = selected.Child;
        }
    }

    private void AddCountPath(
        SelectionNode root,
        DynamicResolvedPath path,
        bool isExclusion
    )
    {
        var node = root;
        for (var index = 0; index < path.Segments.Count - 1; index++)
        {
            var navigation = path.Segments[index].Navigation!;
            var selected = node.GetOrAddNavigation(
                navigation,
                ContractNavigationTarget(path.Segments[index].ContractProperty!));
            if (!isExclusion)
            {
                selected.IncludeElements = true;
            }
            node = selected.Child;
        }

        var countNavigation = path.FinalNavigation!;
        if (isExclusion)
        {
            node.ExcludedCounts.Add(path.Segments[^1].CanonicalName);
        }
        else
            node.Counts[path.Segments[^1].CanonicalName] = new SelectedCount(
                path.Segments[^1].ContractProperty!,
                countNavigation);
    }

    private void AddWildcardExpands(
        SelectionNode node,
        int remainingDepth,
        HashSet<Type> pathTypes
    )
    {
        if (remainingDepth <= 0)
        {
            return;
        }

        var resolver = new DynamicPropertyPathResolver(
            node.EntityType,
            node.ContractType,
            _options.MaximumPropertyPathDepth);
        foreach (var path in resolver.PublicNavigationPaths())
        {
            var segment = path.Segments[0];
            var navigation = segment.Navigation!;
            var targetContractType = ContractNavigationTarget(segment.ContractProperty!);
            var selected = node.GetOrAddNavigation(navigation, targetContractType);
            selected.LoadElements = true;
            selected.ExplicitlyExpanded = true;
            if (node.Wildcard)
            {
                selected.IncludeElements = true;
                EnsureWildcard(selected.Child);
            }

            var targetType = targetContractType;
            if (remainingDepth > 1 && pathTypes.Add(targetType))
            {
                AddWildcardExpands(selected.Child, remainingDepth - 1, pathTypes);
                pathTypes.Remove(targetType);
            }
        }
    }

    private void EnsureWildcard(
        SelectionNode node
    )
    {
        node.Wildcard = true;
        var resolver = new DynamicPropertyPathResolver(
            node.EntityType,
            node.ContractType,
            _options.MaximumPropertyPathDepth);
        foreach (var path in resolver.PublicScalarPaths())
        {
            AddScalarPath(node, path, isExclusion: false);
        }
    }

    private static Type ContractNavigationTarget(
        PropertyInfo property
    )
    {
        return DynamicPropertyPathResolver.TryGetNavigationContractType(property, out var targetType, out _)
            ? targetType
            : throw new InvalidOperationException($"La propiedad DTO {property.Name} no es una navegación.");
    }

    private static void AddScalarLoadPaths(
        SelectionNode node,
        IReadOnlyList<DynamicEntityPathSegment> accessSegments
    )
    {
        var current = node;
        foreach (var accessSegment in accessSegments)
        {
            if (accessSegment.Navigation is not { } navigation)
            {
                continue;
            }

            var contractProperty = current.ContractType
                .GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(property =>
                    string.Equals(property.Name, navigation.Name, StringComparison.OrdinalIgnoreCase));
            var targetContractType = contractProperty is not null
                                     && DynamicPropertyPathResolver.TryGetNavigationContractType(
                                         contractProperty,
                                         out var resolvedTarget,
                                         out _)
                ? resolvedTarget
                : typeof(object);
            var selected = current.GetOrAddNavigation(navigation, targetContractType);
            selected.LoadElements = true;
            current = selected.Child;
        }
    }

    private static void CollectIncludePaths(
        SelectionNode node,
        string prefix,
        ICollection<string> destination,
        HashSet<INavigationBase> pathNavigations
    )
    {
        foreach (var selected in node.Navigations.Values)
        {
            if (!selected.IncludeElements && !selected.LoadElements)
            {
                continue;
            }

            if (selected.Navigation.Inverse is { } inverse
                && pathNavigations.Contains(inverse))
            {
                continue;
            }

            var path = string.IsNullOrEmpty(prefix)
                ? selected.Navigation.Name
                : $"{prefix}.{selected.Navigation.Name}";
            destination.Add(path);
            pathNavigations.Add(selected.Navigation);
            CollectIncludePaths(selected.Child, path, destination, pathNavigations);
            pathNavigations.Remove(selected.Navigation);
        }
    }

    private static void CollectCounts(
        SelectionNode node,
        string prefix,
        ICollection<CountSelection> destination
    )
    {
        foreach (var count in node.Counts.Values)
        {
            if (node.ExcludedCounts.Contains(count.ContractProperty.Name))
            {
                continue;
            }

            var path = string.IsNullOrEmpty(prefix)
                ? $"{count.Navigation.Name}.Count"
                : $"{prefix}.{count.Navigation.Name}.Count";
            destination.Add(new CountSelection(path, count.Navigation));
        }

        foreach (var selected in node.Navigations.Values)
        {
            if (!selected.IncludeElements || node.ExcludedNavigations.Contains(selected.Navigation.Name))
            {
                continue;
            }
            var path = string.IsNullOrEmpty(prefix)
                ? selected.Navigation.Name
                : $"{prefix}.{selected.Navigation.Name}";
            CollectCounts(selected.Child, path, destination);
        }
    }

    private IQueryable<TEntity> CreateRootQuery(
        bool includeDeleted,
        bool includeDeletedReferencedEntities
    )
    {
        IQueryable<TEntity> query = _db.Set<TEntity>().AsNoTracking();
        var softDeleteProperty = _entityType.FindProperty(nameof(BaseEntity.IsDeleted));
        // La captura conserva su contexto aunque su ejecución esté dada de
        // baja. Los filtros de la raíz y de referencias públicas siguen aplicándose abajo.
        if (includeDeleted || includeDeletedReferencedEntities
            || typeof(TEntity) == typeof(ConnectorRawSnapshot) || typeof(TEntity) == typeof(DetectedAccount))
        {
            query = query.IgnoreQueryFilters();
        }

        if (!includeDeleted && softDeleteProperty is not null)
        {
            query = query.Where(BuildNotDeletedLambda(softDeleteProperty));
        }

        if (!includeDeleted && includeDeletedReferencedEntities && softDeleteProperty is null)
        {
            throw DynamicEntityQueryException.BadRequest(
                "SOFT_DELETE_NOT_SUPPORTED",
                $"La entidad {typeof(TEntity).Name} no soporta borrado lógico.",
                "includeDeletedReferencedEntities");
        }

        if (typeof(TEntity) == typeof(Company) || typeof(TEntity) == typeof(Connector) || typeof(TEntity) == typeof(TechnicalConnection)
            || typeof(TEntity) == typeof(SysGroup) || typeof(TEntity) == typeof(SysRole)
            || typeof(TEntity) == typeof(SysUser) || typeof(TEntity) == typeof(MatrixGroup)
            || typeof(TEntity) == typeof(MatrixTemplate) || typeof(TEntity) == typeof(SoDRule))
            query = query.Where(entity => !EF.Property<bool>(entity, nameof(Company.CreationPending)));
        return _rootScope is null ? query : _rootScope(query);
    }

    private static Expression<Func<TEntity, bool>> BuildNotDeletedLambda(
        IProperty property
    )
    {
        var parameter = Expression.Parameter(typeof(TEntity), "entity");
        return Expression.Lambda<Func<TEntity, bool>>(
            Expression.Not(PropertyAccess(parameter, property)),
            parameter);
    }

    private Expression BuildFilterGroupExpression(
        Expression root,
        NormalizedFilterGroup group,
        bool includeDeletedReferencedEntities
    )
    {
        var expressions = new List<Expression>(group.Filters.Count + group.Groups.Count);
        expressions.AddRange(group.Filters.Select(filter =>
            BuildFilterPathExpression(root, filter.Path.EntitySegments, 0, filter, includeDeletedReferencedEntities)));
        expressions.AddRange(group.Groups.Select(child =>
            BuildFilterGroupExpression(root, child, includeDeletedReferencedEntities)));

        return expressions.Skip(1).Aggregate(
            expressions[0],
            (current, next) => group.Operator == QueryLogicalOperator.AND
                ? Expression.AndAlso(current, next)
                : Expression.OrElse(current, next));
    }

    private Expression BuildFilterPathExpression(
        Expression current,
        IReadOnlyList<DynamicEntityPathSegment> segments,
        int index,
        NormalizedFilter filter,
        bool includeDeletedReferencedEntities
    )
    {
        var segment = segments[index];
        if (segment.Property is not null)
        {
            return BuildLeafExpression(PropertyAccess(current, segment.Property), filter);
        }

        var navigation = segment.Navigation!;
        var navigationAccess = NavigationAccess(current, navigation);
        if (navigation.IsCollection)
        {
            var element = Expression.Parameter(navigation.TargetEntityType.ClrType, $"item{index}");
            var inner = BuildFilterPathExpression(element, segments, index + 1, filter, includeDeletedReferencedEntities);
            if (!includeDeletedReferencedEntities)
            {
                inner = AddReferencedNotDeleted(inner, element, navigation.TargetEntityType);
            }

            var lambda = Expression.Lambda(inner, element);
            var any = EnumerableAnyMethod.MakeGenericMethod(navigation.TargetEntityType.ClrType);
            return Expression.Call(any, navigationAccess, lambda);
        }

        Expression unavailable = Expression.Equal(
            navigationAccess,
            Expression.Constant(null, navigationAccess.Type));
        if (!includeDeletedReferencedEntities && !segment.PreserveDeletedContext
            && navigation.TargetEntityType.FindProperty(nameof(BaseEntity.IsDeleted)) is { } referencedSoftDelete)
        {
            unavailable = Expression.OrElse(
                unavailable,
                PropertyAccess(navigationAccess, referencedSoftDelete));
        }

        var isNullComparison = filter.ScalarValue is null
                               && filter.Values is null
                               && filter.Lower is null
                               && filter.Upper is null;
        if (isNullComparison
            && index + 1 == segments.Count - 1
            && segments[index + 1].Property is { IsNullable: false })
        {
            return filter.Operator == QueryFilterOperator.EQUAL
                ? unavailable
                : Expression.Not(unavailable);
        }

        var referenceInner = BuildFilterPathExpression(
            navigationAccess,
            segments,
            index + 1,
            filter,
            includeDeletedReferencedEntities);
        if (isNullComparison && filter.Operator == QueryFilterOperator.EQUAL)
        {
            return Expression.OrElse(unavailable, referenceInner);
        }

        return Expression.AndAlso(Expression.Not(unavailable), referenceInner);
    }

    private static Expression AddReferencedNotDeleted(
        Expression expression,
        Expression entity,
        IEntityType entityType
    )
    {
        var softDeleteProperty = entityType.FindProperty(nameof(BaseEntity.IsDeleted));
        return softDeleteProperty is null
            ? expression
            : Expression.AndAlso(Expression.Not(PropertyAccess(entity, softDeleteProperty)), expression);
    }

    private Expression BuildLeafExpression(
        Expression propertyAccess,
        NormalizedFilter filter
    )
    {
        var nullableType = Nullable.GetUnderlyingType(propertyAccess.Type);
        var targetType = nullableType ?? propertyAccess.Type;

        if (filter.ScalarValue is null
            && filter.Values is null
            && filter.Lower is null
            && filter.Upper is null)
        {
            var nullValue = Expression.Constant(null, propertyAccess.Type);
            return filter.Operator == QueryFilterOperator.EQUAL
                ? Expression.Equal(propertyAccess, nullValue)
                : Expression.NotEqual(propertyAccess, nullValue);
        }

        Expression valueAccess = propertyAccess;
        Expression? hasValue = null;
        if (nullableType is not null)
        {
            hasValue = Expression.Property(propertyAccess, nameof(Nullable<int>.HasValue));
            valueAccess = Expression.Property(propertyAccess, nameof(Nullable<int>.Value));
        }

        var stringSearch = targetType == typeof(string)
                           && filter.Operator is QueryFilterOperator.CONTAINS
                               or QueryFilterOperator.NOTCONTAINS
                               or QueryFilterOperator.STARTSWITH
                               or QueryFilterOperator.ENDSWITH
                               or QueryFilterOperator.LIKE
                               or QueryFilterOperator.NOTLIKE;
        var searchableValue = stringSearch && _db.Database.IsSqlServer()
            ? SqlServerTextSearch.AccentInsensitive(valueAccess)
            : valueAccess;

        var expression = filter.Operator switch
        {
            QueryFilterOperator.EQUAL => Expression.Equal(valueAccess, TypedConstant(filter.ScalarValue, targetType)),
            QueryFilterOperator.NOTEQUAL => Expression.NotEqual(valueAccess, TypedConstant(filter.ScalarValue, targetType)),
            QueryFilterOperator.GREATER => Expression.GreaterThan(valueAccess, TypedConstant(filter.ScalarValue, targetType)),
            QueryFilterOperator.GREATEREQ => Expression.GreaterThanOrEqual(valueAccess, TypedConstant(filter.ScalarValue, targetType)),
            QueryFilterOperator.LESS => Expression.LessThan(valueAccess, TypedConstant(filter.ScalarValue, targetType)),
            QueryFilterOperator.LESSEQ => Expression.LessThanOrEqual(valueAccess, TypedConstant(filter.ScalarValue, targetType)),
            QueryFilterOperator.IN => BuildContains(valueAccess, targetType, filter.Values!, shouldNegate: false),
            QueryFilterOperator.NOTIN => BuildContains(valueAccess, targetType, filter.Values!, shouldNegate: true),
            QueryFilterOperator.BETWEEN => BuildBetween(valueAccess, targetType, filter.Lower, filter.Upper, shouldNegate: false),
            QueryFilterOperator.NOTBETWEEN => BuildBetween(valueAccess, targetType, filter.Lower, filter.Upper, shouldNegate: true),
            QueryFilterOperator.CONTAINS => BuildStringOperation(searchableValue, nameof(string.Contains), filter.ScalarValue!, shouldNegate: false),
            QueryFilterOperator.NOTCONTAINS => BuildStringOperation(searchableValue, nameof(string.Contains), filter.ScalarValue!, shouldNegate: true),
            QueryFilterOperator.STARTSWITH => BuildStringOperation(searchableValue, nameof(string.StartsWith), filter.ScalarValue!, shouldNegate: false),
            QueryFilterOperator.ENDSWITH => BuildStringOperation(searchableValue, nameof(string.EndsWith), filter.ScalarValue!, shouldNegate: false),
            QueryFilterOperator.LIKE => BuildLike(searchableValue, filter.ScalarValue!, shouldNegate: false),
            QueryFilterOperator.NOTLIKE => BuildLike(searchableValue, filter.ScalarValue!, shouldNegate: true),
            _ => throw new InvalidOperationException($"Operador no implementado: {filter.Operator}.")
        };

        if (targetType == typeof(string)
            && filter.Operator is QueryFilterOperator.CONTAINS
                or QueryFilterOperator.NOTCONTAINS
                or QueryFilterOperator.STARTSWITH
                or QueryFilterOperator.ENDSWITH
                or QueryFilterOperator.LIKE
                or QueryFilterOperator.NOTLIKE)
        {
            expression = Expression.AndAlso(
                Expression.NotEqual(valueAccess, Expression.Constant(null, typeof(string))),
                expression);
        }

        return hasValue is null ? expression : Expression.AndAlso(hasValue, expression);
    }

    private static Expression BuildContains(
        Expression valueAccess,
        Type targetType,
        IReadOnlyList<object?> values,
        bool shouldNegate
    )
    {
        var array = Array.CreateInstance(targetType, values.Count);
        for (var index = 0; index < values.Count; index++)
        {
            array.SetValue(values[index], index);
        }
        var contains = Expression.Call(
            EnumerableContainsMethod.MakeGenericMethod(targetType),
            Expression.Constant(array, targetType.MakeArrayType()),
            valueAccess);
        return shouldNegate ? Expression.Not(contains) : contains;
    }

    private static Expression BuildBetween(
        Expression valueAccess,
        Type targetType,
        object? lower,
        object? upper,
        bool shouldNegate
    )
    {
        Expression? range = null;
        if (lower is not null)
        {
            range = Expression.GreaterThanOrEqual(valueAccess, TypedConstant(lower, targetType));
        }
        if (upper is not null)
        {
            var upperExpression = Expression.LessThanOrEqual(valueAccess, TypedConstant(upper, targetType));
            range = range is null ? upperExpression : Expression.AndAlso(range, upperExpression);
        }

        return shouldNegate ? Expression.Not(range!) : range!;
    }

    private static Expression BuildStringOperation(
        Expression valueAccess,
        string method,
        object value,
        bool shouldNegate
    )
    {
        var call = Expression.Call(valueAccess, method, Type.EmptyTypes, Expression.Constant((string)value));
        return shouldNegate ? Expression.Not(call) : call;
    }

    private static Expression BuildLike(
        Expression valueAccess,
        object value,
        bool shouldNegate
    )
    {
        var call = Expression.Call(
            LikeMethod,
            Expression.Property(null, typeof(EF), nameof(EF.Functions)),
            valueAccess,
            Expression.Constant((string)value));
        return shouldNegate ? Expression.Not(call) : call;
    }

    private static Expression TypedConstant(
        object? value,
        Type type
    )
    {
        return Expression.Constant(value, type);
    }

    private static IQueryable<TEntity> ApplyOrdering(
        IQueryable<TEntity> query,
        IReadOnlyList<NormalizedOrder> orders,
        bool includeDeletedReferencedEntities
    )
    {
        var first = true;
        foreach (var order in orders)
        {
            var parameter = Expression.Parameter(typeof(TEntity), "entity");
            var keyType = order.Path.FinalClrType;
            var keyBody = BuildOrderAccess(
                parameter,
                order.Path.EntitySegments,
                0,
                keyType,
                includeDeletedReferencedEntities);
            var selector = Expression.Lambda(keyBody, parameter);
            var methodName = first
                ? order.Direction == QueryOrderDirection.DESC ? nameof(Queryable.OrderByDescending) : nameof(Queryable.OrderBy)
                : order.Direction == QueryOrderDirection.DESC ? nameof(Queryable.ThenByDescending) : nameof(Queryable.ThenBy);
            var method = typeof(Queryable).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Single(candidate => candidate.Name == methodName && candidate.GetParameters().Length == 2)
                .MakeGenericMethod(typeof(TEntity), keyType);
            query = (IQueryable<TEntity>)method.Invoke(null, new object[] { query, selector })!;
            first = false;
        }

        return query;
    }

    private static Expression BuildOrderAccess(
        Expression current,
        IReadOnlyList<DynamicEntityPathSegment> segments,
        int index,
        Type finalType,
        bool includeDeletedReferencedEntities
    )
    {
        var segment = segments[index];
        if (segment.Property is not null)
        {
            var property = PropertyAccess(current, segment.Property);
            return property.Type == finalType ? property : Expression.Convert(property, finalType);
        }

        var navigation = segment.Navigation!;
        var access = NavigationAccess(current, navigation);
        var inner = BuildOrderAccess(access, segments, index + 1, finalType, includeDeletedReferencedEntities);
        Expression unavailable = Expression.Equal(access, Expression.Constant(null, access.Type));
        if (!includeDeletedReferencedEntities && !segment.PreserveDeletedContext
            && navigation.TargetEntityType.FindProperty(nameof(BaseEntity.IsDeleted)) is { } softDelete)
        {
            unavailable = Expression.OrElse(unavailable, PropertyAccess(access, softDelete));
        }
        return Expression.Condition(unavailable, Expression.Default(finalType), inner);
    }

    private async Task<IReadOnlyList<object[]>> ProjectCountsAsync(
        IQueryable<TEntity> query,
        IReadOnlyList<CountSelection> counts,
        bool includeDeletedReferencedEntities,
        CancellationToken cancellationToken
    )
    {
        if (counts.Count == 0)
        {
            return Array.Empty<object[]>();
        }

        var parameter = Expression.Parameter(typeof(TEntity), "entity");
        var values = counts.Select(count =>
            Expression.Convert(
                BuildCountExpression(parameter, count.Path.Split('.'), 0, _entityType, includeDeletedReferencedEntities),
                typeof(object)));
        var selector = Expression.Lambda<Func<TEntity, object[]>>(
            Expression.NewArrayInit(typeof(object), values),
            parameter);
        return await query.Select(selector).ToListAsync(cancellationToken);
    }

    private Expression BuildCountExpression(
        Expression current,
        IReadOnlyList<string> segments,
        int index,
        IEntityType currentEntityType,
        bool includeDeletedReferencedEntities
    )
    {
        var requested = segments[index];
        var navigation = currentEntityType.GetNavigations()
            .Cast<INavigationBase>()
            .Concat(currentEntityType.GetSkipNavigations())
            .Single(candidate => string.Equals(candidate.Name, requested, StringComparison.OrdinalIgnoreCase));
        var access = NavigationAccess(current, navigation);
        var isFinalCollection = index == segments.Count - 2;
        if (isFinalCollection)
        {
            if (includeDeletedReferencedEntities
                || navigation.TargetEntityType.FindProperty(nameof(BaseEntity.IsDeleted)) is not { } softDelete)
            {
                return Expression.Call(
                    EnumerableCountMethod.MakeGenericMethod(navigation.TargetEntityType.ClrType),
                    access);
            }

            var element = Expression.Parameter(navigation.TargetEntityType.ClrType, "countItem");
            var predicate = Expression.Lambda(
                Expression.Not(PropertyAccess(element, softDelete)),
                element);
            return Expression.Call(
                EnumerableCountPredicateMethod.MakeGenericMethod(navigation.TargetEntityType.ClrType),
                access,
                predicate);
        }

        var inner = BuildCountExpression(
            access,
            segments,
            index + 1,
            navigation.TargetEntityType,
            includeDeletedReferencedEntities);
        Expression unavailable = Expression.Equal(access, Expression.Constant(null, access.Type));
        if (!includeDeletedReferencedEntities
            && navigation.TargetEntityType.FindProperty(nameof(BaseEntity.IsDeleted)) is { } referencedSoftDelete)
        {
            unavailable = Expression.OrElse(unavailable, PropertyAccess(access, referencedSoftDelete));
        }
        return Expression.Condition(unavailable, Expression.Constant(0), inner);
    }

    private async Task<List<TEntity>> MaterializeAsync(
        IQueryable<TEntity> query,
        IReadOnlyList<string> includePaths,
        CancellationToken cancellationToken
    )
    {
        using var readBudget = ReportReadBudget.Current is null ? ReportReadBudget.Begin() : null;
        foreach (var includePath in includePaths)
        {
            query = query.Include(includePath);
        }
        if (includePaths.Count > 0)
        {
            query = query.AsSplitQuery();
        }
        return await query.ToListAsync(cancellationToken);
    }

    private async Task<TEntity?> MaterializeSingleAsync(
        IQueryable<TEntity> query,
        IReadOnlyList<string> includePaths,
        CancellationToken cancellationToken
    )
    {
        foreach (var includePath in includePaths)
        {
            query = query.Include(includePath);
        }
        if (includePaths.Count > 0)
        {
            query = query.AsSplitQuery();
        }
        return await query.SingleOrDefaultAsync(cancellationToken);
    }

    private static IReadOnlyDictionary<string, int> BuildCountLookup(
        IReadOnlyList<CountSelection> counts,
        IReadOnlyList<object[]> rows,
        int rowIndex
    )
    {
        if (counts.Count == 0 || rowIndex >= rows.Count)
        {
            return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }

        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < counts.Count; index++)
        {
            result[counts[index].Path] = Convert.ToInt32(rows[rowIndex][index], CultureInfo.InvariantCulture);
        }
        return result;
    }

    private static IReadOnlyDictionary<string, object?> ShapeEntity(
        object entity,
        SelectionNode selection,
        bool includeDeletedReferencedEntities,
        IReadOnlyDictionary<string, int> countValues,
        string prefix,
        IReadOnlyList<object> ancestors
    )
    {
        var childAncestors = ancestors.Concat(new[] { entity }).ToArray();
        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in selection.Scalars)
        {
            if (selection.ExcludedScalars.Contains(pair.Key))
            {
                continue;
            }

            var selected = pair.Value;
            var value = ReadScalarValue(
                entity,
                selected.EntitySegments,
                includeDeletedReferencedEntities,
                ancestors);
            var finalProperty = selected.EntitySegments.LastOrDefault()?.Property;
            if (entity is SATAxis.Domain.Entities.SystemParameter parameter
                && parameter.IsSensitive
                && string.Equals(finalProperty?.Name, nameof(SATAxis.Domain.Entities.SystemParameter.Value), StringComparison.Ordinal))
            {
                value = string.Empty;
            }
            result[JsonName(selected.ContractProperty, selected.ContractProperty.Name)] = value;
        }

        foreach (var count in selection.Counts.Values)
        {
            if (selection.ExcludedCounts.Contains(count.ContractProperty.Name))
            {
                continue;
            }
            var countPath = string.IsNullOrEmpty(prefix)
                ? $"{count.Navigation.Name}.Count"
                : $"{prefix}.{count.Navigation.Name}.Count";
            result[$"{JsonName(count.ContractProperty, count.ContractProperty.Name)}@count"] =
                countValues.TryGetValue(countPath, out var value) ? value : 0;
        }

        foreach (var selected in selection.Navigations.Values)
        {
            var contractName = selected.ContractProperty?.Name ?? selected.Navigation.Name;
            if (!selected.IncludeElements || selection.ExcludedNavigations.Contains(contractName))
            {
                continue;
            }

            var navigation = selected.Navigation;
            var jsonName = selected.ContractProperty is null
                ? JsonNamingPolicy.CamelCase.ConvertName(navigation.Name)
                : JsonName(selected.ContractProperty, contractName);
            var navigationValue = ReadNavigationValue(entity, navigation, ancestors);
            var navigationPrefix = string.IsNullOrEmpty(prefix)
                ? navigation.Name
                : $"{prefix}.{navigation.Name}";
            if (navigation.IsCollection)
            {
                var items = new List<IReadOnlyDictionary<string, object?>>();
                if (navigationValue is IEnumerable enumerable)
                {
                    foreach (var item in enumerable)
                    {
                        if (item is null || (!includeDeletedReferencedEntities && IsDeleted(item)))
                        {
                            continue;
                        }
                        items.Add(ShapeEntity(
                            item,
                            selected.Child,
                            includeDeletedReferencedEntities,
                            countValues,
                            navigationPrefix,
                            childAncestors));
                    }
                }
                result[jsonName] = items;
            }
            else if (navigationValue is null || (!includeDeletedReferencedEntities && IsDeleted(navigationValue)))
            {
                result[jsonName] = null;
            }
            else
            {
                result[jsonName] = ShapeEntity(
                    navigationValue,
                    selected.Child,
                    includeDeletedReferencedEntities,
                    countValues,
                    navigationPrefix,
                    childAncestors);
            }
        }

        return result;
    }

    private static object? ReadScalarValue(
        object entity,
        IReadOnlyList<DynamicEntityPathSegment> segments,
        bool includeDeletedReferencedEntities,
        IReadOnlyList<object> ancestors
    )
    {
        object? current = entity;
        foreach (var segment in segments)
        {
            if (current is null)
            {
                return null;
            }

            if (segment.Navigation is { } navigation)
            {
                current = ReadNavigationValue(current, navigation, ancestors);
                if (current is null
                    || (!includeDeletedReferencedEntities && !segment.PreserveDeletedContext && IsDeleted(current)))
                {
                    return null;
                }
                continue;
            }

            current = segment.Property?.PropertyInfo?.GetValue(current);
        }

        return current;
    }

    private static object? ReadNavigationValue(
        object entity,
        INavigationBase navigation,
        IReadOnlyList<object> ancestors
    )
    {
        var value = navigation.PropertyInfo?.GetValue(entity);
        if (value is not null || navigation.IsCollection || navigation is not INavigation relationshipNavigation)
        {
            return value;
        }

        for (var index = ancestors.Count - 1; index >= 0; index--)
        {
            var candidate = ancestors[index];
            if (!navigation.TargetEntityType.ClrType.IsInstanceOfType(candidate))
            {
                continue;
            }
            if (NavigationTargetsAncestor(entity, candidate, relationshipNavigation))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool NavigationTargetsAncestor(
        object entity,
        object candidate,
        INavigation navigation
    )
    {
        var foreignKey = navigation.ForeignKey;
        return navigation.IsOnDependent
            ? PropertyValuesMatch(entity, foreignKey.Properties, candidate, foreignKey.PrincipalKey.Properties)
            : PropertyValuesMatch(candidate, foreignKey.Properties, entity, foreignKey.PrincipalKey.Properties);
    }

    private static bool PropertyValuesMatch(
        object dependent,
        IReadOnlyList<IProperty> foreignKeyProperties,
        object principal,
        IReadOnlyList<IProperty> principalKeyProperties
    )
    {
        for (var index = 0; index < foreignKeyProperties.Count; index++)
        {
            var foreignKeyValue = foreignKeyProperties[index].PropertyInfo?.GetValue(dependent);
            var principalKeyValue = principalKeyProperties[index].PropertyInfo?.GetValue(principal);
            if (foreignKeyValue is null || !Equals(foreignKeyValue, principalKeyValue))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDeleted(
        object entity
    )
    {
        return entity is BaseEntity baseEntity && baseEntity.IsDeleted;
    }

    private static string JsonName(
        PropertyInfo property,
        string fallback
    )
    {
        return property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
           ?? JsonNamingPolicy.CamelCase.ConvertName(fallback);
    }

    private static Expression PropertyAccess(
        Expression entity,
        IProperty property
    )
    {
        return property.PropertyInfo is not null
            ? Expression.Property(entity, property.PropertyInfo)
            : Expression.Call(
                EfPropertyMethod.MakeGenericMethod(property.ClrType),
                entity,
                Expression.Constant(property.Name));
    }

    private static Expression NavigationAccess(
        Expression entity,
        INavigationBase navigation
    )
    {
        return navigation.PropertyInfo is not null
            ? Expression.Property(entity, navigation.PropertyInfo)
            : throw new InvalidOperationException($"La navegación {navigation.Name} no posee una propiedad CLR pública.");
    }

    private static object ConvertRouteId(
        string raw,
        Type type
    )
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            ThrowInvalidId();
        }

        object? value = null;
        var success = false;
        if (type == typeof(long))
        {
            success = long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0;
            value = parsed;
        }
        else if (type == typeof(int))
        {
            success = int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0;
            value = parsed;
        }
        else if (type == typeof(Guid))
        {
            success = Guid.TryParse(raw, out var parsed) && parsed != Guid.Empty;
            value = parsed;
        }
        else if (type == typeof(string))
        {
            success = !string.IsNullOrWhiteSpace(raw);
            value = raw.Trim();
        }

        if (!success || value is null)
        {
            ThrowInvalidId();
        }
        return value!;
    }

    private static void ThrowInvalidId()
    {
        throw DynamicEntityQueryException.BadRequest(
            "ENTITY_ID_INVALID",
            "El identificador de la ruta no posee el formato esperado.",
            "id");
    }

    private static object ConvertJsonValue(
        JsonElement element,
        Type targetType,
        string path
    )
    {
        try
        {
            if (targetType == typeof(string))
            {
                return element.ValueKind == JsonValueKind.String
                    ? element.GetString()!
                    : throw new FormatException();
            }
            if (targetType == typeof(bool))
            {
                if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    return element.GetBoolean();
                }
                return element.ValueKind == JsonValueKind.String && bool.TryParse(element.GetString(), out var boolean)
                    ? boolean
                    : throw new FormatException();
            }
            if (targetType == typeof(Guid))
            {
                return element.ValueKind == JsonValueKind.String && Guid.TryParse(element.GetString(), out var guid)
                    ? guid
                    : throw new FormatException();
            }
            if (targetType == typeof(DateTime))
            {
                return element.ValueKind == JsonValueKind.String
                       && DateTime.TryParse(element.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dateTime)
                    ? dateTime
                    : throw new FormatException();
            }
            if (targetType == typeof(DateTimeOffset))
            {
                return element.ValueKind == JsonValueKind.String
                       && DateTimeOffset.TryParse(element.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dateTimeOffset)
                    ? dateTimeOffset
                    : throw new FormatException();
            }
            if (targetType == typeof(DateOnly))
            {
                return element.ValueKind == JsonValueKind.String
                       && DateOnly.TryParse(element.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateOnly)
                    ? dateOnly
                    : throw new FormatException();
            }
            if (targetType == typeof(TimeOnly))
            {
                return element.ValueKind == JsonValueKind.String
                       && TimeOnly.TryParse(element.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var timeOnly)
                    ? timeOnly
                    : throw new FormatException();
            }
            if (targetType.IsEnum)
            {
                if (element.ValueKind != JsonValueKind.String)
                {
                    throw new FormatException();
                }
                var rawEnum = element.GetString();
                if (string.IsNullOrWhiteSpace(rawEnum)
                    || !Enum.TryParse(targetType, rawEnum, ignoreCase: true, out var enumValue)
                    || !Enum.IsDefined(targetType, enumValue!))
                {
                    throw new FormatException();
                }
                return enumValue!;
            }
            if (IsNumeric(targetType))
            {
                var raw = element.ValueKind == JsonValueKind.Number
                    ? element.GetRawText()
                    : element.ValueKind == JsonValueKind.String
                        ? element.GetString()
                        : null;
                return raw is not null
                    ? Convert.ChangeType(raw, targetType, CultureInfo.InvariantCulture)!
                    : throw new FormatException();
            }
        }
        catch (Exception exception) when (exception is FormatException or OverflowException or InvalidCastException)
        {
            throw DynamicEntityQueryException.BadRequest(
                "FILTER_VALUE_INVALID",
                $"El valor no puede convertirse al tipo de '{path}'.",
                "filter.value");
        }

        throw DynamicEntityQueryException.BadRequest(
            "FILTER_VALUE_INVALID",
            $"El tipo de '{path}' no admite valores de filtro dinámicos.",
            "filter.value");
    }

    private static void ValidateOperator(
        Type type,
        QueryFilterOperator filterOperator,
        string path
    )
    {
        var supported = type == typeof(string)
            ? filterOperator is QueryFilterOperator.EQUAL
                or QueryFilterOperator.NOTEQUAL
                or QueryFilterOperator.CONTAINS
                or QueryFilterOperator.NOTCONTAINS
                or QueryFilterOperator.LIKE
                or QueryFilterOperator.NOTLIKE
                or QueryFilterOperator.STARTSWITH
                or QueryFilterOperator.ENDSWITH
                or QueryFilterOperator.IN
                or QueryFilterOperator.NOTIN
            : IsNumeric(type) || IsDate(type)
                ? filterOperator is QueryFilterOperator.EQUAL
                    or QueryFilterOperator.NOTEQUAL
                    or QueryFilterOperator.GREATER
                    or QueryFilterOperator.GREATEREQ
                    or QueryFilterOperator.LESS
                    or QueryFilterOperator.LESSEQ
                    or QueryFilterOperator.BETWEEN
                    or QueryFilterOperator.NOTBETWEEN
                    or QueryFilterOperator.IN
                    or QueryFilterOperator.NOTIN
                : type == typeof(bool) || type == typeof(Guid) || type.IsEnum
                    ? filterOperator is QueryFilterOperator.EQUAL
                        or QueryFilterOperator.NOTEQUAL
                        or QueryFilterOperator.IN
                        or QueryFilterOperator.NOTIN
                    : false;

        if (!supported)
        {
            throw DynamicEntityQueryException.BadRequest(
                "FILTER_OPERATOR_NOT_SUPPORTED",
                $"El operador {filterOperator} no es compatible con la propiedad '{path}'.",
                "filter.operator");
        }
    }

    private static bool IsOrderable(
        Type type
    )
    {
        var target = Nullable.GetUnderlyingType(type) ?? type;
        return target == typeof(string)
               || target == typeof(bool)
               || target == typeof(Guid)
               || target.IsEnum
               || IsNumeric(target)
               || IsDate(target);
    }

    private static bool IsNumeric(
        Type type
    )
    {
        return type == typeof(byte)
           || type == typeof(sbyte)
           || type == typeof(short)
           || type == typeof(ushort)
           || type == typeof(int)
           || type == typeof(uint)
           || type == typeof(long)
           || type == typeof(ulong)
           || type == typeof(float)
           || type == typeof(double)
           || type == typeof(decimal);
    }

    private static bool IsDate(
        Type type
    )
    {
        return type == typeof(DateTime)
           || type == typeof(DateTimeOffset)
           || type == typeof(DateOnly)
           || type == typeof(TimeOnly);
    }

    private void ValidateSoftDeleteFlags(
        bool includeDeleted
    )
    {
        if (includeDeleted && _entityType.FindProperty(nameof(BaseEntity.IsDeleted)) is null)
        {
            throw DynamicEntityQueryException.BadRequest(
                "SOFT_DELETE_NOT_SUPPORTED",
                $"La entidad {typeof(TEntity).Name} no soporta borrado lógico.",
                "includeDeleted");
        }
    }

    private void ThrowTooManyFilterNodes()
    {
        throw DynamicEntityQueryException.BadRequest(
            "FILTER_TOO_COMPLEX",
            $"El filtro no puede superar {_options.MaximumFilterNodes} nodos.",
            "filter");
    }

    private static DynamicEntityQueryOptions ValidateOptions(
        DynamicEntityQueryOptions options
    )
    {
        if (options.DefaultPageSize <= 0
            || options.MaximumPageSize < options.DefaultPageSize
            || options.MaximumFilterNodes <= 0
            || options.MaximumFilterGroupDepth <= 0
            || options.MaximumPropertyPathDepth <= 0
            || options.MaximumOrderFields <= 0
            || options.MaximumSelectedFields <= 0
            || options.MaximumExplicitExpands <= 0
            || options.MaximumExpandDepth <= 0)
        {
            throw new InvalidOperationException("La configuración SATAxis:DynamicQueries contiene límites inválidos.");
        }
        return options;
    }

    private sealed record NormalizedSearch(
        NormalizedFilterGroup? Filter,
        IReadOnlyList<NormalizedOrder> Orders,
        SelectionPlan Selection,
        int Page,
        int Size,
        bool GetPaginationInfo,
        bool IncludeDeleted,
        bool IncludeDeletedReferencedEntities
    );

    private sealed record NormalizedSingle(
        SelectionPlan Selection,
        bool IncludeDeleted,
        bool IncludeDeletedReferencedEntities
    );

    private sealed record NormalizedOrder(
        DynamicResolvedPath Path,
        QueryOrderDirection Direction
    );

    private sealed record NormalizedFilterGroup(
        QueryLogicalOperator Operator,
        IReadOnlyList<NormalizedFilter> Filters,
        IReadOnlyList<NormalizedFilterGroup> Groups
    );

    private sealed record NormalizedFilter(
        DynamicResolvedPath Path,
        QueryFilterOperator Operator,
        object? ScalarValue,
        IReadOnlyList<object?>? Values,
        object? Lower,
        object? Upper
    );

    private sealed record SelectionPlan(
        SelectionNode Root,
        IReadOnlyList<string> IncludePaths,
        IReadOnlyList<CountSelection> Counts
    );

    private sealed record CountSelection(
        string Path,
        INavigationBase Navigation
    );

    private sealed record SelectedScalar(
        PropertyInfo ContractProperty,
        IReadOnlyList<DynamicEntityPathSegment> EntitySegments
    );

    private sealed record SelectedCount(
        PropertyInfo ContractProperty,
        INavigationBase Navigation
    );

    private sealed class SelectionNode
    {
        public SelectionNode(
            IEntityType entityType,
            Type contractType
        )
        {
            EntityType = entityType;
            ContractType = contractType;
        }

        public IEntityType EntityType { get; }
        public Type ContractType { get; }
        public bool Wildcard { get; set; }
        public Dictionary<string, SelectedScalar> Scalars { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ExcludedScalars { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, SelectedNavigation> Navigations { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ExcludedNavigations { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, SelectedCount> Counts { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ExcludedCounts { get; } = new(StringComparer.OrdinalIgnoreCase);

        public SelectedNavigation GetOrAddNavigation(
            INavigationBase navigation,
            Type targetContractType
        )
        {
            if (!Navigations.TryGetValue(navigation.Name, out var selected))
            {
                var contractProperty = ContractType.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                    .FirstOrDefault(property =>
                        string.Equals(property.Name, navigation.Name, StringComparison.OrdinalIgnoreCase));
                selected = new SelectedNavigation(
                    navigation,
                    contractProperty,
                    new SelectionNode(navigation.TargetEntityType, targetContractType));
                Navigations.Add(navigation.Name, selected);
            }
            return selected;
        }
    }

    private sealed record SelectedNavigation(
        INavigationBase Navigation,
        PropertyInfo? ContractProperty,
        SelectionNode Child
    )
    {
        public bool IncludeElements { get; set; }
        public bool LoadElements { get; set; }
        public bool ExplicitlyExpanded { get; set; }
    }
}
