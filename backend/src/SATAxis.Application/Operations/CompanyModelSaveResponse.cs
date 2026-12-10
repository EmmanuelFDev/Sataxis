namespace SATAxis.Application.Operations;

public sealed record CompanyModelSaveResponse(
    Guid Id, string Code, string Name, string LegalName, string? TaxId, string Description,
    byte[] RowVersion, DateTimeOffset CreatedAt, DateTimeOffset? UpdatedAt,
    AccessChangeTaskDto? GovernedTask)
{
    public bool CreationPending { get; init; }
}
