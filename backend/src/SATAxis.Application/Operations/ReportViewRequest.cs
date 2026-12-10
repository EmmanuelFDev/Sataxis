namespace SATAxis.Application.Operations;

public sealed record ReportViewRequest(Guid RequestId, ReportQueryRequest Query);
public sealed record ReportViewResult(Guid RequestId, string Status, string Message, ReportPageDto? Page = null);

public static class ReportViewContracts
{
    public const string RequestSource = "ReportView";
    public const int MaximumRetainedPages = 128;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
}
