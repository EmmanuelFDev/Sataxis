namespace SATAxis.Infrastructure.Services;

internal sealed record SqlNativeAccessTarget(
    string Mechanism,
    string ResourceReference,
    string AccessRight,
    string AccountName,
    string ExpectedAccountIdentity,
    string? ExpectedResourceIdentity = null);
