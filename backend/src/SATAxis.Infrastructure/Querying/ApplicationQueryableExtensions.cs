using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;

namespace SATAxis.Infrastructure.Querying;

/// <summary>
/// Operaciones asíncronas para consultas expuestas por los puertos de Application.
/// La capa de presentación no depende de Entity Framework. Cuando la implementación
/// subyacente es EF Core, se invocan sus operadores asíncronos mediante el proveedor;
/// para consultas en memoria se utiliza un fallback determinístico.
/// </summary>
public static class ApplicationQueryableExtensions
{
    private const string EfExtensionsTypeName =
        "Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions, Microsoft.EntityFrameworkCore";

    private static readonly Type? EfExtensionsType = Type.GetType(EfExtensionsTypeName, throwOnError: false);
    private static readonly ConcurrentDictionary<string, MethodInfo?> MethodCache = new(StringComparer.Ordinal);

    public static IQueryable<T> AsNoTracking<T>(
        this IQueryable<T> source
    )
    {
        return InvokeEfQueryOperator(nameof(AsNoTracking), source) ?? source;
    }

    public static IQueryable<T> IgnoreQueryFilters<T>(
        this IQueryable<T> source
    )
    {
        return InvokeEfQueryOperator(nameof(IgnoreQueryFilters), source) ?? source;
    }

    public static Task<List<T>> ToListAsync<T>(
        this IQueryable<T> source,
        CancellationToken cancellationToken = default
    )
    {
        return InvokeEfAsync<List<T>>(nameof(ToListAsync), new[] { typeof(T) }, new object?[] { source, cancellationToken })
           ?? EnumerateAsync(source, cancellationToken);
    }

    public static async Task<T?> FirstOrDefaultAsync<T>(
        this IQueryable<T> source,
        CancellationToken cancellationToken = default
    )
    {
        var ef = InvokeEfAsync<T?>(nameof(FirstOrDefaultAsync), new[] { typeof(T) }, new object?[] { source, cancellationToken });
        if (ef is not null)
        {
            return await ef.ConfigureAwait(false);
        }

        await foreach (var item in AsAsyncEnumerable(source, cancellationToken).ConfigureAwait(false))
        {
            return item;
        }
        return default;
    }

    public static Task<T?> FirstOrDefaultAsync<T>(
        this IQueryable<T> source,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return source.Where(predicate).FirstOrDefaultAsync(cancellationToken);
    }

    public static async Task<bool> AnyAsync<T>(
        this IQueryable<T> source,
        CancellationToken cancellationToken = default
    )
    {
        var ef = InvokeEfAsync<bool>(nameof(AnyAsync), new[] { typeof(T) }, new object?[] { source, cancellationToken });
        if (ef is not null)
        {
            return await ef.ConfigureAwait(false);
        }

        await foreach (var _ in AsAsyncEnumerable(source.Take(1), cancellationToken).ConfigureAwait(false))
        {
            return true;
        }
        return false;
    }

    public static Task<bool> AnyAsync<T>(
        this IQueryable<T> source,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return source.Where(predicate).AnyAsync(cancellationToken);
    }

    public static async Task<int> CountAsync<T>(
        this IQueryable<T> source,
        CancellationToken cancellationToken = default
    )
    {
        var ef = InvokeEfAsync<int>(nameof(CountAsync), new[] { typeof(T) }, new object?[] { source, cancellationToken });
        if (ef is not null)
        {
            return await ef.ConfigureAwait(false);
        }

        var count = 0;
        await foreach (var _ in AsAsyncEnumerable(source, cancellationToken).ConfigureAwait(false))
        {
            checked { count++; }
        }
        return count;
    }

    public static Task<int> CountAsync<T>(
        this IQueryable<T> source,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return source.Where(predicate).CountAsync(cancellationToken);
    }

    public static async Task<long> LongCountAsync<T>(
        this IQueryable<T> source,
        CancellationToken cancellationToken = default
    )
    {
        var ef = InvokeEfAsync<long>(nameof(LongCountAsync), new[] { typeof(T) }, new object?[] { source, cancellationToken });
        if (ef is not null)
        {
            return await ef.ConfigureAwait(false);
        }

        long count = 0;
        await foreach (var _ in AsAsyncEnumerable(source, cancellationToken).ConfigureAwait(false))
        {
            checked { count++; }
        }
        return count;
    }

