namespace SATAxis.Application.DynamicQueries;

public sealed class BusinessApplicationBusinessProcessDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid BusinessApplicationId { get; init; }
    public Guid BusinessProcessId { get; init; }
    public BusinessApplicationDynamicQueryDto? BusinessApplication { get; init; }
    public BusinessProcessDynamicQueryDto? BusinessProcess { get; init; }
}
