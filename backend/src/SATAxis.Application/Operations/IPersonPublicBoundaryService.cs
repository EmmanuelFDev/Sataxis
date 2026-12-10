using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IPersonPublicBoundaryService
{
    Task<PersonWriteResolution> ResolveWriteAsync(
        SavePersonRequest request,
        CancellationToken cancellationToken = default
    );

    Task<PersonResponse> ToResponseAsync(
        Person person,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<PersonResponse>> ToResponsesAsync(
        IReadOnlyCollection<Person> people,
        CancellationToken cancellationToken = default
    );
}
