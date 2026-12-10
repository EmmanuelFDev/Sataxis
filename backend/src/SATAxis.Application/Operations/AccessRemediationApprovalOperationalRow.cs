using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record AccessRemediationApprovalOperationalRow(
    Guid ApproverSysUserId,
    string Approver,
    string Comment,
    DateTimeOffset ApprovedAt
)
{
    public string? ApproverPersonName { get; init; }
    public string? ApproverAccountDisplayName { get; init; }
}
