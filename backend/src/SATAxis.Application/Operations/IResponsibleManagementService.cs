namespace SATAxis.Application.Operations;

public interface IResponsibleManagementService
{
    Task<IReadOnlyList<ResponsibleRow>> GetAllAsync(
        CancellationToken cancellationToken = default
    );
}
