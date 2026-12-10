namespace SATAxis.Application.DynamicQueries;

public sealed class BusinessApplicationConnectorDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid BusinessApplicationId { get; init; }
    public Guid ConnectorId { get; init; }
    public BusinessApplicationDynamicQueryDto? BusinessApplication { get; init; }
    public ConnectorDynamicQueryDto? Connector { get; init; }
    public IReadOnlyCollection<ApplicationConnectorAccountRecipientDynamicQueryDto>? AccountRecipients { get; init; }
}
