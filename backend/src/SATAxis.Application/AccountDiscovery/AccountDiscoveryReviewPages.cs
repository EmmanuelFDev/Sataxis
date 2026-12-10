using SATAxis.Application.Diagnostics;

namespace SATAxis.Application.AccountDiscovery;

public sealed record AccountDiscoveryRunTableQuery(int Page=1,int PageSize=100,string Search="",string Status="all",
    Guid? ConnectorId=null,string SortBy="connectorName",string SortDir="asc",Guid? ContextId=null);

public sealed record AccountDiscoveryExecutionSummaryView(Guid Id,Guid ConnectorId,string ConnectorName,string Status,string Error,
    AccountPolicyView Policy,string SourceRevision,string ExternalScope,string ExternalAccountIdType,int CoverageCount,
    long EnumeratedCount,long ComparedCount,long BatchCount,long ElapsedMilliseconds,bool EnumerationComplete,
    DateTimeOffset StartedAt,DateTimeOffset? FinishedAt,Guid? InheritedExecutionId,ExternalOperationErrorDiagnostic? Diagnostic);

public sealed record AccountDiscoveryRunTablePage(IReadOnlyList<AccountDiscoveryExecutionSummaryView> Items,
    IReadOnlyList<AccountDiscoveryExecutionSummaryView> ContextItems,int Total,int Page,int PageSize);

public sealed record AccountDiscoveryCoveragePage(IReadOnlyList<AccountDiscoveryCoverage> Items,int Total,int Page,int PageSize);
