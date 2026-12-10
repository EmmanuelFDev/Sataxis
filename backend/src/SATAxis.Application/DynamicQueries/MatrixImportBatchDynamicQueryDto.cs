namespace SATAxis.Application.DynamicQueries;

public sealed class MatrixImportBatchDynamicQueryDto : DynamicPublicEntityDto
{
    public string ImportNumber { get; init; } = string.Empty;
    public Guid MatrixId { get; init; }
    public Guid MatrixGroupId { get; init; }
    public Guid? TemplateId { get; init; }
    public Guid? CreatedVersionId { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string Delimiter { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public int TotalRows { get; init; }
    public int ValidRows { get; init; }
    public int WarningRows { get; init; }
    public int ErrorRows { get; init; }
    public string Summary { get; init; } = string.Empty;
    public DateTimeOffset? CommittedAt { get; init; }
}
