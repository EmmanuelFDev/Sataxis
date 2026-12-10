namespace SATAxis.Application.DynamicQueries;

public sealed class DynamicEntityQueryException : Exception
{
    public DynamicEntityQueryException(
        string code,
        string message,
        string? field = null,
        int statusCode = 400,
        Exception? innerException = null
    )
        : base(message, innerException)
    {
        Code = code;
        Field = field;
        StatusCode = statusCode;
    }

    public string Code { get; }
    public string? Field { get; }
    public int StatusCode { get; }

    public static DynamicEntityQueryException BadRequest(
        string code,
        string message,
        string? field = null
    )
    {
        return new(code, message, field);
    }

    public static DynamicEntityQueryException NotFound()
    {
        return new("ENTITY_NOT_FOUND", "No se encontró la entidad solicitada.", "id", 404);
    }
}
