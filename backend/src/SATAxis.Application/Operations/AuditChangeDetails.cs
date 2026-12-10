namespace SATAxis.Application.Operations;

/// <summary>
/// Resultado tipado y determinista de los cambios de datos de un evento de auditoría.
/// Reutilizado por /audit, AUD_ACTIVITY y todos los canales de exportación.
/// </summary>
public sealed record AuditChangeDetails(
    int FieldCount,
    IReadOnlyList<string> Fields,
    IReadOnlyList<string> BeforeLines,
    IReadOnlyList<string> AfterLines,
    string NaturalFieldsSummary,
    string CompactSummary,
    string FieldsText,
    string BeforeText,
    string AfterText,
    AuditChangePresentation Presentation
)
{
    public bool HasChanges => FieldCount > 0;
}
