namespace SATAxis.Application.Operations;

public interface IPersonProfileApplicationService
{
    Task<UseCaseResponse> GetAsync(
        Guid? id,
        string? email,
        string? employeeNumber,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> UpdateAsync(
        Guid id,
        IReadOnlyDictionary<string, object?> values,
        CancellationToken cancellationToken = default,
        bool canManageLinkedUser = false
    );

}
