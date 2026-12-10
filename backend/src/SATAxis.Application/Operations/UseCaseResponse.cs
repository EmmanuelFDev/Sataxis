namespace SATAxis.Application.Operations;

public sealed record UseCaseResponse(
    UseCaseHttpStatus Status,
    object? Value = null
)
{
    public static UseCaseResponse Ok(
        object? value = null
    )
    {
        return new(UseCaseHttpStatus.Ok, value);
    }
    public static UseCaseResponse Created(
        object? value = null
    )
    {
        return new(UseCaseHttpStatus.Created, value);
    }
    public static UseCaseResponse Accepted(
        object? value = null
    )
    {
        return new(UseCaseHttpStatus.Accepted, value);
    }
    public static UseCaseResponse NoContent(
    )
    {
        return new(UseCaseHttpStatus.NoContent);
    }
    public static UseCaseResponse BadRequest(
        string message
    )
    {
        return new(UseCaseHttpStatus.BadRequest, new { message });
    }
    public static UseCaseResponse BadRequest(
        object details
    )
    {
        return new(UseCaseHttpStatus.BadRequest, details);
    }
    public static UseCaseResponse Forbidden(
        string message
    )
    {
        return new(UseCaseHttpStatus.Forbidden, new { message });
    }
    public static UseCaseResponse NotFound(
        string? message = null
    )
    {
        return new(UseCaseHttpStatus.NotFound, message is null ? null : new { message });
    }
    public static UseCaseResponse Conflict(
        string message
    )
    {
        return new(UseCaseHttpStatus.Conflict, new { message });
    }
}
