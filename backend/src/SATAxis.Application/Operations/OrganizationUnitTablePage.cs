namespace SATAxis.Application.Operations;

public sealed record OrganizationUnitTablePerson(Guid Id, string Code, string Name, string Label, string Email);
public sealed record OrganizationUnitTablePage(IReadOnlyList<OrganizationUnitAdministrationItem> Items, int Total,
    int Page, int PageSize, int TotalCount, IReadOnlyList<OrganizationUnitTablePerson> Persons);
