namespace SATAxis.Application.Operations;

public static class OdbcConnectionConfiguration
{
    public const string ModeKey = "odbcConnectionMode";
    public const string FieldsMode = "Fields";
    public const string ConnectionStringMode = "ConnectionString";
    public const string AuthenticationKey = "odbcAuthentication";
    public const string UserPassword = "UserPassword";
    public const string DsnKey = "odbcDsn";
    public const string DriverKey = "odbcDriver";
    public const string ServerKey = "odbcServer";
    public const string PortKey = "odbcPort";
    public const string DatabaseKey = "odbcDatabase";

    public static IReadOnlyList<string> DestinationFields { get; } =
        Array.AsReadOnly(new[] { ModeKey, DsnKey, DriverKey, ServerKey, PortKey, DatabaseKey });
}
