using System.Text.Json.Serialization;

namespace SATAxis.Application.LaborRoles;

public sealed record TechnicalAccessCatalogPage(
    IReadOnlyList<TechnicalAccessCatalogItem> Items,
    int Total,
    int Page,
    int PageSize,
    int SelectedTotal = 0
);
