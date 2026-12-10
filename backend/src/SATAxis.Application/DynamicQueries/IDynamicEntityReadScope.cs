namespace SATAxis.Application.DynamicQueries;

public interface IDynamicEntityReadScope<TEntity> where TEntity : class
{
    IQueryable<TEntity> Apply(
        IQueryable<TEntity> query
    );
}
