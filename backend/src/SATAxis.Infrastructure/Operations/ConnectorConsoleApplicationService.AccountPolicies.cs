using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.AccountDiscovery;
using Microsoft.EntityFrameworkCore;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ConnectorConsoleApplicationService
{
    private readonly AccountNamePolicyValidator _accountNamePolicies;

    private async Task<string?> ValidateAccountPolicyAsync(PutConnectorConfigurationRequest configuration, CancellationToken ct)
    {
        if (configuration.AccountNamePolicyMode == "Global")
        {
            var expression = await _db.SystemParameters.AsNoTracking()
                .Where(row => row.Key == AccountNamePolicyResolver.GlobalExpressionKey && !row.IsDeleted)
                .OrderByDescending(row => row.Id).Select(row => row.Value).FirstOrDefaultAsync(ct);
            return string.IsNullOrWhiteSpace(expression)
                ? "La política global de nombres de cuenta no está definida."
                : null;
        }
        if (configuration.AccountNamePolicyMode != "Custom") return null;
        try
        {
            await _accountNamePolicies.ValidateAsync(new(configuration.AccountNamePolicyExpression,
                configuration.AccountNamePolicyCaseSensitive), ct);
            return null;
        }
        catch (AccountNamePolicyException failure) { return failure.Message; }
    }

    private static bool AccountPolicyChanged(PutConnectorConfigurationRequest before, PutConnectorConfigurationRequest after)
        => before.AccountNamePolicyMode != after.AccountNamePolicyMode
            || after.AccountNamePolicyMode == "Custom" && (before.AccountNamePolicyExpression != after.AccountNamePolicyExpression
                || before.AccountNamePolicyCaseSensitive != after.AccountNamePolicyCaseSensitive);
}
