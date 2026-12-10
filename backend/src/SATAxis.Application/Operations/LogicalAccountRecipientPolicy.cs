namespace SATAxis.Application.Operations;

public enum LogicalAccountRecipientSource
{
    ApplicationTechnicalOwner,
    ApplicationFunctionalOwner,
    PlatformTechnicalOwner,
    PlatformFunctionalOwner,
    PlatformSecurityOwner,
    ConnectorTechnicalOwner,
    ExplicitUser
}

public static class LogicalAccountRecipientPolicy
{
    public const string ActionKey = "LogicalAccountResolution.UnattendedAction";
    public const string AssignIncident = "AssignIncident";
    public const string AttemptAutomatic = "AttemptAutomatic";
    public const string ExistingLinkKey = "LogicalAccountResolution.ExistingAccountLinkMode";
    public const string AutomaticLink = "Automatic";
    public const string ExplicitLink = "Explicit";
    public const string DefaultExistingLink = ExplicitLink;
    public const string PrimaryKey = "LogicalAccountResolution.PrimaryRecipient";
    public const string FallbackKey = "LogicalAccountResolution.FallbackRecipient";
    public const LogicalAccountRecipientSource DefaultPrimary = LogicalAccountRecipientSource.ApplicationTechnicalOwner;
    public const LogicalAccountRecipientSource DefaultFallback = LogicalAccountRecipientSource.PlatformTechnicalOwner;

    public static (LogicalAccountRecipientSource Source, Guid? UserId)? ReadRecipient(string? value)
    {
        if (value?.StartsWith("User:", StringComparison.OrdinalIgnoreCase) == true)
            return Guid.TryParseExact(value[5..], "D", out var userId) && userId != Guid.Empty
                ? (LogicalAccountRecipientSource.ExplicitUser, userId) : null;
        var name = Enum.GetNames<LogicalAccountRecipientSource>()
            .SingleOrDefault(name => name != nameof(LogicalAccountRecipientSource.ExplicitUser)
                && name.Equals(value, StringComparison.OrdinalIgnoreCase));
        return name is null ? null : (Enum.Parse<LogicalAccountRecipientSource>(name), null);
    }
}
