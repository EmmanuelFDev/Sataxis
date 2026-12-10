namespace SATAxis.Application.Matrices;

public sealed record SecurityMatrixPublicationSnapshot(
    Guid MatrixId,
    Guid VersionId,
    int VersionNumber,
    string ContentHash,
    int RowCount,
    string Status
)
{
    public SecurityMatrixHeaderDefinition? Definition { get; init; }
    public bool IsBaseline { get; init; }
    public Guid? PublishedVersionId { get; init; }
}
