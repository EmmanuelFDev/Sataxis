namespace SATAxis.Application.LaborRoles;

public sealed record TechnicalAccessTablePage(
    IReadOnlyList<TechnicalAccessTableItem> Items, int Total, int Page, int PageSize);
