namespace SATAxis.Application.Abstractions;

/// <summary>
/// Catálogo único de colas batch. Evita nombres literales divergentes entre API,
/// Application, Infrastructure, Worker, instalador y frontend.
/// </summary>
public static class ExecutionQueueNames
{
    public const string Certification = "certification";
    public const string IamAccess = "iam-access";
    public const string Imports = "imports";
    public const string PlatformRemediation = "platform-remediation";
    public const string Reports = "reports";
    public const string ReportViews = "report-views";
    public const string Notifications = "notifications";
    public const string Scheduled = "scheduled";
    public const string Default = "default";

    // Nombre heredado de builds anteriores. Se migra automáticamente.
    public const string LegacyRemediation = "remediation";
    public const string LegacyConnectors = "connectors";

    public static readonly IReadOnlyList<string> All = new[]
    {
        Certification,
        IamAccess,
        Imports,
        PlatformRemediation,
        Reports,
        ReportViews,
        Notifications,
        Scheduled,
        Default
    };

    public static readonly IReadOnlySet<string> RequiredForEnterprise =
        new HashSet<string>(All, StringComparer.OrdinalIgnoreCase);

    public static string Normalize(
        string? queueName
    )
    {
        var value = string.IsNullOrWhiteSpace(queueName) ? Default : queueName.Trim();
        return string.Equals(value, LegacyRemediation, StringComparison.OrdinalIgnoreCase)
            ? PlatformRemediation
            : value;
    }

    public static bool IsKnown(
        string? queueName
    )
    {
        return All.Contains(Normalize(queueName), StringComparer.OrdinalIgnoreCase);
    }
}
