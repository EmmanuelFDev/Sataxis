namespace SATAxis.Application.Operations;

public sealed record OperationActionCapabilityDto(bool Allowed, string BlockReason = "", bool Visible = false);
