namespace SATAxis.Application.Certification;

public sealed record CertificationPersonReadQuery(
    int Page=1,int PageSize=20,string Search="",string ResultFilter="all",string SortBy="",string SortDir="asc");

// La cabecera no simula colecciones completas con arrays vacíos. Cada pestaña
// obtiene sus filas y totales mediante una consulta paginada independiente.
public sealed record CertificationPersonReadSummary(Guid RunId,string NodeKey,CertificationPersonResult PersonResult,
    string TechnicalPlatformName,string ApplicationName,int AccessCount,int DeviationCount,int IncidentCount,long MaxEvidenceAttachmentBytes);

public sealed record CertificationPersonAccessPage(Guid RunId,string NodeKey,Guid PersonPublicId,int Page,int PageSize,
    int Total,int UnfilteredTotal,IReadOnlyList<CertificationPersonAccessRow> Items);

public sealed record CertificationPersonAccessRow(string Key,CertificationEvaluation Evaluation);

public sealed record CertificationPersonIncidentQuery(int Page=1,int PageSize=20,string Search="",string Severity="all",
    string SortBy="",string SortDir="asc",string SelectedIncidentId="");

public sealed record CertificationPersonIncidentPage(Guid RunId,string NodeKey,Guid PersonPublicId,int Page,int PageSize,
    int Total,int UnfilteredTotal,IReadOnlyList<CertificationPersonIncident> Items);
