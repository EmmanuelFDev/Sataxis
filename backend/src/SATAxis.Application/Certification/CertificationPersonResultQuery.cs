namespace SATAxis.Application.Certification;

public sealed record CertificationPersonResultQuery(
    int Page = 1,
    int PageSize = 25,
    string Search = "",
    string Status = "",
    string SortBy = "",
    string SortDir = "asc",
    bool ExcludeIncomplete = false
);
