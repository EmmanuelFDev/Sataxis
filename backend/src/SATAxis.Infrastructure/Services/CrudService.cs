using SATAxis.Infrastructure.Operations;
using System.Globalization;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed class CrudService<TEntity> : ICrudService<TEntity>, IInternalEntityDeletionService<TEntity> where TEntity : BaseEntity
{
    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;

    public CrudService(
        SataxisDbContext db,
        IAuditWriter audit
    )
    {
        _db = db;
        _audit = audit;
    }

    public async Task<PagedResult<TEntity>> ListAsync(
        PagedRequest request,
        CancellationToken cancellationToken = default
    )
    {
        using var readBudget = ReportReadBudget.Current is null ? ReportReadBudget.Begin() : null;
        var page = request.Page <= 0 ? 1 : request.Page;
        var pageSize = request.PageSize is <= 0 or > 1000 ? 50 : request.PageSize;
        var queryInstant = ReportReadScope.EffectiveAt ?? DateTimeOffset.UtcNow;
        var query = await CreateFilteredListQueryAsync(_db, request, queryInstant, cancellationToken);

        if (typeof(TEntity) == typeof(TechnicalPlatform)
            && string.Equals(request.SortBy, "governance", StringComparison.OrdinalIgnoreCase))
        {
            return (PagedResult<TEntity>)(object)await TechnicalPlatformTrackingOrdering.PageAsync(
                (IQueryable<TechnicalPlatform>)(object)query, _db, page, pageSize, request.SortDir, cancellationToken);
        }
        query = ApplyOrdering(query, request.SortBy, request.SortDir, queryInstant);

        var total = await query.CountAsync(cancellationToken);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<TEntity>(items, total, page, pageSize);
    }

    // La proyección de reportes reutiliza filtros y búsqueda del catálogo antes
    // de elegir sus propias columnas, sin materializar DTOs de ficha.
    internal static async Task<IQueryable<TEntity>> CreateFilteredListQueryAsync(
        SataxisDbContext db, PagedRequest request, DateTimeOffset queryInstant, CancellationToken cancellationToken)
    {
        var query = AvailableProductQueries.Apply(db.Set<TEntity>().AsNoTracking());

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim();
            query = query.Where(db.Database.IsSqlServer()
                ? BuildSearchPredicate(search)
                : BuildInMemorySearchPredicate(search));
        }

        var filters = request.Filters;
        if (typeof(TEntity) == typeof(Person) && filters is { Count: > 0 })
        {
            query = (IQueryable<TEntity>)(object)await PersonOrganizationScopeQueries.ApplyAsync(
                (IQueryable<Person>)(object)query, db, filters, queryInstant, cancellationToken);
            var primaryPositionFilter = filters.FirstOrDefault(filter =>
                string.Equals(filter.Key, PersonPrimaryPositionQueries.FilterName, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(primaryPositionFilter.Value))
            {
                query = (IQueryable<TEntity>)(object)PersonPrimaryPositionQueries.FilterByPosition(
                    (IQueryable<Person>)(object)query,
                    db,
                    primaryPositionFilter.Value,
                    queryInstant);
            }
            filters = filters
                .Where(filter => !string.Equals(filter.Key, PersonPrimaryPositionQueries.FilterName, StringComparison.OrdinalIgnoreCase)
                    && !PersonOrganizationScopeQueries.IsScopeFilter(filter.Key))
                .ToDictionary(filter => filter.Key, filter => filter.Value, StringComparer.OrdinalIgnoreCase);
        }

        if (typeof(TEntity) == typeof(Account) && filters is { Count: > 0 })
        {
            query = (IQueryable<TEntity>)(object)await AccountOrganizationScopeQueries.ApplyAsync(
                (IQueryable<Account>)(object)query, db, filters, queryInstant, cancellationToken);
            filters = filters.Where(filter => !AccountOrganizationScopeQueries.IsAccountFilter(filter.Key))
                .ToDictionary(filter => filter.Key, filter => filter.Value, StringComparer.OrdinalIgnoreCase);
        }

        if (typeof(TEntity) == typeof(Position) && filters is { Count: > 0 })
        {
            query = (IQueryable<TEntity>)(object)PositionCatalogQueries.Apply(
                (IQueryable<Position>)(object)query, db, filters);
            filters = filters.Where(filter => !PositionCatalogQueries.IsPositionFilter(filter.Key))
                .ToDictionary(filter => filter.Key, filter => filter.Value, StringComparer.OrdinalIgnoreCase);
        }

        if (filters is { Count: > 0 })
        {
            query = ApplyFilters(query, filters, db.Database.IsSqlServer());
        }

        return query;
    }

    public Task<TEntity?> GetByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default
    )
    {
        return AvailableProductQueries.Apply(_db.Set<TEntity>().AsNoTracking()).FirstOrDefaultAsync(x => x.Id == internalId, cancellationToken);
    }

    public Task<TEntity?> GetByPublicIdAsync(
        Guid publicId,
        CancellationToken cancellationToken = default
    )
    {
        if (!typeof(PublicEntity).IsAssignableFrom(typeof(TEntity)))
        {
            return Task.FromResult<TEntity?>(null);
        }
        return AvailableProductQueries.Apply(_db.Set<TEntity>().AsNoTracking())
            .FirstOrDefaultAsync(x => EF.Property<Guid>(x, nameof(PublicEntity.PublicId)) == publicId, cancellationToken);
    }

    public async Task<TEntity> CreateAsync(
        TEntity entity,
        CancellationToken cancellationToken = default,
        OperationAuditReason? auditReason = null
    )
    {
        // Los campos de identidad, auditoría, concurrencia y borrado lógico nunca
        // son vinculables desde un contrato HTTP. Se regeneran en el servidor.
        PrepareForCreate(entity);
        NormalizeEntity(entity);
        _db.Set<TEntity>().Add(entity);
        await _db.SaveChangesAsync(cancellationToken);
        await WriteAuditAsync("Create", entity, null, Snapshot(entity), null, auditReason, cancellationToken);
        return entity;
    }

    public Task<TEntity?> UpdateByInternalIdAsync(
        long internalId,
        TEntity incoming,
        CancellationToken cancellationToken = default,
        UpdateIntent? updateIntent = null,
        OperationAuditReason? auditReason = null
    )
    {
        return incoming.RowVersion is { Length: > 0 } && _db.Database.IsRelational()
            ? SATAxis.Infrastructure.Persistence.SataxisEfTransaction.ExecuteAsync(
                _db, ct => UpdateCoreAsync(internalId, incoming, ct, updateIntent, auditReason), cancellationToken, retryOperation: false)
            : UpdateCoreAsync(internalId, incoming, cancellationToken, updateIntent, auditReason);
    }

    private async Task<TEntity?> UpdateCoreAsync(long internalId, TEntity incoming, CancellationToken cancellationToken,
        UpdateIntent? updateIntent, OperationAuditReason? auditReason)
    {
        var entity = await _db.Set<TEntity>().FirstOrDefaultAsync(x => x.Id == internalId, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var oldValues = Snapshot(entity);
        NormalizeEntity(incoming);

        // Los contratos de edición versionados conservan la precondición del cliente
        // tanto al leer como en el WHERE de la escritura. No reemplazarla por la actual.
        var versioned = incoming.RowVersion is { Length: > 0 };
        if (versioned)
        {
            if (!entity.RowVersion.SequenceEqual(incoming.RowVersion))
                throw new DbUpdateConcurrencyException("El recurso cambió desde su lectura. Recargue los datos antes de guardar.");
            _db.Entry(entity).Property(x => x.RowVersion).OriginalValue = incoming.RowVersion.ToArray();
        }

        // No usar CurrentValues.SetValues(incoming) sobre entidades recibidas por HTTP.
        // Cuando el JSON no incluye Id, el binder construye incoming.Id = 0 y EF intenta
        // modificar la clave primaria de la entidad rastreada. La restauración posterior
        // llega demasiado tarde porque EF ya marcó la clave como modificada.
        // Copiamos exclusivamente propiedades escalares mapeadas y editables, excluyendo
        // claves, concurrencia, auditoría y borrado lógico.
        ApplyMutableValues(entity, incoming);

        _db.ChangeTracker.DetectChanges();
        if (versioned && !_db.Entry(entity).Properties.Any(property => property.IsModified))
        {
            // Un objeto ya rastreado puede conservar la versión anterior incluso
            // después de otra consulta. El caso sin cambios también valida la base real.
            var storedVersion = await _db.Set<TEntity>().AsNoTracking()
                .Where(candidate => candidate.Id == internalId).Select(candidate => candidate.RowVersion)
                .SingleOrDefaultAsync(cancellationToken);
            if (storedVersion is null || !storedVersion.SequenceEqual(incoming.RowVersion))
                throw new DbUpdateConcurrencyException("El recurso cambió desde su lectura. Recargue los datos antes de guardar.");
            return entity;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await WriteAuditAsync("Update", entity, oldValues, Snapshot(entity), updateIntent, auditReason, cancellationToken);
        return entity;
    }

    private Task WriteAuditAsync(string action, TEntity entity,
        Dictionary<string, object?>? before, Dictionary<string, object?>? after,
        UpdateIntent? updateIntent, OperationAuditReason? reason, CancellationToken ct)
    {
        var entityType = typeof(TEntity).Name;
        var publicId = PublicIdOf(entity);
        var context = new CrudAuditContext(updateIntent);
        return reason switch
        {
            { Context: { } reasonContext } => _audit.WriteOperationChangeAsync(action, entityType, publicId,
                before, after, context, reason.Reason, reasonContext, ct),
            not null => _audit.WriteCapturedChangeAsync(action, entityType, publicId,
                before, after, context, reason.Reason, reason.Required, ct),
            _ => _audit.WriteChangeAsync(action, entityType, publicId, before, after, context,
                cancellationToken: ct)
        };
    }

    public async Task<bool> DeleteByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await _db.Set<TEntity>().FirstOrDefaultAsync(x => x.Id == internalId, cancellationToken);
        if (entity is null)
        {
            return false;
        }

        var oldValues = Snapshot(entity);
        if (typeof(TEntity) == typeof(PersonAdditionalLaborRoleAssignment))
        {
            await _db.HardDeleteAsync<TEntity>(new[] { entity.Id }, cancellationToken);
        }
        else
        {
            _db.Set<TEntity>().Remove(entity);
            await _db.SaveChangesAsync(cancellationToken);
        }

        await WriteAuditAsync("Delete", entity, oldValues, null, null, null, cancellationToken);
        return true;
    }

    private static Expression<Func<TEntity, bool>> BuildSearchPredicate(
        string search
    )
    {
        return BuildSearchPredicateCore(search, useAccentInsensitiveSql: true);
    }

    private static Expression<Func<TEntity, bool>> BuildInMemorySearchPredicate(
        string search
    )
    {
        return BuildSearchPredicateCore(search, useAccentInsensitiveSql: false);
    }

    private static Expression<Func<TEntity, bool>> BuildSearchPredicateCore(
        string search,
        bool useAccentInsensitiveSql
    )
    {
        var normalizedSearch = search.Trim().ToLowerInvariant();
        var parameter = Expression.Parameter(typeof(TEntity), "entity");
        Expression? body = null;

        foreach (var property in typeof(TEntity).GetProperties().Where(p =>
            p.CanRead &&
            p.CanWrite &&
            p.GetMethod?.IsPublic == true &&
            p.SetMethod?.IsPublic == true &&
            p.GetCustomAttribute<NotMappedAttribute>() is null &&
            p.PropertyType == typeof(string)))
        {
            var propertyAccess = Expression.Property(parameter, property);
            var notNull = Expression.NotEqual(propertyAccess, Expression.Constant(null, typeof(string)));
            var loweredValue = Expression.Call(propertyAccess, nameof(string.ToLower), Type.EmptyTypes);
            var searchableValue = useAccentInsensitiveSql ? SqlServerTextSearch.AccentInsensitive(loweredValue) : loweredValue;
            var containsSearch = Expression.Call(searchableValue, nameof(string.Contains), Type.EmptyTypes, Expression.Constant(normalizedSearch));
            var condition = Expression.AndAlso(notNull, containsSearch);
            body = body is null ? condition : Expression.OrElse(body, condition);
        }

        Expression PersonNameContains(Expression person)
        {
            var firstName = Expression.Property(person, nameof(Person.FirstName));
            var lastName = Expression.Property(person, nameof(Person.LastName));
            var space = Expression.Constant(" ");
            var concat = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!;
            var searchValue = Expression.Constant(normalizedSearch);

            Expression ContainsFullName(Expression first, Expression last)
            {
                var fullName = Expression.Call(concat, Expression.Call(concat, first, space), last);
                var loweredFullName = Expression.Call(fullName, nameof(string.ToLower), Type.EmptyTypes);
                var searchableFullName = useAccentInsensitiveSql
                    ? SqlServerTextSearch.AccentInsensitive(loweredFullName)
                    : loweredFullName;
                return Expression.Call(searchableFullName, nameof(string.Contains), Type.EmptyTypes,
                    searchValue);
            }

            return Expression.OrElse(
                ContainsFullName(firstName, lastName),
                ContainsFullName(lastName, firstName));
        }

        if (typeof(TEntity) == typeof(Person))
        {
            body = Expression.OrElse(body!, PersonNameContains(parameter));
        }
        else if (typeof(TEntity) == typeof(Account))
        {
            var person = Expression.Property(parameter, nameof(Account.Person));
            var personPresent = Expression.NotEqual(person, Expression.Constant(null, typeof(Person)));
            var firstName = Expression.Property(person, nameof(Person.FirstName));
            var lastName = Expression.Property(person, nameof(Person.LastName));
            var employeeNumber = Expression.Property(person, nameof(Person.EmployeeNumber));
            Expression ContainsLowered(Expression value)
            {
                var lowered = Expression.Call(value, nameof(string.ToLower), Type.EmptyTypes);
                var searchable = useAccentInsensitiveSql ? SqlServerTextSearch.AccentInsensitive(lowered) : lowered;
                return Expression.Call(searchable, nameof(string.Contains), Type.EmptyTypes, Expression.Constant(normalizedSearch));
            }
            var personMatches = Expression.OrElse(
                Expression.OrElse(ContainsLowered(firstName), ContainsLowered(lastName)),
                Expression.OrElse(ContainsLowered(employeeNumber), PersonNameContains(person)));
            body = Expression.OrElse(body!, Expression.AndAlso(personPresent, personMatches));
        }

        body ??= Expression.Constant(false);
        return Expression.Lambda<Func<TEntity, bool>>(body, parameter);
    }

    private static IQueryable<TEntity> ApplyFilters(
        IQueryable<TEntity> query,
        IReadOnlyDictionary<string, string> filters,
        bool useAccentInsensitiveSql
    )
    {
        var parameter = Expression.Parameter(typeof(TEntity), "entity");
        Expression? body = null;

        foreach (var filter in filters)
        {
            if (string.IsNullOrWhiteSpace(filter.Key) || string.IsNullOrWhiteSpace(filter.Value))
            {
                continue;
            }
            var condition = BuildFilterCondition(parameter, filter.Key.Trim(), filter.Value.Trim(), useAccentInsensitiveSql);
            if (condition is null)
            {
                continue;
            }
            body = body is null ? condition : Expression.AndAlso(body, condition);
        }

        if (body is null)
        {
            return query;
        }
        var lambda = Expression.Lambda<Func<TEntity, bool>>(body, parameter);
        return query.Where(lambda);
    }

    private static Expression? BuildFilterCondition(
        ParameterExpression parameter,
        string propertyName,
        string rawValue,
        bool useAccentInsensitiveSql
    )
    {
        var property = ResolvePublicProperty(propertyName, "FILTER_FIELD_NOT_FOUND", $"filter.{propertyName}");
        if (property is null)
        {
            return null;
        }

        var propertyType = property.PropertyType;
        var nullableType = Nullable.GetUnderlyingType(propertyType);
        var targetType = nullableType ?? propertyType;
        var propertyAccess = Expression.Property(parameter, property);
        if (typeof(TEntity) == typeof(Person) && property.Name == nameof(Person.EmploymentStatus))
            return BuildPersonEmploymentStatusFilter(propertyAccess, rawValue);

        Expression valueAccess = propertyAccess;
        Expression? hasValue = null;

        if (nullableType is not null)
        {
            hasValue = Expression.Property(propertyAccess, nameof(Nullable<int>.HasValue));
            valueAccess = Expression.Property(propertyAccess, nameof(Nullable<int>.Value));
        }

        Expression? condition = targetType switch
        {
            _ when targetType == typeof(string) => BuildStringFilter(propertyAccess, rawValue, useAccentInsensitiveSql, property.Name == nameof(Account.Status)),
            _ when targetType == typeof(Guid) => BuildGuidFilter(valueAccess, rawValue, propertyName),
            _ when targetType == typeof(bool) => BuildBoolFilter(valueAccess, rawValue),
            _ when targetType == typeof(DateTimeOffset) => BuildDateTimeOffsetFilter(valueAccess, rawValue),
            _ when targetType == typeof(DateTime) => BuildDateTimeFilter(valueAccess, rawValue),
            _ when targetType.IsEnum => BuildEnumFilter(valueAccess, rawValue, targetType),
            _ when IsNumericType(targetType) => BuildNumericFilter(valueAccess, rawValue, targetType),
            _ => null
        };

        if (condition is null)
        {
            return null;
        }
        return hasValue is null ? condition : Expression.AndAlso(hasValue, condition);
    }

    private static Expression? BuildStringFilter(
        Expression propertyAccess,
        string rawValue,
        bool useAccentInsensitiveSql,
        bool exact = false
    )
    {
        var normalized = rawValue.Trim().ToLowerInvariant();
        var notNull = Expression.NotEqual(propertyAccess, Expression.Constant(null, typeof(string)));
        var loweredValue = Expression.Call(propertyAccess, nameof(string.ToLower), Type.EmptyTypes);
        var searchableValue = useAccentInsensitiveSql ? SqlServerTextSearch.AccentInsensitive(loweredValue) : loweredValue;
        Expression match = exact
            ? Expression.Equal(searchableValue, Expression.Constant(normalized))
            : Expression.Call(searchableValue, nameof(string.Contains), Type.EmptyTypes, Expression.Constant(normalized));
        return Expression.AndAlso(notNull, match);
    }

    private static Expression BuildPersonEmploymentStatusFilter(Expression propertyAccess, string rawValue)
    {
        var trimmed = Expression.Call(propertyAccess, nameof(string.Trim), Type.EmptyTypes);
        var normalized = Expression.Call(trimmed, nameof(string.ToLower), Type.EmptyTypes);
        var aliases = PersonEmploymentStatuses.Aliases(rawValue).ToArray();
        var match = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(string)],
            Expression.Constant(aliases), normalized);
        return Expression.AndAlso(Expression.NotEqual(propertyAccess, Expression.Constant(null, typeof(string))), match);
    }

    private static Expression BuildGuidFilter(
        Expression valueAccess,
        string rawValue,
        string propertyName
    )
    {
        if (!Guid.TryParse(rawValue, out var parsed) || parsed == Guid.Empty)
        {
            throw DynamicEntityQueryException.BadRequest(
                "PUBLIC_IDENTIFIER_INVALID",
                $"El filtro '{propertyName}' debe recibir un identificador público válido.",
                $"filter.{propertyName}");
        }

        return Expression.Equal(valueAccess, Expression.Constant(parsed, typeof(Guid)));
    }

    private static Expression? BuildBoolFilter(
        Expression valueAccess,
        string rawValue
    )
    {
        if (!TryParseBool(rawValue, out var parsed))
        {
            return null;
        }
        return Expression.Equal(valueAccess, Expression.Constant(parsed));
    }

    private static Expression? BuildDateTimeOffsetFilter(
        Expression valueAccess,
        string rawValue
    )
    {
        if (!DateTimeOffset.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed))
        {
            return null;
        }
        if (IsDateOnly(rawValue))
        {
            var start = new DateTimeOffset(parsed.Date, parsed.Offset);
            var end = start.AddDays(1);
            return Expression.AndAlso(
                Expression.GreaterThanOrEqual(valueAccess, Expression.Constant(start, typeof(DateTimeOffset))),
                Expression.LessThan(valueAccess, Expression.Constant(end, typeof(DateTimeOffset))));
        }

        return Expression.Equal(valueAccess, Expression.Constant(parsed, typeof(DateTimeOffset)));
    }

    private static Expression? BuildDateTimeFilter(
        Expression valueAccess,
        string rawValue
    )
    {
        if (!DateTime.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed))
        {
            return null;
        }
        if (IsDateOnly(rawValue))
        {
            var start = parsed.Date;
            var end = start.AddDays(1);
            return Expression.AndAlso(
                Expression.GreaterThanOrEqual(valueAccess, Expression.Constant(start, typeof(DateTime))),
                Expression.LessThan(valueAccess, Expression.Constant(end, typeof(DateTime))));
        }

        return Expression.Equal(valueAccess, Expression.Constant(parsed, typeof(DateTime)));
    }

    private static Expression? BuildEnumFilter(
        Expression valueAccess,
        string rawValue,
        Type enumType
    )
    {
        try
        {
            var parsed = Enum.Parse(enumType, rawValue, ignoreCase: true);
            return Expression.Equal(valueAccess, Expression.Constant(parsed, enumType));
        }
        catch
        {
            return null;
        }
    }

    private static Expression? BuildNumericFilter(
        Expression valueAccess,
        string rawValue,
        Type targetType
    )
    {
        try
        {
            if (rawValue.Contains(','))
            {
                var stringParts = rawValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var parsedList = stringParts.Select(v => Convert.ChangeType(v, targetType, CultureInfo.InvariantCulture)).ToList();

                if (parsedList.Count == 0)
                {
                    return null;
                }

                var containsMethod = typeof(Enumerable).GetMethods()
                    .First(m => m.Name == nameof(Enumerable.Contains) && m.GetParameters().Length == 2)
                    .MakeGenericMethod(targetType);

                return Expression.Call(containsMethod, Expression.Constant(parsedList), valueAccess);
            }

            var parsed = Convert.ChangeType(rawValue, targetType, CultureInfo.InvariantCulture);
            return Expression.Equal(valueAccess, Expression.Constant(parsed, targetType));
        }
        catch
        {
            return null;
        }
    }

    private IQueryable<TEntity> ApplyOrdering(
        IQueryable<TEntity> query,
        string? sortBy,
        string? sortDir,
        DateTimeOffset queryInstant
    )
    {
        if (typeof(TEntity) == typeof(AccessGovernancePolicy)
            && (string.Equals(sortBy, "minimumCriticality", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "status", StringComparison.OrdinalIgnoreCase)))
        {
            var byState = string.Equals(sortBy, "status", StringComparison.OrdinalIgnoreCase);
            var policies = ((IQueryable<AccessGovernancePolicy>)(object)query).Select(policy => new
            {
                Policy = policy,
                Label = byState ? (policy.Status == "Active" ? "Activa" : "Desactivada")
                    : policy.MinimumCriticality == "" ? "Cualquier criticidad"
                    : policy.MinimumCriticality == "Low" ? "Baja"
                    : policy.MinimumCriticality == "Medium" ? "Media"
                    : policy.MinimumCriticality == "High" ? "Alta"
                    : policy.MinimumCriticality == "Critical" ? "Crítica" : policy.MinimumCriticality
            });
            var orderedPolicies = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase)
                ? policies.OrderBy(x => x.Label == null).ThenByDescending(x => x.Label).ThenBy(x => x.Policy.Id)
                : policies.OrderBy(x => x.Label == null).ThenBy(x => x.Label).ThenBy(x => x.Policy.Id);
            return (IQueryable<TEntity>)(object)orderedPolicies.Select(x => x.Policy);
        }
        if ((typeof(TEntity) == typeof(Position) || typeof(TEntity) == typeof(LaborRole))
            && (string.Equals(sortBy, "name", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "criticality", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "status", StringComparison.OrdinalIgnoreCase)
                || (typeof(TEntity) == typeof(Position) && string.Equals(sortBy, "deletionPending", StringComparison.OrdinalIgnoreCase))))
        {
            return OrganizationCatalogDisplayOrdering.Apply(query, _db, sortBy!, sortDir, typeof(TEntity).Name);
        }
        if ((typeof(TEntity) == typeof(CostCenter) || typeof(TEntity) == typeof(OrganizationUnitType))
            && (string.Equals(sortBy, "name", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "companyId", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "status", StringComparison.OrdinalIgnoreCase)))
        {
            return OrganizationCatalogDisplayOrdering.Apply(query, _db, sortBy!, sortDir, typeof(TEntity).Name);
        }
        if ((typeof(TEntity) == typeof(TechnicalPlatform) && string.Equals(sortBy, "criticality", StringComparison.OrdinalIgnoreCase))
            || (typeof(TEntity) == typeof(SoDRule) && string.Equals(sortBy, "severity", StringComparison.OrdinalIgnoreCase)))
        {
            var levelProperty = typeof(TEntity) == typeof(TechnicalPlatform) ? nameof(TechnicalPlatform.Criticality) : nameof(SoDRule.Severity);
            return CatalogLevelDisplayOrdering.Apply(query, levelProperty, string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase));
        }
        if (typeof(TEntity) == typeof(TechnicalPlatform)
            && (string.Equals(sortBy, "functionalOwnerPersonId", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "technicalOwnerPersonId", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "securityOwnerPersonId", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "type", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "status", StringComparison.OrdinalIgnoreCase)))
        {
            return (IQueryable<TEntity>)(object)TechnicalCatalogDisplayOrdering.ApplyPlatform(
                (IQueryable<TechnicalPlatform>)(object)query, _db, sortBy!, sortDir);
        }
        if (typeof(TEntity) == typeof(SoDRule)
            && (string.Equals(sortBy, "technicalPlatform", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "status", StringComparison.OrdinalIgnoreCase)))
        {
            return (IQueryable<TEntity>)(object)TechnicalCatalogDisplayOrdering.ApplyRule(
                (IQueryable<SoDRule>)(object)query, _db, sortBy!, sortDir);
        }
        if (typeof(TEntity) == typeof(ScheduledJob)
            && (string.Equals(sortBy, "scheduleType", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "module", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "status", StringComparison.OrdinalIgnoreCase)))
        {
            return (IQueryable<TEntity>)(object)ScheduledJobDisplayOrdering.Apply(
                (IQueryable<ScheduledJob>)(object)query, _db, sortBy!, sortDir);
        }
        if (typeof(TEntity) == typeof(Account)
            && (string.Equals(sortBy, "username", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "technicalPlatform", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "accountType", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "status", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "person", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "personEmployeeNumber", StringComparison.OrdinalIgnoreCase)))
        {
            return (IQueryable<TEntity>)(object)AccountDisplayOrdering.Apply(
                (IQueryable<Account>)(object)query, _db, sortBy!, sortDir);
        }
        if (typeof(TEntity) == typeof(Account) && string.Equals(sortBy, "isOrphan", StringComparison.OrdinalIgnoreCase))
        {
            var accounts = (IQueryable<Account>)(object)query;
            var orderedAccounts = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase)
                ? accounts.OrderByDescending(x => x.PersonId == null).ThenBy(x => x.Id)
                : accounts.OrderBy(x => x.PersonId == null).ThenBy(x => x.Id);
            return (IQueryable<TEntity>)(object)orderedAccounts;
        }
        if (typeof(TEntity) == typeof(Person)
            && string.Equals(sortBy, PersonPrimaryPositionQueries.SortName, StringComparison.OrdinalIgnoreCase))
        {
            return (IQueryable<TEntity>)(object)PersonPrimaryPositionQueries.ApplyOrdering(
                (IQueryable<Person>)(object)query, _db, sortDir, queryInstant);
        }
        if (typeof(TEntity) == typeof(Person)
            && (string.Equals(sortBy, "visibleName", StringComparison.OrdinalIgnoreCase)
                || string.Equals(sortBy, "fullName", StringComparison.OrdinalIgnoreCase)))
        {
            var people = (IQueryable<Person>)(object)query;
            var reverse = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
            var orderedPeople = reverse
                ? people.OrderBy(x => x.FirstName == null || x.FirstName == "").ThenByDescending(x => x.FirstName)
                    .ThenBy(x => x.LastName == null || x.LastName == "").ThenByDescending(x => x.LastName)
                    .ThenBy(x => x.EmployeeNumber == null || x.EmployeeNumber == "").ThenByDescending(x => x.EmployeeNumber)
                    .ThenBy(x => x.Id)
                : people.OrderBy(x => x.FirstName == null || x.FirstName == "").ThenBy(x => x.FirstName)
                    .ThenBy(x => x.LastName == null || x.LastName == "").ThenBy(x => x.LastName)
                    .ThenBy(x => x.EmployeeNumber == null || x.EmployeeNumber == "").ThenBy(x => x.EmployeeNumber)
                    .ThenBy(x => x.Id);
            return (IQueryable<TEntity>)(object)orderedPeople;
        }
        if (typeof(TEntity) == typeof(Person) && string.Equals(sortBy, "status", StringComparison.OrdinalIgnoreCase))
        {
            var people = ((IQueryable<Person>)(object)query).Select(person => new
            {
                Person = person,
                Status = (person.EmploymentStatus ?? "").Trim().ToLower()
            }).Select(row => new
            {
                row.Person,
                Label = PersonEmploymentStatuses.Active.Contains(row.Status) ? "Activo"
                    : PersonEmploymentStatuses.Inactive.Contains(row.Status) ? "Inactivo"
                    : PersonEmploymentStatuses.Leave.Contains(row.Status) ? "Licencia"
                    : PersonEmploymentStatuses.Suspended.Contains(row.Status) ? "Suspendido"
                    : PersonEmploymentStatuses.Terminated.Contains(row.Status) ? "Baja"
                    : row.Status == "" ? "Sin estado" : "Estado desconocido"
            });
            var orderedPersonStates = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase)
                ? people.OrderByDescending(x => x.Label).ThenBy(x => x.Person.Id)
                : people.OrderBy(x => x.Label).ThenBy(x => x.Person.Id);
            return (IQueryable<TEntity>)(object)orderedPersonStates.Select(x => x.Person);
        }
        if (typeof(TEntity) == typeof(Person) && string.Equals(sortBy, "identity", StringComparison.OrdinalIgnoreCase))
        {
            var people = (IQueryable<Person>)(object)query;
            var reverse = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
            var orderedPeople = reverse
                ? people.OrderBy(x => x.LastName == null || x.LastName == "").ThenByDescending(x => x.LastName)
                    .ThenBy(x => x.FirstName == null || x.FirstName == "").ThenByDescending(x => x.FirstName)
                    .ThenBy(x => x.EmployeeNumber == null || x.EmployeeNumber == "").ThenByDescending(x => x.EmployeeNumber).ThenBy(x => x.Id)
                : people.OrderBy(x => x.LastName == null || x.LastName == "").ThenBy(x => x.LastName)
                    .ThenBy(x => x.FirstName == null || x.FirstName == "").ThenBy(x => x.FirstName)
                    .ThenBy(x => x.EmployeeNumber == null || x.EmployeeNumber == "").ThenBy(x => x.EmployeeNumber).ThenBy(x => x.Id);
            return (IQueryable<TEntity>)(object)orderedPeople;
        }
        var property = string.IsNullOrWhiteSpace(sortBy)
            ? null
            : ResolvePublicProperty(sortBy, "ORDER_FIELD_NOT_FOUND", "sortBy");

        if (property is null)
        {
            return query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id);
        }

        var descending = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var parameter = Expression.Parameter(typeof(TEntity), "entity");
        var propertyAccess = Expression.Property(parameter, property);
        var keySelector = Expression.Lambda(propertyAccess, parameter);
        var valueType = Nullable.GetUnderlyingType(property.PropertyType);
        var nullableDate = valueType == typeof(DateTimeOffset) || valueType == typeof(DateTime) || valueType == typeof(DateOnly);
        var textValue = property.PropertyType == typeof(string);
        if (nullableDate || textValue)
        {
            Expression missing = Expression.Equal(propertyAccess, Expression.Constant(null, property.PropertyType));
            if (textValue) missing = Expression.OrElse(missing, Expression.Equal(propertyAccess, Expression.Constant(string.Empty)));
            query = query.OrderBy(Expression.Lambda<Func<TEntity, bool>>(missing, parameter));
        }
        var methodName = nullableDate || textValue
            ? descending ? nameof(Queryable.ThenByDescending) : nameof(Queryable.ThenBy)
            : descending ? nameof(Queryable.OrderByDescending) : nameof(Queryable.OrderBy);
        var method = typeof(Queryable).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(m => m.Name == methodName && m.GetParameters().Length == 2);
        var generic = method.MakeGenericMethod(typeof(TEntity), property.PropertyType);
        var ordered = (IOrderedQueryable<TEntity>)generic.Invoke(null, new object[] { query, keySelector })!;
        return ordered.ThenBy(x => x.Id);
    }

    private static PropertyInfo? ResolvePublicProperty(
        string requestedName,
        string errorCode,
        string field
    )
    {
        var normalizedName = string.Equals(requestedName, "id", StringComparison.OrdinalIgnoreCase)
            && typeof(PublicEntity).IsAssignableFrom(typeof(TEntity))
                ? nameof(PublicEntity.PublicId)
                : requestedName;
        var property = typeof(TEntity).GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(candidate => candidate.CanRead
                && (string.Equals(candidate.Name, normalizedName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(
                        candidate.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name,
                        normalizedName,
                        StringComparison.OrdinalIgnoreCase)));

        if (property is null)
        {
            return null;
        }

        if (IsInternalNumericIdentifier(property) || IsIgnoredForJson(property))
        {
            throw DynamicEntityQueryException.BadRequest(
                errorCode,
                $"La propiedad '{requestedName}' no es un campo público consultable.",
                field);
        }

        return property;
    }

    private static bool IsInternalNumericIdentifier(
        PropertyInfo property
    )
    {
        if (!IsIdentifierName(property.Name))
        {
            return false;
        }
        var propertyType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        return IsNumericType(propertyType);
    }

    private static bool IsIdentifierName(
        string propertyName
    )
    {
        return string.Equals(propertyName, nameof(BaseEntity.Id), StringComparison.OrdinalIgnoreCase)
           || propertyName.EndsWith("Id", StringComparison.OrdinalIgnoreCase)
           || propertyName.EndsWith("Ids", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsIgnoredForJson(
        PropertyInfo property
    )
    {
        return property.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition == JsonIgnoreCondition.Always;
    }

    private static bool IsNumericType(
        Type type
    )
    {
        return type == typeof(byte)
           || type == typeof(short)
           || type == typeof(int)
           || type == typeof(long)
           || type == typeof(float)
           || type == typeof(double)
           || type == typeof(decimal);
    }

    private static bool IsDateOnly(
        string rawValue
    )
    {
        return rawValue.Trim().Length <= 10;
    }

    private static bool TryParseBool(
        string rawValue,
        out bool value
    )
    {
        var normalized = rawValue.Trim().ToLowerInvariant();
        if (bool.TryParse(normalized, out value))
        {
            return true;
        }
        switch (normalized)
        {
            case "1":
            case "si":
            case "sí":
            case "yes":
            case "activo":
            case "activa":
            case "enabled":
            case "habilitado":
            case "habilitada":
                value = true;
                return true;
            case "0":
            case "no":
            case "inactivo":
            case "inactiva":
            case "disabled":
            case "deshabilitado":
            case "deshabilitada":
                value = false;
                return true;
            default:
                value = false;
                return false;
        }
    }


    private static void PrepareForCreate(
        TEntity entity
    )
    {
        entity.Id = 0;
        if (entity is PublicEntity publicEntity)
        {
            publicEntity.PublicId = Guid.NewGuid();
        }
        entity.CreatedAt = default;
        entity.CreatedBySysUserId = null;
        entity.UpdatedAt = null;
        entity.UpdatedBySysUserId = null;
        entity.DeletedAt = null;
        entity.DeletedBySysUserId = null;
        entity.IsDeleted = false;
        entity.RowVersion = Array.Empty<byte>();
    }

    private static readonly HashSet<string> ProtectedUpdatePropertyNames = new(StringComparer.Ordinal)
    {
        nameof(BaseEntity.Id),
        nameof(PublicEntity.PublicId),
        nameof(BaseEntity.CreatedAt),
        nameof(BaseEntity.CreatedBySysUserId),
        nameof(BaseEntity.UpdatedAt),
        nameof(BaseEntity.UpdatedBySysUserId),
        nameof(BaseEntity.DeletedAt),
        nameof(BaseEntity.DeletedBySysUserId),
        nameof(BaseEntity.IsDeleted),
        nameof(BaseEntity.RowVersion)
    };

    private static readonly HashSet<string> SysUserMutableUpdatePropertyNames = new(StringComparer.Ordinal)
    {
        nameof(SysUser.Username),
        nameof(SysUser.Email),
        nameof(SysUser.DisplayName),
        nameof(SysUser.UserType),
        nameof(SysUser.AuthenticationSource),
        nameof(SysUser.IsActive),
        nameof(SysUser.PersonId)
    };

    private void ApplyMutableValues(
        TEntity target,
        TEntity incoming
    )
    {
        var entry = _db.Entry(target);
        var primaryKey = entry.Metadata.FindPrimaryKey();

        foreach (var mappedProperty in entry.Metadata.GetProperties())
        {
            if (primaryKey?.Properties.Contains(mappedProperty) == true
                || mappedProperty.IsConcurrencyToken
                || ProtectedUpdatePropertyNames.Contains(mappedProperty.Name)
                || (typeof(TEntity) == typeof(SysUser)
                    && !SysUserMutableUpdatePropertyNames.Contains(mappedProperty.Name)))
            {
                continue;
            }

            var clrProperty = mappedProperty.PropertyInfo;
            if (clrProperty is null
                || !clrProperty.CanRead
                || !clrProperty.CanWrite
                || clrProperty.GetMethod?.IsPublic != true
                || clrProperty.SetMethod?.IsPublic != true)
            {
                continue;
            }

            entry.Property(mappedProperty.Name).CurrentValue = clrProperty.GetValue(incoming);
        }
    }

    private static Dictionary<string, object?> Snapshot(
        TEntity entity
    )
    {
        return typeof(TEntity)
            .GetProperties()
            .Where(p => p.CanRead)
            .ToDictionary(p => p.Name, p => p.GetValue(entity));
    }

    private sealed record CrudAuditContext(UpdateIntent? UpdateIntent);

    private static void NormalizeEntity(
        TEntity entity
    )
    {
        if (entity is Account account)
        {
            account.NormalizeUsername();
        }
    }

    private static Guid? PublicIdOf(
        TEntity entity
    )
    {
        return entity is PublicEntity publicEntity ? publicEntity.PublicId : null;
    }
}
