using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record BusinessApplicationDefinitionSaveResult(BusinessApplication Application, int PendingChanges)
{
    public AccessChangeTaskDto? GovernedTask { get; init; }
}
