namespace SATAxis.Application.Certification;

public sealed record CertificationRunFindingQuery(int Page=1,int PageSize=50,string Search="",
    string Category="all",string Criticality="all",Guid? ApplicationId=null,string Status="all",
    string Grouping="type",string SortBy="person",string SortDir="asc",Guid? PersonId=null);

public sealed record CertificationRunFinding(CertificationAccessDeviationView Deviation,string Category,
    string CriticalityLabel,string StatusLabel,string ResultTitle,string Explanation,
    string RecommendationLabel,string ApplicationLabel,string SearchText);

public sealed record CertificationRunFindingGroupCount(string Key,string Label,int Count);

public sealed record CertificationRunFindingPersonOption(Guid Id,string Name,string EmployeeNumber);

public sealed record CertificationRunFindingPage(Guid RunId,int Page,int PageSize,int Total,int UnfilteredTotal,
    IReadOnlyList<CertificationRunFindingGroupCount> Groups,IReadOnlyList<CertificationRunFindingPersonOption> Persons,
    IReadOnlyList<CertificationRunFinding> Items);
