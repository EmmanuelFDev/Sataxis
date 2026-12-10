namespace SATAxis.Application.Operations;

public sealed record AccessRemediationActionCapabilitiesDto(
    OperationActionCapabilityDto CanAssign,
    OperationActionCapabilityDto CanApprove,
    OperationActionCapabilityDto CanReject,
    OperationActionCapabilityDto CanReopen,
    OperationActionCapabilityDto CanRecalculate,
    OperationActionCapabilityDto CanCompleteManual,
    OperationActionCapabilityDto CanRegisterException,
    OperationActionCapabilityDto CanVerify,
    OperationActionCapabilityDto CanObserve,
    OperationActionCapabilityDto CanRecoverSap,
    OperationActionCapabilityDto CanQueue,
    OperationActionCapabilityDto CanBulkSelect);
