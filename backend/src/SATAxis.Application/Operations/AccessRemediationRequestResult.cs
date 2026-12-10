namespace SATAxis.Application.Operations;

public sealed record AccessRemediationRequestResult(Guid? Id, AccessChangeTaskDto? GovernedTask, string Message);
