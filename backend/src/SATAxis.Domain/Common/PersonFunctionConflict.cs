namespace SATAxis.Domain.Common;

public sealed record PersonFunctionConflict(
    PersonFunctionOccupancy First,
    PersonFunctionOccupancy Second,
    bool IsDuplicate);
