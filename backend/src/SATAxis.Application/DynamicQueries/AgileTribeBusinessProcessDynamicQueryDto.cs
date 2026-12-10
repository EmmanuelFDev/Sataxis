namespace SATAxis.Application.DynamicQueries;

public sealed class AgileTribeBusinessProcessDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid AgileTribeId { get; init; }
    public Guid BusinessProcessId { get; init; }
    public AgileTribeDynamicQueryDto? AgileTribe { get; init; }
    public BusinessProcessDynamicQueryDto? BusinessProcess { get; init; }
}
