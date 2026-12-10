namespace SATAxis.Application.DynamicQueries;

/// <summary>
/// Contrato base de relaciones que sólo pueden consultarse como navegación y no como raíz pública.
/// </summary>
public abstract class DynamicRelatedEntityDto
{
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public DateTimeOffset? DeletedAt { get; init; }
    public bool IsDeleted { get; init; }
    public byte[] RowVersion { get; init; } = Array.Empty<byte>();
}
