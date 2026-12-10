namespace SATAxis.Application.Certification;

public sealed record CertificationRunIncidentQuery(
    int Page = 1,
    int PageSize = 20,
    string Search = "",
    string Reason = "all",
    string AccessFilter = "all",
    string SortBy = "",
    string SortDir = "asc"
);

/// <summary>Resumen de causa; los Ítems y Desvíos relacionados tienen consultas propias.</summary>
public sealed record CertificationRunIncidentSummary(
    Guid RootItemId,
    Guid? PersonId,
    string PersonName,
    string EmployeeNumber,
    CertificationPersonIncident Incident,
    string NextStep,
    int RelatedItemCount,
    int RelatedDeviationCount)
{
    public string Id => Incident.Id;
}

public sealed record CertificationRunIncidentCounts(int Total, int WithAccesses, int WithoutAccesses);

public sealed record CertificationRunIncidentGroupPage(Guid RunId,int Page,int PageSize,int Total,
    int IncidentCount,IReadOnlyList<CertificationRunIncidentGroup> Items,
    IReadOnlyDictionary<Guid,int>? ConnectorIncidentCounts = null);

public sealed record CertificationRunIncidentPage(
    Guid RunId,
    int Page,
    int PageSize,
    int Total,
    CertificationRunIncidentCounts Counts,
    IReadOnlyList<CertificationRunIncidentSummary> Items
);

public sealed record CertificationIncidentDeviationPage(
    Guid RunId,
    string IncidentId,
    int Page,
    int PageSize,
    int Total,
    IReadOnlyList<Guid> Items
);

public sealed record CertificationIncidentAccessQuery(int Page=1,int PageSize=20,string Search="",
    string ResultFilter="all",string SortBy="",string SortDir="asc");

public sealed record CertificationIncidentAccessPage(Guid RunId,string IncidentId,int Page,int PageSize,
    int Total,int UnfilteredTotal,IReadOnlyList<CertificationEvaluation> Items);
