using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Agile;

public sealed class PersonAgileAssignmentTableRequest : IValidatableObject
{
    public Guid? PersonId { get; init; }
    public string? StructureType { get; init; }
    public Guid? StructureId { get; init; }
    public Guid? AgileRoleId { get; init; }
    [StringLength(400, ErrorMessage = "La búsqueda admite hasta 400 caracteres.")]
    public string? Search { get; init; }
    [Range(1, 1_000_000, ErrorMessage = "La página debe estar entre 1 y 1.000.000.")]
    public int Page { get; init; } = 1;
    [Range(1, 100, ErrorMessage = "El tamaño de página debe estar entre 1 y 100.")]
    public int PageSize { get; init; } = 100;
    [Required(ErrorMessage = "La vigencia de la lista es obligatoria.")]
    [RegularExpression("^(all|current|scheduled|history)$", ErrorMessage = "La vigencia debe ser all, current, scheduled o history.")]
    public string Bucket { get; init; } = "current";
    [StringLength(64, ErrorMessage = "El campo de orden admite hasta 64 caracteres.")]
    public string? SortBy { get; init; }
    [Required(ErrorMessage = "El sentido de orden es obligatorio.")]
    [RegularExpression("^(asc|desc)$", ErrorMessage = "El sentido de orden debe ser asc o desc.")]
    public string SortDir { get; init; } = "asc";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!PersonId.HasValue && !StructureId.HasValue && !AgileRoleId.HasValue)
            yield return new("Indique una Identidad, una estructura o un Rol Agile para consultar sus asignaciones.");
        if (PersonId == Guid.Empty || StructureId == Guid.Empty || AgileRoleId == Guid.Empty)
            yield return new("Los identificadores del ámbito deben ser válidos.");
        if (StructureId.HasValue && StructureType is not ("Tribe" or "Squad" or "Chapter" or "Guild"))
            yield return new("Indique el tipo válido de la estructura seleccionada.", [nameof(StructureType)]);
        else if (StructureType is not null && StructureType is not ("Tribe" or "Squad" or "Chapter" or "Guild"))
            yield return new("El tipo de estructura debe ser Tribe, Squad, Chapter o Guild.", [nameof(StructureType)]);
    }
}
