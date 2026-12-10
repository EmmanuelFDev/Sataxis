namespace SATAxis.Application.Certification;

public static class CertificationAccessLabel
{
    public static string Format(string? displayName, string? code)
    {
        var name = displayName?.Trim() ?? string.Empty;
        var identifier = code?.Trim() ?? string.Empty;
        if (name.Length == 0) return identifier.Length == 0 ? "Acceso sin nombre" : identifier;
        return identifier.Length == 0 || name.Equals(identifier, StringComparison.Ordinal)
            ? name
            : $"{name} ({identifier})";
    }
}
