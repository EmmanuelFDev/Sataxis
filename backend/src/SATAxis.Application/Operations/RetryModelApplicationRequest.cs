namespace SATAxis.Application.Operations;

public sealed record RetryModelApplicationRequest(string RowVersion, string? OperationReason = null);

public sealed record RetryApplicationItem(Guid Id, string RowVersion);
public sealed record ValidateRetryApplicationsRequest(IReadOnlyList<RetryApplicationItem> Items, string? OperationReason = null);
