namespace SATAxis.Application.DynamicQueries;

public sealed class ApplicationConnectorAccountRecipientDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid PersonId { get; init; }
    public string SelectionSource { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public AccountTechnicalConnectionDynamicQueryDto? AccountTechnicalConnection { get; init; }
    public BusinessApplicationConnectorDynamicQueryDto? BusinessApplicationConnector { get; init; }
    public PersonDynamicQueryDto? Person { get; init; }
    public IReadOnlyCollection<AccountTechnicalPermissionAssignmentDynamicQueryDto>? TechnicalPermissionAssignments { get; init; }
    public IReadOnlyCollection<AccountTechnicalRoleAssignmentDynamicQueryDto>? TechnicalRoleAssignments { get; init; }
}
