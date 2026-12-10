namespace SATAxis.Application.DynamicQueries;

public sealed class MatrixImportFileDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid BatchId { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public string Sha256 { get; init; } = string.Empty;
    public DateTimeOffset UploadedAt { get; init; }
}
