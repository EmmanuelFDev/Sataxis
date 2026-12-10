namespace SATAxis.Application.DynamicQueries;

public sealed class DynamicEntityQueryOptions
{
    public int DefaultPageSize { get; init; } = 30;
    public int MaximumPageSize { get; init; } = 200;
    public int MaximumFilterNodes { get; init; } = 100;
    public int MaximumFilterGroupDepth { get; init; } = 8;
    public int MaximumPropertyPathDepth { get; init; } = 8;
    public int MaximumOrderFields { get; init; } = 10;
    public int MaximumSelectedFields { get; init; } = 200;
    public int MaximumExplicitExpands { get; init; } = 30;
    public int MaximumExpandDepth { get; init; } = 6;
}
