namespace SATAxis.Application.DynamicQueries;

/// <summary>
/// Contrato base de las entidades con identidad pública disponibles para consultas dinámicas.
/// </summary>
public abstract class DynamicPublicEntityDto
{
    public Guid Id { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public DateTimeOffset? DeletedAt { get; init; }
    public bool IsDeleted { get; init; }
    public byte[] RowVersion { get; init; } = Array.Empty<byte>();
}
