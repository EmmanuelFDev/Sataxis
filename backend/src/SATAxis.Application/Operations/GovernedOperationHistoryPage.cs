namespace SATAxis.Application.Operations;

public sealed record GovernedOperationHistoryQuery(int Page=1,int PageSize=20);

// El representante y la actividad corresponden al conjunto completo, aunque
// las filas del menú histórico se obtengan por páginas independientes.
public sealed record GovernedOperationHistoryPage(int Page,int PageSize,int Total,bool HasActiveWork,
    GovernedOperationSummaryDto? Representative,IReadOnlyList<GovernedOperationSummaryDto> Items);
