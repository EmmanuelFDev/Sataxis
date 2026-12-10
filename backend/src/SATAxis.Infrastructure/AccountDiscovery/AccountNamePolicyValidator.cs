using SATAxis.Application.AccountDiscovery;

namespace SATAxis.Infrastructure.AccountDiscovery;

/// <summary>Valida sintaxis y tipos sin consultar Personas ni orígenes externos.</summary>
public sealed class AccountNamePolicyValidator(string? entryAssemblyPath = null)
{
    public async Task ValidateAsync(AccountNamePolicy policy, CancellationToken cancellationToken = default)
    {
        var template = AccountNamePolicyTemplate.Parse(policy);
        var pattern = template.Bind(new Dictionary<string, string?>
        {
            ["EmployeeNumber"] = "12345", ["FirstName"] = "Juan", ["LastName"] = "Perez",
            ["Email"] = "juan@example.invalid", ["MainAccountName"] = "jperez"
        });
        await using var process = await AccountNamePolicyProcess.StartAsync(cancellationToken, entryAssemblyPath);
        var results = await process.EvaluateAsync(new([pattern], []), cancellationToken);
        if (results.Single().ErrorCode is not null)
            throw new AccountNamePolicyException(results.Single().Error ?? "La expresión no pudo validarse en el evaluador aislado.");
    }
}
