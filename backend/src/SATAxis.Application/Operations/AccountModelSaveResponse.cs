namespace SATAxis.Application.Operations;

public sealed record AccountModelSaveResponse(Guid AccountId, bool Changed, AccessChangeTaskDto? Task, RecipientRetirementResult? Retirement = null);
