using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Data;

internal static class SqlServerTextSearch
{
    public const string SpanishAccentInsensitiveCollation = "Modern_Spanish_100_CI_AI";

    public static bool UsesSqlServer(IApplicationDataSession dataSession) =>
        dataSession is EfApplicationDataSession efSession && efSession.Context.Database.IsSqlServer();

    private static readonly MethodInfo CollateMethod = typeof(RelationalDbFunctionsExtensions)
        .GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Single(method => method.Name == nameof(RelationalDbFunctionsExtensions.Collate)
                          && method.IsGenericMethodDefinition
                          && method.GetParameters().Length == 3)
        .MakeGenericMethod(typeof(string));

    public static Expression AccentInsensitive(
        Expression value
    )
    {
        return Expression.Call(
            CollateMethod,
            Expression.Property(null, typeof(EF), nameof(EF.Functions)),
            value,
            Expression.Constant(SpanishAccentInsensitiveCollation));
    }

    public static IQueryable<T> WhereContains<T>(
        IQueryable<T> query,
        string search,
        bool useSqlServerCollation,
        params Expression<Func<T, string?>>[] selectors)
    {
        if (selectors.Length == 0 || string.IsNullOrWhiteSpace(search)) return query;

        var parameter = Expression.Parameter(typeof(T), "row");
        Expression? predicate = null;
        var containsMethod = typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!;
        var searchValue = Expression.Constant(search.Trim());

        foreach (var selector in selectors)
        {
            var value = new ParameterReplaceVisitor(selector.Parameters[0], parameter).Visit(selector.Body)!;
            value = Expression.Coalesce(value, Expression.Constant(string.Empty));
            if (useSqlServerCollation) value = AccentInsensitive(value);
            var contains = Expression.Call(value, containsMethod, searchValue);
            predicate = predicate is null ? contains : Expression.OrElse(predicate, contains);
        }

        return query.Where(Expression.Lambda<Func<T, bool>>(predicate!, parameter));
    }

    private sealed class ParameterReplaceVisitor(ParameterExpression source, ParameterExpression target)
        : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == source ? target : node;
    }

}
