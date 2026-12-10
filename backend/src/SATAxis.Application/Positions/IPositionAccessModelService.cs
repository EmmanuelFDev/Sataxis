namespace SATAxis.Application.Positions;

public interface IPositionAccessModelService
{
    Task<PositionAccessModelReadModel?> GetAsync(
        Guid positionId,
        CancellationToken cancellationToken = default
    );

}
