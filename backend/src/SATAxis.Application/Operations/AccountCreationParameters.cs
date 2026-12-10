namespace SATAxis.Application.Operations;

public static class AccountCreationParameters
{
    public const string AllowAccountReuseOnReplication =
        "AccountCreation.AllowAccountReuseOnReplication";

    public const bool AllowAccountReuseOnReplicationDefault = false;

    public static bool IsAccountReuseOnReplicationEnabled(string? value)
    {
        return bool.TryParse(value, out var enabled)
            ? enabled
            : AllowAccountReuseOnReplicationDefault;
    }
}
