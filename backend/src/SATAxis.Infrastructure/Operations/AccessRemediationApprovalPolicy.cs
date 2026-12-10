using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class AccessRemediationApprovalPolicy
{
    public static async Task<bool> ReadRequesterSelfApprovalAsync(
        SataxisDbContext db,
        CancellationToken cancellationToken)
    {
        var raw = await db.SystemParameters.AsNoTracking()
            .Where(x => !x.IsDeleted && x.Key == GovernanceParameterKeys.AllowRequesterSelfApproval)
            .Select(x => x.Value)
            .FirstOrDefaultAsync(cancellationToken);
        return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) || raw == "1";
    }
}
