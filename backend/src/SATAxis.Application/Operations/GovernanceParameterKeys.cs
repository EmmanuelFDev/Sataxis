using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public static class GovernanceParameterKeys
{
    public const string AllowRequesterSelfApproval = "GovernanceAllowRequesterSelfApproval";
    public const string OperationReasonMode = "GovernanceOperationReasonMode";
}