    public static Task<long> LongCountAsync<T>(
        this IQueryable<T> source,
        Expression<Func<T, bool>> predicate,
        CancellationToken cancellationToken = default
    )
    {
        return source.Where(predicate).LongCountAsync(cancellationToken);
    }

    public static async Task<T?> MaxAsync<T>(
        this IQueryable<T> source,
        CancellationToken cancellationToken = default
    )
    {
        var ef = InvokeEfAsync<T?>(nameof(MaxAsync), new[] { typeof(T) }, new object?[] { source, cancellationToken });
        if (ef is not null)
        {
            return await ef.ConfigureAwait(false);
        }

        var values = await source.ToListAsync(cancellationToken).ConfigureAwait(false);
        return values.Count == 0 ? default : values.Max();
    }

    public static async Task<Dictionary<TKey, TSource>> ToDictionaryAsync<TSource, TKey>(
        this IQueryable<TSource> source,
        Func<TSource, TKey> keySelector,
        CancellationToken cancellationToken = default
    )
        where TKey : notnull
    {
        var values = await source.ToListAsync(cancellationToken).ConfigureAwait(false);
        return values.ToDictionary(keySelector);
    }

    public static async Task<Dictionary<TKey, TElement>> ToDictionaryAsync<TSource, TKey, TElement>(
        this IQueryable<TSource> source,
        Func<TSource, TKey> keySelector,
        Func<TSource, TElement> elementSelector,
        CancellationToken cancellationToken = default
    )
        where TKey : notnull
    {
        var values = await source.ToListAsync(cancellationToken).ConfigureAwait(false);
        return values.ToDictionary(keySelector, elementSelector);
    }

    private static IQueryable<T>? InvokeEfQueryOperator<T>(
        string methodName,
        IQueryable<T> source
    )
    {
        var method = ResolveMethod(methodName, genericArgumentCount: 1, parameterCount: 1, hasPredicateParameter: false);
        if (method is null)
        {
            return null;
        }
        try
        {
            return (IQueryable<T>?)method.MakeGenericMethod(typeof(T)).Invoke(null, new object?[] { source });
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
        catch
        {
            return null;
        }
    }

    private static Task<TResult>? InvokeEfAsync<TResult>(
        string methodName,
        Type[] genericArguments,
        object?[] arguments
    )
    {
        var method = ResolveMethod(
            methodName,
            genericArguments.Length,
            arguments.Length,
            hasPredicateParameter: arguments.Any(value => value is LambdaExpression));
        if (method is null)
        {
            return null;
        }

        try
        {
            return (Task<TResult>?)method.MakeGenericMethod(genericArguments).Invoke(null, arguments);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
        catch
        {
            return null;
        }
    }

    private static MethodInfo? ResolveMethod(
        string name,
        int genericArgumentCount,
        int parameterCount,
        bool hasPredicateParameter
    )
    {
        var key = $"{name}:{genericArgumentCount}:{parameterCount}:{hasPredicateParameter}";
        return MethodCache.GetOrAdd(key, _ =>
        {
            if (EfExtensionsType is null)
            {
                return null;
            }
            return EfExtensionsType
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(method => method.Name == name
                                 && method.IsGenericMethodDefinition
                                 && method.GetGenericArguments().Length == genericArgumentCount)
                .Where(method => method.GetParameters().Length == parameterCount)
                .FirstOrDefault(method =>
                {
                    var parameters = method.GetParameters();
                    var hasExpression = parameters.Any(parameter =>
                        parameter.ParameterType.IsGenericType
                        && parameter.ParameterType.GetGenericTypeDefinition() == typeof(Expression<>));
                    return hasExpression == hasPredicateParameter;
                });
        });
    }

    private static async Task<List<T>> EnumerateAsync<T>(
        IQueryable<T> source,
        CancellationToken cancellationToken
    )
    {
        var result = new List<T>();
        await foreach (var item in AsAsyncEnumerable(source, cancellationToken).ConfigureAwait(false))
        {
            result.Add(item);
        }
        return result;
    }

    private static async IAsyncEnumerable<T> AsAsyncEnumerable<T>(
        IQueryable<T> source,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        if (source is IAsyncEnumerable<T> asyncSource)
        {
            await foreach (var item in asyncSource.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }
            yield break;
        }

        foreach (var item in source)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return item;
        }
    }
}
