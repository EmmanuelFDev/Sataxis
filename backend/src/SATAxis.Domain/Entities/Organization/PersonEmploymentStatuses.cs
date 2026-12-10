namespace SATAxis.Domain.Entities;

public static class PersonEmploymentStatuses
{
    public static readonly IReadOnlyList<string> Active = ["active", "activo"];
    public static readonly IReadOnlyList<string> Inactive = ["inactive", "inactivo"];
    public static readonly IReadOnlyList<string> Leave = ["leave", "licencia"];
    public static readonly IReadOnlyList<string> Suspended = ["suspended", "suspendido"];
    public static readonly IReadOnlyList<string> Terminated = ["terminated", "baja", "closed", "cerrado"];

    public static IReadOnlyList<string> Aliases(string status)
    {
        var value = status.Trim().ToLowerInvariant();
        if (Active.Contains(value)) return Active;
        if (Inactive.Contains(value)) return Inactive;
        if (Leave.Contains(value)) return Leave;
        if (Suspended.Contains(value)) return Suspended;
        return Terminated.Contains(value) ? Terminated : [value];
    }

    public static bool IsTerminated(string? status) =>
        status is not null && Terminated.Contains(status.Trim().ToLowerInvariant());

    public static bool IsActive(string? status) =>
        string.IsNullOrWhiteSpace(status) || Active.Contains(status.Trim(), StringComparer.OrdinalIgnoreCase);
}
