using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Operations;

public sealed record ConnectorRunLogQuery
{
    [Range(1, 1_000_000, ErrorMessage = "La página debe estar entre 1 y 1.000.000.")]
    public int Page { get; init; } = 1;
    [Range(1, 200, ErrorMessage = "La página debe contener entre 1 y 200 registros.")]
    public int PageSize { get; init; } = 100;
    [StringLength(32, ErrorMessage = "El nivel admite hasta 32 caracteres.")]
    public string? Level { get; init; }
    [StringLength(400, ErrorMessage = "La búsqueda admite hasta 400 caracteres.")]
    public string? Search { get; init; }
    [RegularExpression("^(asc|desc)$", ErrorMessage = "El sentido debe ser asc o desc.")]
    public string SortDir { get; init; } = "asc";
}
