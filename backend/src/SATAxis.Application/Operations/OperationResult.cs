using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record OperationResult<T>(
    OperationStatus Status,
    T? Value = default,
    string? Error = null
)
{
    public static OperationResult<T> Success(
        T value
    )
    {
        return new(OperationStatus.Success, value);
    }
    public static OperationResult<T> NotFound(
        string? error = null
    )
    {
        return new(OperationStatus.NotFound, default, error);
    }
    public static OperationResult<T> Validation(
        string error
    )
    {
        return new(OperationStatus.ValidationError, default, error);
    }
    public static OperationResult<T> Conflict(
        string error
    )
    {
        return new(OperationStatus.Conflict, default, error);
    }
}
