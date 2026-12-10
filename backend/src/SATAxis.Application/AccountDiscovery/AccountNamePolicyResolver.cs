using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SATAxis.Application.AccountDiscovery;

public static class AccountNamePolicyResolver
{
    public const string GlobalExpressionKey = "AccountDiscovery.GlobalExpression";
    public const string GlobalCaseSensitiveKey = "AccountDiscovery.GlobalCaseSensitive";

    public static EffectiveAccountNamePolicy Resolve(AccountNamePolicySelection selection, AccountNamePolicy? global)
    {
        var (source, policy) = selection.Mode switch
        {
            "Global" => (global is null ? "GlobalAbsent" : "Global", global),
            "Custom" when selection.Custom is not null => ("Custom", selection.Custom),
            "Custom" => throw new AccountNamePolicyException("El Conector requiere una política personalizada definida; no se utilizará la global como sustituta."),
            "Disabled" => ("Disabled", (AccountNamePolicy?)null),
            _ => throw new AccountNamePolicyException("El modo de descubrimiento del Conector no es válido.")
        };
        if (policy is not null) AccountNamePolicyTemplate.Parse(policy);
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { source, policy }));
        return new(source, policy, Convert.ToHexString(SHA256.HashData(bytes)));
    }
}
