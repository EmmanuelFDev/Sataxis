namespace SATAxis.Application.Operations;

public sealed record OrganizationCatalogTableRequest(
    string? ScopeType, Guid ScopeId, int Page = 1, int PageSize = 10,
    string? Search = null, string? Status = null, string? SortBy = null, string? SortDir = null)
{
    public Guid? EntityId { get; init; }
    public string? Source { get; init; }
    public bool IncludeDescendants { get; init; } = true;
}
