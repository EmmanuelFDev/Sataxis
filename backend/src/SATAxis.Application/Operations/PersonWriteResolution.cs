using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record PersonWriteResolution(
    Person? Person,
    UseCaseResponse? Error
);
