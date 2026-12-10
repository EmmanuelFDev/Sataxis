namespace SATAxis.Application.Operations;

public interface IPersonAccessExclusionService
{
    Task<IReadOnlyList<AccessExclusionEvent>> HistoryAsync(Guid personId, Guid? assignmentId, Guid? ruleId, CancellationToken ct);
    Task<AccessExclusionPage> PageAsync(Guid personId, AccessExclusionFilter filter, CancellationToken ct);
    Task<IReadOnlyList<AccessExclusionRow>> ListAsync(Guid personId, CancellationToken ct);
    Task<AccessExclusionPreview> PreviewAsync(PersonAccessExclusionRequest request, CancellationToken ct);
    Task<Guid?> SaveAsync(PersonAccessExclusionRequest request, CancellationToken ct);
}
