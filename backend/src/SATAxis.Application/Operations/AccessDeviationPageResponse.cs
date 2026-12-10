namespace SATAxis.Application.Operations;

public sealed record AccessDeviationPageResponse(IReadOnlyList<AccessDeviationResponse> Items, int Total, int Page, int PageSize, string View, AccessDeviationPageKpis Kpis);
