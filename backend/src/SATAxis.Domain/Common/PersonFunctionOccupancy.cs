namespace SATAxis.Domain.Common;

public sealed record PersonFunctionOccupancy(
    long PersonId,
    PersonFunctionScope Scope,
    string EntityName,
    string FunctionKey,
    string FunctionName,
    string RelationKey,
    DateTimeOffset? StartDate = null,
    DateTimeOffset? EndDate = null,
    string? AuthorityVersion = null);
