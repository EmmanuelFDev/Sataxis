using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record RevokeAccessPolicyExceptionRequest(
    string? OperationReason
);
