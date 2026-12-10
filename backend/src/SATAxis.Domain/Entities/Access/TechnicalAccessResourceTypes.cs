namespace SATAxis.Domain.Entities;

public static class TechnicalAccessResourceTypes
{
    public const string Function = "Function";
    public const string Screen = "Screen";
    public const string Transaction = "Transaction";
    public const string Menu = "Menu";
    public const string Folder = "Folder";
    public const string License = "License";
    public const string Object = "Object";
    public const string PlatformRole = "PlatformRole";
    public const string ActiveDirectoryGroup = "ActiveDirectoryGroup";

    public static readonly IReadOnlyList<string> All =
    [
        Function,
        Screen,
        Transaction,
        Menu,
        Folder,
        License,
        Object,
        PlatformRole,
        ActiveDirectoryGroup
    ];

    public static string Normalize(
        string? value
    )
    {
        var candidate = value?.Trim();
        var normalized = All.FirstOrDefault(item => item.Equals(candidate, StringComparison.OrdinalIgnoreCase));
        return normalized ?? throw new InvalidOperationException(
            $"El tipo de recurso '{candidate}' no está admitido. Valores válidos: {string.Join(", ", All)}.");
    }

    public static string DefaultForAction(
        string? action
    )
    {
        return action?.Trim() switch
        {
            "AdGroupMembership" => ActiveDirectoryGroup,
            "SqlDatabaseRole" or "SapRoleProfile" => PlatformRole,
            "SqlEntitlementTable" or "SqlObjectGrant" or "SqlCustomCommand" or "IbmIObjectAuthority" => Object,
            _ => Function
        };
    }
}
