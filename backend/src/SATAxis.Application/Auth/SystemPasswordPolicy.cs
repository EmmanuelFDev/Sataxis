namespace SATAxis.Application.Auth;

public sealed record SystemPasswordPolicyResponse(
    int MinimumLength,
    int MaximumLength,
    bool RequiresUppercase,
    bool RequiresLowercase,
    bool RequiresDigit,
    bool RequiresNonAlphanumeric
);

/// <summary>
/// Contrato canónico de las contraseñas locales de SATAxis.
/// Lo consumen el inicio de sesión, la administración de Usuarios del Sistema
/// y la interfaz mediante el endpoint de política.
/// </summary>
public static class SystemPasswordPolicy
{
    public const int MinimumLength = 8;
    public const int MaximumLength = 1_024;

    public static SystemPasswordPolicyResponse Current { get; } = new(
        MinimumLength,
        MaximumLength,
        RequiresUppercase: false,
        RequiresLowercase: false,
        RequiresDigit: false,
        RequiresNonAlphanumeric: false);

    public static string? Validate(string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
            return "Definí una contraseña para el Usuario del Sistema interno.";
        if (password.Length < MinimumLength)
            return $"La contraseña debe contener al menos {MinimumLength} caracteres.";
        if (password.Length > MaximumLength)
            return $"La contraseña no puede superar {MaximumLength} caracteres.";
        return null;
    }
}
