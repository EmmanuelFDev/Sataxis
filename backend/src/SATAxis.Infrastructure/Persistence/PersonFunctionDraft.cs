using SATAxis.Domain.Common;

namespace SATAxis.Infrastructure.Persistence;

internal sealed record PersonFunctionDraft(
    PersonFunctionScope Scope,
    IReadOnlyList<PersonFunctionOccupancy> Functions,
    bool ReplaceParent,
    PersonFunctionScope? Parent);
