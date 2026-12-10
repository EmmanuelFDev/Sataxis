namespace SATAxis.Application.Operations;

public sealed record PersonAccountCreationResponse(Guid PersonId, AccessChangeTaskDto? Task);
